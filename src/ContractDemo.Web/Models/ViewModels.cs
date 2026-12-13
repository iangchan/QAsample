using System.ComponentModel.DataAnnotations;
using ContractDemo.Application;
using ContractDemo.Domain;

namespace ContractDemo.Web.Models;

public sealed class LoginViewModel
{
    [Required]
    [Display(Name = "User name")]
    public string UserName { get; set; } = string.Empty;

    [Required]
    [DataType(DataType.Password)]
    public string Password { get; set; } = string.Empty;

    public string? ReturnUrl { get; set; }
}

/// <summary>
/// Create/edit form. The Domain layer is the source of truth for validation; these attributes give the
/// browser the same limits, with the Domain's wording so a rule reads the same wherever it's caught.
/// </summary>
public sealed class ContractFormModel
{
    public Guid? Id { get; set; }

    /// <summary>Base64 row version, posted back so stale edits are detected (CT-05).</summary>
    public string? RowVersion { get; set; }

    [Required]
    [StringLength(ContractDetails.TitleMax, MinimumLength = ContractDetails.TitleMin, ErrorMessage = "Title must be 3–200 characters.")]
    public string Title { get; set; } = string.Empty;

    [StringLength(ContractDetails.DescriptionMax, ErrorMessage = "Description must be at most 5000 characters.")]
    public string? Description { get; set; }

    [Required]
    [Display(Name = "Counterparty")]
    [StringLength(ContractDetails.CounterpartyMax, MinimumLength = ContractDetails.CounterpartyMin, ErrorMessage = "Counterparty name must be 2–200 characters.")]
    public string CounterpartyName { get; set; } = string.Empty;

    [Display(Name = "Type")]
    public ContractType ContractType { get; set; } = ContractType.Services;

    [Display(Name = "Value (USD)")]
    [Range(typeof(decimal), "0", "10000000", ParseLimitsInInvariantCulture = true, ConvertValueInInvariantCulture = true, ErrorMessage = "Value must be between 0.00 and 10,000,000.00.")]
    public decimal Value { get; set; }

    [Display(Name = "Start date")]
    [DataType(DataType.Date)]
    public DateOnly StartDate { get; set; }

    [Display(Name = "End date")]
    [DataType(DataType.Date)]
    public DateOnly EndDate { get; set; }

    [Display(Name = "Renewal")]
    public RenewalType RenewalType { get; set; } = RenewalType.None;

    [Display(Name = "Renewal notice (days)")]
    [Range(0, ContractDetails.RenewalNoticeMax, ErrorMessage = "Renewal notice must be 0–180 days.")]
    public int RenewalNoticeDays { get; set; } = ContractDetails.DefaultRenewalNoticeDays;

    public ContractDetails ToDetails() => new(Title, Description, CounterpartyName, ContractType, Value, StartDate, EndDate, RenewalType, RenewalNoticeDays);

    public static ContractFormModel From(Contract c) => new()
    {
        Id = c.Id,
        RowVersion = Convert.ToBase64String(c.RowVersion),
        Title = c.Title,
        Description = c.Description,
        CounterpartyName = c.CounterpartyName,
        ContractType = c.ContractType,
        Value = c.Value,
        StartDate = c.StartDate,
        EndDate = c.EndDate,
        RenewalType = c.RenewalType,
        RenewalNoticeDays = c.RenewalNoticeDays,
    };
}

public sealed class ContractListViewModel
{
    public required PagedResult<Contract> Result { get; init; }

    public required ContractFilter Filter { get; init; }

    public required IReadOnlyDictionary<string, string> UserNames { get; init; }

    public required DateOnly Today { get; init; }

    /// <summary>Everyone who can own a contract (Authors), deactivated included, for the owner filter.</summary>
    public required IReadOnlyList<UserOption> Owners { get; init; }

    /// <summary>The queues the signed-in user has the role for, for the "Needs my action" filter.</summary>
    public required IReadOnlyList<ContractQueue> Queues { get; init; }
}

/// <summary>Query-string filter for the contract list (spec §7).</summary>
public sealed class ContractFilter
{
    public List<ContractStatus> Status { get; set; } = [];

    /// <summary>The status picked in the "Add a status" dropdown, added when the form is submitted (the + button).</summary>
    public ContractStatus? AddStatus { get; set; }

    /// <summary>A selected status's × button: removes it.</summary>
    public ContractStatus? RemoveStatus { get; set; }

    /// <summary>Applies the + and × buttons to <see cref="Status"/>. Changing the statuses goes back to page 1.</summary>
    public void ApplyStatusChanges()
    {
        Status = Status.Distinct().ToList();
        if (AddStatus is { } add && !Status.Contains(add))
        {
            Status.Add(add);
            Page = 1;
        }

        if (RemoveStatus is { } remove && Status.Remove(remove))
        {
            Page = 1;
        }

        AddStatus = null;
        RemoveStatus = null;
    }

    public ContractType? Type { get; set; }

    public string? Q { get; set; }

    public string? Counterparty { get; set; }

    public decimal? ValueMin { get; set; }

    public decimal? ValueMax { get; set; }

    public DateOnly? StartFrom { get; set; }

    public DateOnly? StartTo { get; set; }

    public DateOnly? EndFrom { get; set; }

    public DateOnly? EndTo { get; set; }

    /// <summary>Owner's user id. Overridden by <see cref="Mine"/>.</summary>
    public string? Owner { get; set; }

    /// <summary>Only contracts waiting on the signed-in user (UI-05).</summary>
    public ContractQueue? Queue { get; set; }

    public bool ExpiringSoon { get; set; }

    public bool Mine { get; set; }

    public ContractSort Sort { get; set; } = ContractSort.UpdatedAt;

    public bool? Desc { get; set; }

    public int Page { get; set; } = 1;

    public int PageSize { get; set; } = ContractQuery.DefaultPageSize;

    public ContractQuery ToQuery(string? userId) => new()
    {
        Statuses = Status,
        ContractType = Type,
        Q = Q,
        Counterparty = Counterparty,
        ValueMin = ValueMin,
        ValueMax = ValueMax,
        StartFrom = StartFrom,
        StartTo = StartTo,
        EndFrom = EndFrom,
        EndTo = EndTo,
        Queue = Queue,
        ExpiringSoon = ExpiringSoon,
        OwnerId = Mine ? userId : string.IsNullOrWhiteSpace(Owner) ? null : Owner,
        Sort = Sort,
        Descending = Desc,
        Page = Page,
        PageSize = PageSize,
    };

    /// <summary>Route values for links that keep the current filter but change one thing.</summary>
    public Dictionary<string, string> RouteValues(int? page = null, ContractSort? sort = null, bool? desc = null)
    {
        var all = new Dictionary<string, string?>
        {
            ["Type"] = Type?.ToString(),
            ["Q"] = Q,
            ["Counterparty"] = Counterparty,
            ["ValueMin"] = ValueMin?.ToString(System.Globalization.CultureInfo.InvariantCulture),
            ["ValueMax"] = ValueMax?.ToString(System.Globalization.CultureInfo.InvariantCulture),
            ["StartFrom"] = StartFrom?.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
            ["StartTo"] = StartTo?.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
            ["EndFrom"] = EndFrom?.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
            ["EndTo"] = EndTo?.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
            ["Owner"] = string.IsNullOrWhiteSpace(Owner) ? null : Owner,
            ["Queue"] = Queue?.ToString(),
            ["ExpiringSoon"] = ExpiringSoon ? "true" : null,
            ["Mine"] = Mine ? "true" : null,
            ["Sort"] = (sort ?? Sort).ToString(),
            ["Desc"] = (desc ?? Desc)?.ToString().ToLowerInvariant(),
            ["Page"] = (page ?? Page).ToString(System.Globalization.CultureInfo.InvariantCulture),
            ["PageSize"] = PageSize.ToString(System.Globalization.CultureInfo.InvariantCulture),
        };
        for (var i = 0; i < Status.Count; i++)
        {
            all[$"Status[{i}]"] = Status[i].ToString();
        }

        return all.Where(kv => kv.Value is not null).ToDictionary(kv => kv.Key, kv => kv.Value!);
    }
}

public sealed class ContractDetailsViewModel
{
    public required Contract Contract { get; init; }

    public required ContractPermissions Permissions { get; init; }

    public required IReadOnlyDictionary<string, string> UserNames { get; init; }

    public required DateOnly Today { get; init; }

    public PagedResult<AuditEntry>? History { get; init; }

    public string Name(string? userId) => userId is null ? "—" : UserNames.GetValueOrDefault(userId, userId);
}

public sealed class DashboardViewModel
{
    public required string DisplayName { get; init; }

    /// <summary>Each queue's first page, or null when the user lacks the role for it.</summary>
    public PagedResult<Contract>? MyDrafts { get; init; }

    public PagedResult<Contract>? AwaitingReview { get; init; }

    public PagedResult<Contract>? AwaitingApproval { get; init; }

    public required PagedResult<Contract> ExpiringSoon { get; init; }

    public required int UnreadNotifications { get; init; }

    /// <summary>True when the user has a role with work queued for it (Author, Reviewer, Approver).</summary>
    public bool HasQueues => MyDrafts is not null || AwaitingReview is not null || AwaitingApproval is not null;

    /// <summary>UI-05: everything waiting on this user's action, across their queues.</summary>
    public int WaitingOnMe => (MyDrafts?.TotalCount ?? 0) + (AwaitingReview?.TotalCount ?? 0) + (AwaitingApproval?.TotalCount ?? 0);
}

/// <summary>One dashboard list: its first rows, its total, and where to see all of it.</summary>
public sealed record DashboardSectionModel(string Key, string Title, PagedResult<Contract> Result, string Empty, string ViewAllUrl);

public sealed class UserFormModel
{
    // Messages match the service's, so a rule reads the same wherever it's caught.
    [Required]
    [Display(Name = "User name")]
    [StringLength(100, MinimumLength = 3, ErrorMessage = "User name must be 3–100 characters.")]
    [RegularExpression(@"^[A-Za-z0-9._@-]*$", ErrorMessage = "User name can only contain letters, digits, and . _ @ -")]
    public string UserName { get; set; } = string.Empty;

    [Required]
    [Display(Name = "Display name")]
    [StringLength(100, ErrorMessage = "Display name is required (at most 100 characters).")]
    public string DisplayName { get; set; } = string.Empty;

    [Required]
    [EmailAddress(ErrorMessage = "Enter an email address on a full domain, like name@example.com.")]
    public string Email { get; set; } = string.Empty;

    [Required]
    [DataType(DataType.Password)]
    [StringLength(200, MinimumLength = 12, ErrorMessage = "Password must be 12–200 characters.")]
    public string Password { get; set; } = string.Empty;

    public List<string> Roles { get; set; } = [];
}

public sealed class UserRolesModel
{
    public required UserSummary User { get; init; }

    public List<string> Roles { get; set; } = [];

    public bool IsSelf { get; init; }
}

public sealed class AuditLogViewModel
{
    public required PagedResult<AuditEntry> Result { get; init; }

    public string? EntityType { get; init; }

    public string? ActionFilter { get; init; }
}
