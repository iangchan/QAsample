using ContractDemo.Domain;

namespace ContractDemo.Application;

public sealed record PagedResult<T>(IReadOnlyList<T> Items, int TotalCount, int Page, int PageSize)
{
    public int TotalPages => TotalCount == 0 ? 0 : (int)Math.Ceiling(TotalCount / (double)PageSize);
}

public enum ContractSort
{
    UpdatedAt,
    ReferenceNumber,
    Title,
    CounterpartyName,
    Value,
    StartDate,
    EndDate,
    Status,
}

/// <summary>
/// Contracts waiting on one user's action (spec UI-05): the dashboard's lists and counter, and
/// the contract list's "Needs my action" filter.
/// </summary>
public enum ContractQueue
{
    /// <summary>My drafts, waiting for me to finish and submit them (Author).</summary>
    MyDrafts,

    /// <summary>In review, and not mine: I can forward or return it (Reviewer, BR-01).</summary>
    Review,

    /// <summary>Pending approval, not mine, not forwarded by me, not yet decided by me this round (Approver, BR-01, BR-02, BR-04).</summary>
    Approval,
}

public static class ContractQueues
{
    /// <summary>The role a user needs for a queue to hold anything for them.</summary>
    public static string RequiredRole(ContractQueue queue) => queue switch
    {
        ContractQueue.MyDrafts => Roles.Author,
        ContractQueue.Review => Roles.Reviewer,
        _ => Roles.Approver,
    };

    /// <summary>
    /// Which contracts are in a user's queue. An expression, so the database applies it and the
    /// in-memory test repository runs the same rule. Mirrors <see cref="ContractService.PermissionsFor"/>.
    /// </summary>
    public static System.Linq.Expressions.Expression<Func<Contract, bool>> Predicate(ContractQueue queue, string userId) => queue switch
    {
        ContractQueue.MyDrafts => c => c.Status == ContractStatus.Draft && c.OwnerId == userId,
        ContractQueue.Review => c => c.Status == ContractStatus.InReview && c.OwnerId != userId,
        _ => c => c.Status == ContractStatus.PendingApproval && c.OwnerId != userId && c.ReviewerId != userId
            && !c.Approvals.Any(a => a.ApprovalRound == c.ApprovalRound && a.ApproverId == userId),
    };
}

/// <summary>Search, filter, sort and paging options (spec §7).</summary>
public sealed record ContractQuery
{
    /// <summary>Only contracts in this user's queue. <see cref="QueueUserId"/> is set by the service, never by the caller.</summary>
    public ContractQueue? Queue { get; init; }

    public string? QueueUserId { get; init; }

    public const int DefaultPageSize = 20;
    public const int MaxPageSize = 100;

    public IReadOnlyCollection<ContractStatus>? Statuses { get; init; }

    public ContractType? ContractType { get; init; }

    public string? Counterparty { get; init; }

    public decimal? ValueMin { get; init; }

    public decimal? ValueMax { get; init; }

    public DateOnly? StartFrom { get; init; }

    public DateOnly? StartTo { get; init; }

    public DateOnly? EndFrom { get; init; }

    public DateOnly? EndTo { get; init; }

    public string? OwnerId { get; init; }

    public bool ExpiringSoon { get; init; }

    public string? Q { get; init; }

    public ContractSort Sort { get; init; } = ContractSort.UpdatedAt;

    /// <summary>Null means the sort's default direction (descending for UpdatedAt, ascending otherwise).</summary>
    public bool? Descending { get; init; }

    public int Page { get; init; } = 1;

    public int PageSize { get; init; } = DefaultPageSize;

    public bool IsDescending => Descending ?? Sort == ContractSort.UpdatedAt;

    /// <summary>SR-04: out-of-range paging values are a 400, not silently clamped.</summary>
    public void Validate()
    {
        var errors = new ValidationErrors();
        if (Page < 1)
        {
            errors.Add(nameof(Page), "Page must be 1 or more.");
        }

        if (PageSize is < 1 or > MaxPageSize)
        {
            errors.Add(nameof(PageSize), $"Page size must be 1–{MaxPageSize}.");
        }

        if (ValueMin is not null && ValueMax is not null && ValueMin > ValueMax)
        {
            errors.Add(nameof(ValueMin), "The minimum value can't be greater than the maximum.");
        }

        if (StartFrom is not null && StartTo is not null && StartFrom > StartTo)
        {
            errors.Add(nameof(StartFrom), "The start date range ends before it begins.");
        }

        if (EndFrom is not null && EndTo is not null && EndFrom > EndTo)
        {
            errors.Add(nameof(EndFrom), "The end date range ends before it begins.");
        }

        errors.ThrowIfAny();
    }
}

public sealed record AuditQuery
{
    public string? EntityType { get; init; }

    public string? EntityId { get; init; }

    public string? ActorUserId { get; init; }

    public string? Action { get; init; }

    public Guid? OrganizationId { get; init; }

    public int Page { get; init; } = 1;

    public int PageSize { get; init; } = 50;

    /// <summary>Oldest first for a single entity's history, newest first for the global log.</summary>
    public bool OldestFirst { get; init; }
}

/// <summary>What the current user may do with a contract right now; drives which buttons the UI shows.</summary>
public sealed record ContractPermissions(
    bool CanEdit,
    bool CanDelete,
    bool CanSubmit,
    bool CanReturn,
    bool CanForward,
    bool CanApprove,
    bool CanReject,
    bool CanTerminate,
    bool CanRenew,
    bool CanViewHistory);
