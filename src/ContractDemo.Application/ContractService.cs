using ContractDemo.Domain;

namespace ContractDemo.Application;

/// <summary>
/// Contract use cases, shared by the MVC and API controllers (spec ARCH-01).
/// Check order: visibility (404) → role (403) → domain rules (409/400).
/// </summary>
public sealed class ContractService(
    IContractRepository contracts,
    IAuditRepository auditRepository,
    IUnitOfWork unitOfWork,
    AuditWriter audit,
    NotificationWriter notifications,
    IClock clock)
{
    public async Task<Contract> GetAsync(Actor actor, Guid id, CancellationToken ct)
    {
        var contract = await contracts.GetAsync(id, ct);
        if (contract is null || contract.OrganizationId != actor.OrganizationId || !CanView(actor, contract))
        {
            throw new NotFoundException();
        }

        return contract;
    }

    public Task<PagedResult<Contract>> SearchAsync(Actor actor, ContractQuery query, CancellationToken ct)
    {
        query.Validate();
        if (query.Queue is { } queue)
        {
            // A queue is always the signed-in user's own; without the role it's empty.
            if (actor.UserId is null || !actor.IsInRole(ContractQueues.RequiredRole(queue)))
            {
                return Task.FromResult(new PagedResult<Contract>([], 0, query.Page, query.PageSize));
            }

            query = query with { QueueUserId = actor.UserId };
        }

        return contracts.SearchAsync(query, VisibilityFor(actor), clock.Today(), ct);
    }

    public async Task<Contract> CreateAsync(Actor actor, ContractDetails details, CancellationToken ct)
    {
        RequireRole(actor, Roles.Author);
        var userId = actor.RequireUserId();

        // Validate before taking a reference number, so failed creates don't consume one.
        details.Normalized().Validate();

        return await unitOfWork.InTransactionAsync(async token =>
        {
            var now = clock.UtcNow;
            var number = await contracts.NextReferenceNumberAsync(actor.OrganizationId, now.Year, token);
            var contract = Contract.Create(actor.OrganizationId, userId, FormatReference(now.Year, number), details, now);
            contracts.Add(contract);
            audit.RecordContract(actor, AuditActions.ContractCreated, contract, new { after = ContractSnapshot.Of(contract) });
            await unitOfWork.SaveChangesAsync(token);
            return contract;
        }, ct);
    }

    public async Task<Contract> UpdateAsync(Actor actor, Guid id, ContractDetails details, byte[]? expectedVersion, CancellationToken ct)
    {
        var contract = await LoadForActionAsync(actor, id, expectedVersion, Roles.Author, ct);
        var before = ContractSnapshot.Of(contract);
        contract.UpdateDetails(actor.RequireUserId(), details, clock.UtcNow);
        var diff = AuditWriter.Diff(before, ContractSnapshot.Of(contract));
        if (diff.Count > 0)
        {
            audit.RecordContract(actor, AuditActions.ContractUpdated, contract, diff);
        }

        await unitOfWork.SaveChangesAsync(ct);
        return contract;
    }

    public async Task DeleteAsync(Actor actor, Guid id, byte[]? expectedVersion, CancellationToken ct)
    {
        var contract = await LoadForActionAsync(actor, id, expectedVersion, Roles.Author, ct);
        contract.Delete(actor.RequireUserId(), clock.UtcNow);
        audit.RecordContract(actor, AuditActions.ContractDeleted, contract);
        await unitOfWork.SaveChangesAsync(ct);
    }

    public async Task<Contract> SubmitAsync(Actor actor, Guid id, byte[]? expectedVersion, CancellationToken ct)
    {
        var contract = await LoadForActionAsync(actor, id, expectedVersion, Roles.Author, ct);
        contract.Submit(actor.RequireUserId(), clock.Today(), clock.UtcNow);
        audit.RecordContract(actor, AuditActions.ContractSubmitted, contract, StatusChange(ContractStatus.Draft, contract));
        await notifications.NotifyRoleAsync(contract, Roles.Reviewer, NotificationTypes.SubmittedForReview,
            $"{contract.ReferenceNumber} was submitted for review.", [contract.OwnerId], ct);
        await unitOfWork.SaveChangesAsync(ct);
        return contract;
    }

    public async Task<Contract> ReturnAsync(Actor actor, Guid id, string comment, byte[]? expectedVersion, CancellationToken ct)
    {
        var contract = await LoadForActionAsync(actor, id, expectedVersion, Roles.Reviewer, ct);
        contract.ReturnForChanges(actor.RequireUserId(), comment, clock.UtcNow);
        audit.RecordContract(actor, AuditActions.ContractReturned, contract, new { from = ContractStatus.InReview, to = contract.Status, comment = comment.Trim() });
        notifications.NotifyUser(contract.OwnerId, contract, NotificationTypes.ReturnedForChanges, $"{contract.ReferenceNumber} was returned for changes.");
        await unitOfWork.SaveChangesAsync(ct);
        return contract;
    }

    public async Task<Contract> ForwardAsync(Actor actor, Guid id, string? comment, byte[]? expectedVersion, CancellationToken ct)
    {
        var contract = await LoadForActionAsync(actor, id, expectedVersion, Roles.Reviewer, ct);
        contract.Forward(actor.RequireUserId(), comment, clock.Today(), clock.UtcNow);
        audit.RecordContract(actor, AuditActions.ContractForwarded, contract, StatusChange(ContractStatus.InReview, contract));
        await notifications.NotifyRoleAsync(contract, Roles.Approver, NotificationTypes.AwaitingApproval,
            $"{contract.ReferenceNumber} is awaiting approval.", [contract.OwnerId, contract.ReviewerId], ct);
        await unitOfWork.SaveChangesAsync(ct);
        return contract;
    }

    public async Task<Contract> ApproveAsync(Actor actor, Guid id, string? comment, byte[]? expectedVersion, CancellationToken ct)
    {
        var contract = await LoadForActionAsync(actor, id, expectedVersion, Roles.Approver, ct);
        var outcome = contract.Approve(actor.RequireUserId(), comment, clock.Today(), clock.UtcNow);

        switch (outcome)
        {
            case ApprovalOutcome.Recorded:
                audit.RecordContract(actor, AuditActions.ContractApprovalRecorded, contract,
                    new { round = contract.ApprovalRound, approvals = contract.CurrentRoundApprovals.Count(), required = contract.RequiredApprovals });
                break;
            case ApprovalOutcome.Approved:
                audit.RecordContract(actor, AuditActions.ContractApproved, contract, StatusChange(ContractStatus.PendingApproval, contract));
                notifications.NotifyUser(contract.OwnerId, contract, NotificationTypes.Approved, $"{contract.ReferenceNumber} was approved.");
                break;
            case ApprovalOutcome.Activated:
                audit.RecordContract(actor, AuditActions.ContractApproved, contract, new { from = ContractStatus.PendingApproval, to = ContractStatus.Approved });
                audit.RecordContract(actor, AuditActions.ContractActivated, contract, new { from = ContractStatus.Approved, to = ContractStatus.Active });
                notifications.NotifyUser(contract.OwnerId, contract, NotificationTypes.Approved, $"{contract.ReferenceNumber} was approved and is now active.");
                break;
        }

        await unitOfWork.SaveChangesAsync(ct);
        return contract;
    }

    public async Task<Contract> RejectAsync(Actor actor, Guid id, string comment, byte[]? expectedVersion, CancellationToken ct)
    {
        var contract = await LoadForActionAsync(actor, id, expectedVersion, Roles.Approver, ct);
        contract.Reject(actor.RequireUserId(), comment, clock.UtcNow);
        audit.RecordContract(actor, AuditActions.ContractRejected, contract, new { from = ContractStatus.PendingApproval, to = contract.Status, comment = comment.Trim() });
        notifications.NotifyUser(contract.OwnerId, contract, NotificationTypes.Rejected, $"{contract.ReferenceNumber} was rejected and returned to Draft.");
        await unitOfWork.SaveChangesAsync(ct);
        return contract;
    }

    public async Task<Contract> TerminateAsync(Actor actor, Guid id, string reason, byte[]? expectedVersion, CancellationToken ct)
    {
        var contract = await LoadForActionAsync(actor, id, expectedVersion, Roles.Approver, ct);
        var from = contract.Status;
        contract.Terminate(actor.RequireUserId(), reason, clock.UtcNow);
        audit.RecordContract(actor, AuditActions.ContractTerminated, contract, new { from, to = contract.Status, reason = contract.TerminationReason });
        notifications.NotifyUser(contract.OwnerId, contract, NotificationTypes.Terminated, $"{contract.ReferenceNumber} was terminated.");
        await unitOfWork.SaveChangesAsync(ct);
        return contract;
    }

    public async Task<Contract> RenewAsync(Actor actor, Guid id, DateOnly newEndDate, byte[]? expectedVersion, CancellationToken ct)
    {
        var contract = await LoadForActionAsync(actor, id, expectedVersion, Roles.Approver, ct);
        var oldEnd = contract.EndDate;
        contract.Renew(actor.RequireUserId(), newEndDate, clock.Today(), clock.UtcNow);
        audit.RecordContract(actor, AuditActions.ContractRenewed, contract,
            new Dictionary<string, FieldChange> { ["EndDate"] = new(oldEnd.ToString("yyyy-MM-dd"), newEndDate.ToString("yyyy-MM-dd")) });
        await unitOfWork.SaveChangesAsync(ct);
        return contract;
    }

    /// <summary>Contract history: Author (own contracts), Reviewer, Approver and Admin. Not Viewer.</summary>
    public async Task<PagedResult<AuditEntry>> GetHistoryAsync(Actor actor, Guid id, int page, int pageSize, CancellationToken ct)
    {
        var contract = await GetAsync(actor, id, ct);
        if (!CanViewHistory(actor, contract))
        {
            throw new ForbiddenException();
        }

        return await auditRepository.SearchAsync(new AuditQuery
        {
            EntityType = AuditEntityTypes.Contract,
            EntityId = contract.Id.ToString(),
            OrganizationId = actor.OrganizationId,
            Page = page,
            PageSize = pageSize,
            OldestFirst = true,
        }, ct);
    }

    /// <summary>What this user may do with the contract right now (drives the UI; the server still enforces every rule).</summary>
    public ContractPermissions PermissionsFor(Actor actor, Contract contract)
    {
        var userId = actor.UserId;
        var isOwner = userId is not null && string.Equals(userId, contract.OwnerId, StringComparison.Ordinal);
        var today = clock.Today();
        var decidedThisRound = contract.Approvals.Any(a => a.ApprovalRound == contract.ApprovalRound && string.Equals(a.ApproverId, userId, StringComparison.Ordinal));
        var isReviewer = string.Equals(userId, contract.ReviewerId, StringComparison.Ordinal);
        var author = actor.IsInRole(Roles.Author);
        var reviewer = actor.IsInRole(Roles.Reviewer);
        var approver = actor.IsInRole(Roles.Approver);
        var draft = contract.Status == ContractStatus.Draft;
        var pending = contract.Status == ContractStatus.PendingApproval;
        var canDecide = approver && pending && !isOwner && !isReviewer && !decidedThisRound;

        return new ContractPermissions(
            CanEdit: author && isOwner && draft,
            CanDelete: author && isOwner && draft,
            CanSubmit: author && isOwner && draft,
            CanReturn: reviewer && !isOwner && contract.Status == ContractStatus.InReview,
            CanForward: reviewer && !isOwner && contract.Status == ContractStatus.InReview && contract.EndDate >= today,
            CanApprove: canDecide && contract.EndDate >= today,
            CanReject: canDecide,
            CanTerminate: approver && !isOwner && contract.Status is ContractStatus.Approved or ContractStatus.Active,
            CanRenew: approver && !isOwner && contract.RenewalType == RenewalType.Manual && contract.IsExpiringSoon(today),
            CanViewHistory: CanViewHistory(actor, contract));
    }

    public static string FormatReference(int year, int number) => $"CTR-{year}-{number:D4}";

    /// <summary>RB-04: drafts are visible only to their owner and to Admins.</summary>
    internal static bool CanView(Actor actor, Contract contract) =>
        contract.Status != ContractStatus.Draft
        || actor.IsInRole(Roles.Admin)
        || string.Equals(actor.UserId, contract.OwnerId, StringComparison.Ordinal);

    internal static ContractVisibility VisibilityFor(Actor actor) =>
        actor.IsInRole(Roles.Admin) ? new ContractVisibility(true, null) : new ContractVisibility(false, actor.UserId);

    private static bool CanViewHistory(Actor actor, Contract contract) =>
        actor.IsInRole(Roles.Reviewer) || actor.IsInRole(Roles.Approver) || actor.IsInRole(Roles.Admin)
        || (actor.IsInRole(Roles.Author) && string.Equals(actor.UserId, contract.OwnerId, StringComparison.Ordinal));

    private async Task<Contract> LoadForActionAsync(Actor actor, Guid id, byte[]? expectedVersion, string requiredRole, CancellationToken ct)
    {
        var contract = await GetAsync(actor, id, ct);
        RequireRole(actor, requiredRole);
        if (expectedVersion is not null && !expectedVersion.AsSpan().SequenceEqual(contract.RowVersion))
        {
            throw new ConcurrencyException();
        }

        return contract;
    }

    private static void RequireRole(Actor actor, string role)
    {
        if (!actor.IsInRole(role))
        {
            throw new ForbiddenException();
        }
    }

    private static object StatusChange(ContractStatus from, Contract contract) => new { from, to = contract.Status };
}
