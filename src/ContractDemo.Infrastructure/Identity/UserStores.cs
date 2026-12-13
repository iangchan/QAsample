using ContractDemo.Application;
using ContractDemo.Domain;
using ContractDemo.Infrastructure.Persistence;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace ContractDemo.Infrastructure.Identity;

public sealed class UserDirectory(AppDbContext db) : IUserDirectory
{
    public async Task<IReadOnlyList<string>> ActiveUserIdsInRoleAsync(Guid organizationId, string role, CancellationToken ct) =>
        await (from u in db.Users
               join ur in db.UserRoles on u.Id equals ur.UserId
               join r in db.Roles on ur.RoleId equals r.Id
               where u.OrganizationId == organizationId && u.IsActive && r.Name == role
               select u.Id).ToListAsync(ct);

    public async Task<IReadOnlyDictionary<string, string>> DisplayNamesAsync(IEnumerable<string> userIds, CancellationToken ct)
    {
        var ids = userIds.Distinct(StringComparer.Ordinal).ToList();
        return await db.Users.Where(u => ids.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.DisplayName, StringComparer.Ordinal, ct);
    }

    public async Task<IReadOnlyList<UserOption>> UsersInRoleAsync(Guid organizationId, string role, CancellationToken ct) =>
        await (from u in db.Users
               join ur in db.UserRoles on u.Id equals ur.UserId
               join r in db.Roles on ur.RoleId equals r.Id
               where u.OrganizationId == organizationId && r.Name == role
               orderby u.DisplayName
               select new UserOption(u.Id, u.DisplayName, u.IsActive)).ToListAsync(ct);
}

public sealed class UserAccountStore(AppDbContext db, UserManager<AppUser> users) : IUserAccountStore
{
    public async Task<IReadOnlyList<UserSummary>> ListAsync(Guid organizationId, CancellationToken ct)
    {
        var list = await db.Users.AsNoTracking().Where(u => u.OrganizationId == organizationId).OrderBy(u => u.UserName).ToListAsync(ct);
        var roles = await RolesByUserAsync(list.Select(u => u.Id), ct);
        return list.Select(u => ToSummary(u, roles.GetValueOrDefault(u.Id, []))).ToList();
    }

    public async Task<UserSummary?> GetAsync(Guid organizationId, string userId, CancellationToken ct)
    {
        var user = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == userId && u.OrganizationId == organizationId, ct);
        if (user is null)
        {
            return null;
        }

        var roles = await RolesByUserAsync([user.Id], ct);
        return ToSummary(user, roles.GetValueOrDefault(user.Id, []));
    }

    public async Task<string> CreateAsync(Guid organizationId, NewUser user, CancellationToken ct)
    {
        var entity = new AppUser
        {
            UserName = user.UserName.Trim(),
            Email = user.Email.Trim(),
            EmailConfirmed = true,
            DisplayName = user.DisplayName,
            OrganizationId = organizationId,
            LockoutEnabled = true,
        };

        ThrowIfFailed(await users.CreateAsync(entity, user.Password));
        ThrowIfFailed(await users.AddToRolesAsync(entity, user.Roles));
        return entity.Id;
    }

    public async Task SetRolesAsync(string userId, IReadOnlyCollection<string> roles, CancellationToken ct)
    {
        var user = await users.FindByIdAsync(userId) ?? throw new NotFoundException();
        var current = await users.GetRolesAsync(user);
        ThrowIfFailed(await users.RemoveFromRolesAsync(user, current.Except(roles, StringComparer.Ordinal)));
        ThrowIfFailed(await users.AddToRolesAsync(user, roles.Except(current, StringComparer.Ordinal)));

        // Role changes take effect on the next security-stamp check (cookies) or token validation (API).
        ThrowIfFailed(await users.UpdateSecurityStampAsync(user));
    }

    public async Task SetActiveAsync(string userId, bool active, CancellationToken ct)
    {
        var user = await users.FindByIdAsync(userId) ?? throw new NotFoundException();
        user.IsActive = active;
        ThrowIfFailed(await users.UpdateAsync(user));

        // RB-07: a new security stamp invalidates existing cookies and API tokens.
        ThrowIfFailed(await users.UpdateSecurityStampAsync(user));
    }

    public Task<int> CountActiveInRoleAsync(Guid organizationId, string role, CancellationToken ct) =>
        (from u in db.Users
         join ur in db.UserRoles on u.Id equals ur.UserId
         join r in db.Roles on ur.RoleId equals r.Id
         where u.OrganizationId == organizationId && u.IsActive && r.Name == role
         select u.Id).CountAsync(ct);

    private async Task<Dictionary<string, List<string>>> RolesByUserAsync(IEnumerable<string> userIds, CancellationToken ct)
    {
        var ids = userIds.ToList();
        var pairs = await (from ur in db.UserRoles
                           join r in db.Roles on ur.RoleId equals r.Id
                           where ids.Contains(ur.UserId)
                           select new { ur.UserId, r.Name }).ToListAsync(ct);
        return pairs.GroupBy(p => p.UserId)
            .ToDictionary(g => g.Key, g => g.Select(p => p.Name!).Order(StringComparer.Ordinal).ToList(), StringComparer.Ordinal);
    }

    private static UserSummary ToSummary(AppUser u, List<string> roles) =>
        new(u.Id, u.UserName ?? string.Empty, u.DisplayName, u.Email, u.IsActive, u.IsDemoAccount, roles);

    private static void ThrowIfFailed(IdentityResult result)
    {
        if (result.Succeeded)
        {
            return;
        }

        var errors = new ValidationErrors();
        foreach (var error in result.Errors)
        {
            var field = error.Code.Contains("Password", StringComparison.Ordinal) ? "Password"
                : error.Code.Contains("UserName", StringComparison.Ordinal) ? "UserName"
                : error.Code.Contains("Email", StringComparison.Ordinal) ? "Email"
                : "User";
            errors.Add(field, error.Description);
        }

        errors.ThrowIfAny();
    }
}

/// <summary>Deactivated users can't sign in (RB-07).</summary>
public sealed class AppSignInManager(
    UserManager<AppUser> userManager,
    Microsoft.AspNetCore.Http.IHttpContextAccessor contextAccessor,
    IUserClaimsPrincipalFactory<AppUser> claimsFactory,
    Microsoft.Extensions.Options.IOptions<IdentityOptions> optionsAccessor,
    Microsoft.Extensions.Logging.ILogger<SignInManager<AppUser>> logger,
    Microsoft.AspNetCore.Authentication.IAuthenticationSchemeProvider schemes,
    IUserConfirmation<AppUser> confirmation)
    : SignInManager<AppUser>(userManager, contextAccessor, claimsFactory, optionsAccessor, logger, schemes, confirmation)
{
    public override async Task<bool> CanSignInAsync(AppUser user) => user.IsActive && await base.CanSignInAsync(user);
}

/// <summary>Adds display name, organization and security stamp claims to every principal.</summary>
public sealed class AppClaimsPrincipalFactory(
    UserManager<AppUser> userManager,
    RoleManager<IdentityRole> roleManager,
    Microsoft.Extensions.Options.IOptions<IdentityOptions> options)
    : UserClaimsPrincipalFactory<AppUser, IdentityRole>(userManager, roleManager, options)
{
    protected override async Task<System.Security.Claims.ClaimsIdentity> GenerateClaimsAsync(AppUser user)
    {
        var identity = await base.GenerateClaimsAsync(user);
        identity.AddClaim(new(AppClaimTypes.DisplayName, user.DisplayName));
        identity.AddClaim(new(AppClaimTypes.OrganizationId, user.OrganizationId.ToString()));
        return identity;
    }
}

/// <summary>AUTH-04: passwords can't contain the user name.</summary>
public sealed class NoUserNameInPasswordValidator : IPasswordValidator<AppUser>
{
    public Task<IdentityResult> ValidateAsync(UserManager<AppUser> manager, AppUser user, string? password)
    {
        if (!string.IsNullOrEmpty(user.UserName) && !string.IsNullOrEmpty(password)
            && password.Contains(user.UserName, StringComparison.OrdinalIgnoreCase))
        {
            return Task.FromResult(IdentityResult.Failed(new IdentityError
            {
                Code = "PasswordContainsUserName",
                Description = "The password can't contain the user name.",
            }));
        }

        return Task.FromResult(IdentityResult.Success);
    }
}
