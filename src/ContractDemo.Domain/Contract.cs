namespace ContractDemo.Domain;

/// <summary>
/// The contract aggregate. Every lifecycle transition (spec §6) and separation-of-duties rule (§6.1)
/// is enforced here, so the web UI, the API and the scheduled job all share one implementation.
/// Role checks (who may attempt an action at all) live in the Application layer.
/// </summary>
public sealed class Contract
{
    /// <summary>BR-03: contracts at or above this value need a second approver.</summary>
    public const decimal SecondApproverThreshold = 50_000m;

    public const int CommentMax = ReviewComment.TextMax;
    public const int TerminationReasonMin = 10;
    public const int TerminationReasonMax = 1000;

    private readonly List<Approval> _approvals = [];
    private readonly List<ReviewComment> _reviewComments = [];

    private Contract()
    {
    }

    public Guid Id { get; private set; }

    public Guid OrganizationId { get; private set; }

    public string ReferenceNumber { get; private set; } = string.Empty;

    public string Title { get; private set; } = string.Empty;

    public string? Description { get; private set; }

    public string CounterpartyName { get; private set; } = string.Empty;

    public ContractType ContractType { get; private set; }

    public decimal Value { get; private set; }

    public DateOnly StartDate { get; private set; }

    public DateOnly EndDate { get; private set; }

    /// <summary>Copied from <see cref="EndDate"/> on approval and never changed afterwards (BR-06).</summary>
    public DateOnly? InitialEndDate { get; private set; }

    public RenewalType RenewalType { get; private set; }

    public int RenewalNoticeDays { get; private set; }

    public ContractStatus Status { get; private set; }

    /// <summary>Incremented each time the contract enters PendingApproval; approvals belong to a round.</summary>
    public int ApprovalRound { get; private set; }

    public string OwnerId { get; private set; } = string.Empty;

    public string? ReviewerId { get; private set; }

    public string? TerminationReason { get; private set; }

    public DateTimeOffset? TerminatedAt { get; private set; }

    public DateTimeOffset? ExpiringNotifiedAt { get; private set; }

    public bool IsDeleted { get; private set; }

    public DateTimeOffset? DeletedAt { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    /// <summary>Concurrency token (CT-05), managed by the database.</summary>
    public byte[] RowVersion { get; private set; } = [];

    public IReadOnlyList<Approval> Approvals => _approvals;

    public IReadOnlyList<ReviewComment> ReviewComments => _reviewComments;

    /// <summary>BR-03: one approval below the threshold, two at or above it.</summary>
    public int RequiredApprovals => Value >= SecondApproverThreshold ? 2 : 1;

    /// <summary>Approvals recorded in the current round.</summary>
    public IEnumerable<Approval> CurrentRoundApprovals =>
        _approvals.Where(a => a.ApprovalRound == ApprovalRound && a.Decision == ApprovalDecision.Approved);

    public bool IsTerminal => Status is ContractStatus.Expired or ContractStatus.Terminated;

    /// <summary>BR-08: an Active contract is expiring soon when today ≥ EndDate − RenewalNoticeDays.</summary>
    public bool IsExpiringSoon(DateOnly today) =>
        Status == ContractStatus.Active && today >= EndDate.AddDays(-RenewalNoticeDays);

    /// <summary>LC-01: create a new Draft contract.</summary>
    public static Contract Create(Guid organizationId, string ownerId, string referenceNumber, ContractDetails details, DateTimeOffset now)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(ownerId);
        ArgumentException.ThrowIfNullOrWhiteSpace(referenceNumber);

        var normalized = details.Normalized();
        normalized.Validate();

        var contract = new Contract
        {
            Id = Guid.NewGuid(),
            OrganizationId = organizationId,
            ReferenceNumber = referenceNumber,
            OwnerId = ownerId,
            Status = ContractStatus.Draft,
            CreatedAt = now,
            UpdatedAt = now,
        };
        contract.Apply(normalized);
        return contract;
    }

    public ContractDetails Details => new(Title, Description, CounterpartyName, ContractType, Value, StartDate, EndDate, RenewalType, RenewalNoticeDays);

    /// <summary>LC-15: edit fields. Draft only, owner only.</summary>
    public void UpdateDetails(string actorId, ContractDetails details, DateTimeOffset now)
    {
        RequireStatus(ContractStatus.Draft, "edit");
        RequireOwner(actorId, "edit");

        var normalized = details.Normalized();
        normalized.Validate();
        Apply(normalized);
        UpdatedAt = now;
    }

    /// <summary>LC-12: soft delete. Draft only, owner only.</summary>
    public void Delete(string actorId, DateTimeOffset now)
    {
        RequireStatus(ContractStatus.Draft, "delete");
        RequireOwner(actorId, "delete");

        IsDeleted = true;
        DeletedAt = now;
        UpdatedAt = now;
    }

    /// <summary>LC-02: Draft → InReview. Owner only; start date must not be in the past.</summary>
    public void Submit(string actorId, DateOnly today, DateTimeOffset now)
    {
        RequireStatus(ContractStatus.Draft, "submit");
        RequireOwner(actorId, "submit");

        Details.Validate();
        if (StartDate < today)
        {
            throw new ValidationException(nameof(StartDate), "The start date can't be in the past when submitting for review.");
        }

        Transition(ContractStatus.InReview, now);
    }

    /// <summary>LC-03: InReview → Draft with a required comment.</summary>
    public void ReturnForChanges(string actorId, string comment, DateTimeOffset now)
    {
        RequireStatus(ContractStatus.InReview, "return");
        RequireNotOwner(actorId);
        var text = RequireComment(comment);

        _reviewComments.Add(new ReviewComment { ContractId = Id, AuthorId = actorId, Kind = ReviewCommentKind.Return, Text = text, CreatedAt = now });
        ReviewerId = null;
        Transition(ContractStatus.Draft, now);
    }

    /// <summary>LC-04: InReview → PendingApproval. Starts a new approval round.</summary>
    public void Forward(string actorId, string? comment, DateOnly today, DateTimeOffset now)
    {
        RequireStatus(ContractStatus.InReview, "forward");
        RequireNotOwner(actorId);
        RequireEndDateNotPassed(today);

        if (!string.IsNullOrWhiteSpace(comment))
        {
            _reviewComments.Add(new ReviewComment { ContractId = Id, AuthorId = actorId, Kind = ReviewCommentKind.Forward, Text = RequireComment(comment), CreatedAt = now });
        }

        ReviewerId = actorId;
        ApprovalRound++;
        Transition(ContractStatus.PendingApproval, now);
    }

    /// <summary>
    /// Record an approval. When the required number is reached the contract becomes Approved (LC-06),
    /// and Active straight away if its start date has arrived (LC-07).
    /// </summary>
    public ApprovalOutcome Approve(string actorId, string? comment, DateOnly today, DateTimeOffset now)
    {
        RequireStatus(ContractStatus.PendingApproval, "approve");
        RequireApprovalSeparation(actorId);
        RequireEndDateNotPassed(today);

        _approvals.Add(new Approval
        {
            ContractId = Id,
            ApprovalRound = ApprovalRound,
            ApproverId = actorId,
            Decision = ApprovalDecision.Approved,
            Comment = string.IsNullOrWhiteSpace(comment) ? null : RequireComment(comment),
            DecidedAt = now,
        });
        UpdatedAt = now;

        if (CurrentRoundApprovals.Count() < RequiredApprovals)
        {
            return ApprovalOutcome.Recorded;
        }

        InitialEndDate = EndDate;
        Transition(ContractStatus.Approved, now);

        if (StartDate <= today)
        {
            Transition(ContractStatus.Active, now);
            return ApprovalOutcome.Activated;
        }

        return ApprovalOutcome.Approved;
    }

    /// <summary>LC-05: PendingApproval → Draft. A single rejection ends the round (BR-05).</summary>
    public void Reject(string actorId, string comment, DateTimeOffset now)
    {
        RequireStatus(ContractStatus.PendingApproval, "reject");
        RequireApprovalSeparation(actorId);
        var text = RequireComment(comment);

        _approvals.Add(new Approval
        {
            ContractId = Id,
            ApprovalRound = ApprovalRound,
            ApproverId = actorId,
            Decision = ApprovalDecision.Rejected,
            Comment = text,
            DecidedAt = now,
        });
        ReviewerId = null;
        Transition(ContractStatus.Draft, now);
    }

    /// <summary>LC-08 / LC-09: Approved or Active → Terminated, with a reason.</summary>
    public void Terminate(string actorId, string reason, DateTimeOffset now)
    {
        if (Status is not (ContractStatus.Approved or ContractStatus.Active))
        {
            throw InvalidTransition("terminate");
        }

        RequireNotOwner(actorId);

        var text = (reason ?? string.Empty).Trim();
        if (text.Length is < TerminationReasonMin or > TerminationReasonMax)
        {
            throw new ValidationException("Reason", $"A termination reason of {TerminationReasonMin}–{TerminationReasonMax} characters is required.");
        }

        TerminationReason = text;
        TerminatedAt = now;
        Transition(ContractStatus.Terminated, now);
    }

    /// <summary>BR-07: manual renewal by an Approver while the contract is expiring soon.</summary>
    public void Renew(string actorId, DateOnly newEndDate, DateOnly today, DateTimeOffset now)
    {
        RequireStatus(ContractStatus.Active, "renew");
        RequireNotOwner(actorId);

        if (RenewalType != RenewalType.Manual)
        {
            throw new DomainException(ErrorCodes.RenewalNotAllowed, $"Contracts with renewal type {RenewalType} can't be renewed manually.");
        }

        if (!IsExpiringSoon(today))
        {
            throw new DomainException(ErrorCodes.RenewalNotAllowed, "A contract can only be renewed while it is expiring soon.");
        }

        if (newEndDate <= EndDate)
        {
            throw new ValidationException("NewEndDate", "The new end date must be after the current end date.");
        }

        if (newEndDate > StartDate.AddYears(ContractDetails.MaxTermYears))
        {
            throw new ValidationException("NewEndDate", $"The total term can be at most {ContractDetails.MaxTermYears} years from the start date.");
        }

        EndDate = newEndDate;
        ExpiringNotifiedAt = null;
        UpdatedAt = now;
    }

    /// <summary>JOB: LC-07, Approved → Active once the start date is reached.</summary>
    public bool TryActivate(DateOnly today, DateTimeOffset now)
    {
        if (Status != ContractStatus.Approved || StartDate > today)
        {
            return false;
        }

        Transition(ContractStatus.Active, now);
        return true;
    }

    /// <summary>
    /// JOB: once the end date has passed, auto-renew (BR-06) or expire (LC-10).
    /// Auto-renew repeats if the job missed several terms, and stops at the 10-year cap.
    /// </summary>
    public EndOfTermOutcome ProcessEndOfTerm(DateOnly today, DateTimeOffset now)
    {
        if (Status != ContractStatus.Active || EndDate >= today)
        {
            return EndOfTermOutcome.None;
        }

        if (RenewalType == RenewalType.Auto)
        {
            var termDays = (InitialEndDate ?? EndDate).DayNumber - StartDate.DayNumber;
            var cap = StartDate.AddYears(ContractDetails.MaxTermYears);
            var newEnd = EndDate;
            while (newEnd < today && newEnd.AddDays(termDays) <= cap)
            {
                newEnd = newEnd.AddDays(termDays);
            }

            if (newEnd >= today)
            {
                EndDate = newEnd;
                ExpiringNotifiedAt = null;
                UpdatedAt = now;
                return EndOfTermOutcome.Renewed;
            }
        }

        Transition(ContractStatus.Expired, now);
        return EndOfTermOutcome.Expired;
    }

    /// <summary>BR-09: true the first time the contract is seen expiring soon, so only one notification goes out.</summary>
    public bool TryMarkExpiringNotified(DateOnly today, DateTimeOffset now)
    {
        if (!IsExpiringSoon(today) || ExpiringNotifiedAt is not null)
        {
            return false;
        }

        ExpiringNotifiedAt = now;
        return true;
    }

    private void Apply(ContractDetails d)
    {
        Title = d.Title;
        Description = d.Description;
        CounterpartyName = d.CounterpartyName;
        ContractType = d.ContractType;
        Value = d.Value;
        StartDate = d.StartDate;
        EndDate = d.EndDate;
        RenewalType = d.RenewalType;
        RenewalNoticeDays = d.RenewalNoticeDays;
    }

    private void Transition(ContractStatus to, DateTimeOffset now)
    {
        Status = to;
        UpdatedAt = now;
    }

    private void RequireStatus(ContractStatus expected, string action)
    {
        if (Status != expected)
        {
            throw InvalidTransition(action);
        }
    }

    private DomainException InvalidTransition(string action) =>
        new(ErrorCodes.InvalidTransition, $"Can't {action} a contract that is {Status}.");

    private void RequireOwner(string actorId, string action)
    {
        if (!string.Equals(actorId, OwnerId, StringComparison.Ordinal))
        {
            throw new DomainException(ErrorCodes.SeparationOfDuties, $"Only the contract's owner can {action} it.");
        }
    }

    /// <summary>BR-01: the owner never reviews, approves, rejects, terminates or renews their own contract.</summary>
    private void RequireNotOwner(string actorId)
    {
        if (string.Equals(actorId, OwnerId, StringComparison.Ordinal))
        {
            throw new DomainException(ErrorCodes.SeparationOfDuties, "You can't act on a contract you own.");
        }
    }

    /// <summary>BR-01, BR-02 and BR-04.</summary>
    private void RequireApprovalSeparation(string actorId)
    {
        RequireNotOwner(actorId);

        if (string.Equals(actorId, ReviewerId, StringComparison.Ordinal))
        {
            throw new DomainException(ErrorCodes.SeparationOfDuties, "The reviewer who forwarded a contract can't also approve or reject it.");
        }

        if (_approvals.Any(a => a.ApprovalRound == ApprovalRound && string.Equals(a.ApproverId, actorId, StringComparison.Ordinal)))
        {
            throw new DomainException(ErrorCodes.AlreadyDecided, "You have already made a decision on this contract.");
        }
    }

    /// <summary>BR-11.</summary>
    private void RequireEndDateNotPassed(DateOnly today)
    {
        if (EndDate < today)
        {
            throw new DomainException(ErrorCodes.EndDatePassed, "The contract's end date has passed. Return it to Draft and correct the dates.");
        }
    }

    private static string RequireComment(string? comment)
    {
        var text = (comment ?? string.Empty).Trim();
        if (text.Length is < 1 or > CommentMax)
        {
            throw new ValidationException("Comment", $"A comment of 1–{CommentMax} characters is required.");
        }

        return text;
    }
}

public enum ApprovalOutcome
{
    /// <summary>Approval recorded; more approvals are still needed.</summary>
    Recorded,

    /// <summary>Fully approved; waiting for the start date.</summary>
    Approved,

    /// <summary>Fully approved and active immediately.</summary>
    Activated,
}

public enum EndOfTermOutcome
{
    None,
    Renewed,
    Expired,
}
