using Microsoft.AspNetCore.Identity;

namespace ContractDemo.Infrastructure.Identity;

public sealed class AppUser : IdentityUser
{
    public string DisplayName { get; set; } = string.Empty;

    public bool IsActive { get; set; } = true;

    public bool IsDemoAccount { get; set; }

    public Guid OrganizationId { get; set; }
}

public static class AppClaimTypes
{
    public const string DisplayName = "display_name";
    public const string OrganizationId = "org_id";
    public const string SecurityStamp = "sstamp";
}

/// <summary>Roles inserted by migration (DB-06), with fixed ids so migrations stay stable.</summary>
public static class RoleSeed
{
    public static readonly IdentityRole[] Roles =
    [
        Role("9d1c3d1e-1a01-4c55-8f3a-000000000001", ContractDemo.Domain.Roles.Viewer),
        Role("9d1c3d1e-1a01-4c55-8f3a-000000000002", ContractDemo.Domain.Roles.Author),
        Role("9d1c3d1e-1a01-4c55-8f3a-000000000003", ContractDemo.Domain.Roles.Reviewer),
        Role("9d1c3d1e-1a01-4c55-8f3a-000000000004", ContractDemo.Domain.Roles.Approver),
        Role("9d1c3d1e-1a01-4c55-8f3a-000000000005", ContractDemo.Domain.Roles.Admin),
    ];

    private static IdentityRole Role(string id, string name) => new()
    {
        Id = id,
        Name = name,
        NormalizedName = name.ToUpperInvariant(),
        ConcurrencyStamp = id,
    };
}
