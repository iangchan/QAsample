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

/// <summary>Create/edit form. Client-side hints only; the Domain layer is the source of truth for validation.</summary>
public sealed class ContractFormModel
{
    public Guid? Id { get; set; }

    /// <summary>Base64 row version, posted back so stale edits are detected (CT-05).</summary>
    public string? RowVersion { get; set; }

    [Required]
    [StringLength(ContractDetails.TitleMax, MinimumLength = ContractDetails.TitleMin)]
    public string Title { get; set; } = string.Empty;

    [StringLength(ContractDetails.DescriptionMax)]
    public string? Description { get; set; }

    [Required]
    [Display(Name = "Counterparty")]
    [StringLength(ContractDetails.CounterpartyMax, MinimumLength = ContractDetails.CounterpartyMin)]
    public string CounterpartyName { get; set; } = string.Empty;

    [Display(Name = "Type")]
    public ContractType ContractType { get; set; } = ContractType.Services;

    [Display(Name = "Value (USD)")]
    [Range(0, 10_000_000)]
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
    [Range(0, ContractDetails.RenewalNoticeMax)]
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
}

/// <summary>Query-string filter for the contract list (spec §7).</summary>
public sealed class ContractFilter
{
    public List<ContractStatus> Status { get; set; } = [];

    public ContractType? Type { get; set; }

    public string? Q { get; set; }

    public string? Counterparty { get; set; }

    public decimal? ValueMin { get; set; }

    public decimal? ValueMax { get; set; }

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
        ExpiringSoon = ExpiringSoon,
        OwnerId = Mine ? userId : null,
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

    public required IReadOnlyList<Contract> MyDrafts { get; init; }

    public IReadOnlyList<Contract>? AwaitingReview { get; init; }

    public IReadOnlyList<Contract>? AwaitingApproval { get; init; }

    public required IReadOnlyList<Contract> ExpiringSoon { get; init; }

    public required int UnreadNotifications { get; init; }
}

public sealed class UserFormModel
{
    [Required]
    [Display(Name = "User name")]
    [StringLength(100, MinimumLength = 3)]
    public string UserName { get; set; } = string.Empty;

    [Required]
    [Display(Name = "Display name")]
    [StringLength(100)]
    public string DisplayName { get; set; } = string.Empty;

    [Required]
    [EmailAddress]
    public string Email { get; set; } = string.Empty;

    [Required]
    [DataType(DataType.Password)]
    [StringLength(200, MinimumLength = 12)]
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
