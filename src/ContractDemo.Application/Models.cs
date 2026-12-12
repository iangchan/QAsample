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

/// <summary>Search, filter, sort and paging options (spec §7).</summary>
public sealed record ContractQuery
{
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
