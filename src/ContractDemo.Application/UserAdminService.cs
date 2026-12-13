using ContractDemo.Domain;

namespace ContractDemo.Application;

public sealed record UserSummary(
    string Id,
    string UserName,
    string DisplayName,
    string? Email,
    bool IsActive,
    bool IsDemoAccount,
    IReadOnlyList<string> Roles);

public sealed record NewUser(string UserName, string DisplayName, string Email, string Password, IReadOnlyCollection<string> Roles);

/// <summary>Primitive user operations over ASP.NET Core Identity. The rules live in <see cref="UserAdminService"/>.</summary>
public interface IUserAccountStore
{
    Task<IReadOnlyList<UserSummary>> ListAsync(Guid organizationId, CancellationToken ct);

    Task<UserSummary?> GetAsync(Guid organizationId, string userId, CancellationToken ct);

    /// <summary>Creates the user; throws <see cref="ValidationException"/> for Identity failures (e.g. password policy).</summary>
    Task<string> CreateAsync(Guid organizationId, NewUser user, CancellationToken ct);

    Task SetRolesAsync(string userId, IReadOnlyCollection<string> roles, CancellationToken ct);

    /// <summary>Changes the active flag and invalidates existing sessions and tokens (RB-07).</summary>
    Task SetActiveAsync(string userId, bool active, CancellationToken ct);

    Task<int> CountActiveInRoleAsync(Guid organizationId, string role, CancellationToken ct);
}

/// <summary>Admin use cases (spec RB-05, RB-06, RB-07). Web UI only, never exposed through the API (RB-08).</summary>
public sealed class UserAdminService(IUserAccountStore store, IAuditRepository auditRepository, AuditWriter audit, IUnitOfWork unitOfWork)
{
    public Task<IReadOnlyList<UserSummary>> ListAsync(Actor actor, CancellationToken ct)
    {
        RequireAdmin(actor);
        return store.ListAsync(actor.OrganizationId, ct);
    }

    public async Task<UserSummary> GetAsync(Actor actor, string userId, CancellationToken ct)
    {
        RequireAdmin(actor);
        return await store.GetAsync(actor.OrganizationId, userId, ct) ?? throw new NotFoundException();
    }

    public async Task<string> CreateAsync(Actor actor, NewUser user, CancellationToken ct)
    {
        RequireAdmin(actor);
        Validate(user);

        var id = await store.CreateAsync(actor.OrganizationId, user with { DisplayName = user.DisplayName.Trim() }, ct);
        audit.Record(actor, AuditActions.UserCreated, AuditEntityTypes.User, id, new { user.UserName, user.DisplayName, roles = user.Roles });
        await unitOfWork.SaveChangesAsync(ct);
        return id;
    }

    /// <summary>
    /// The new user's field rules that Identity doesn't check (RB-01, AUTH-04, AUTH-08), all reported
    /// together. Public so the web form can show them alongside its own checks (CT-06). Identity checks
    /// the rest when the user is created: password length, user name characters, and that the user
    /// name and email aren't taken.
    /// </summary>
    public static void Validate(NewUser user)
    {
        var errors = new ValidationErrors();
        ValidateRoles(user.Roles ?? [], errors);
        if (string.IsNullOrWhiteSpace(user.DisplayName) || user.DisplayName.Trim().Length > 100)
        {
            errors.Add(nameof(NewUser.DisplayName), "Display name is required (at most 100 characters).");
        }

        if (!IsPersonalEmail(user.Email))
        {
            errors.Add(nameof(NewUser.Email), "Enter an email address on a full domain, like name@example.com.");
        }

        // AUTH-04: at least 12 characters (enforced by Identity) and must not contain the user name.
        if (!string.IsNullOrEmpty(user.UserName) && (user.Password ?? string.Empty).Contains(user.UserName, StringComparison.OrdinalIgnoreCase))
        {
            errors.Add(nameof(NewUser.Password), "The password can't contain the user name.");
        }

        errors.ThrowIfAny();
    }

    public async Task SetRolesAsync(Actor actor, string userId, IReadOnlyCollection<string> roles, CancellationToken ct)
    {
        RequireAdmin(actor);
        RequireNotSelf(actor, userId);
        var user = await GetAsync(actor, userId, ct);
        RequireNotDemo(user);

        var errors = new ValidationErrors();
        ValidateRoles(roles, errors);
        errors.ThrowIfAny();

        // RB-06: removing Admin from the last active Admin is rejected.
        if (user.IsActive && user.Roles.Contains(Roles.Admin) && !roles.Contains(Roles.Admin))
        {
            await RequireAnotherActiveAdminAsync(actor, ct);
        }

        await store.SetRolesAsync(userId, roles, ct);
        audit.Record(actor, AuditActions.UserRolesChanged, AuditEntityTypes.User, userId,
            new { from = user.Roles.Order(StringComparer.Ordinal), to = roles.Order(StringComparer.Ordinal) });
        await unitOfWork.SaveChangesAsync(ct);
    }

    public async Task SetActiveAsync(Actor actor, string userId, bool active, CancellationToken ct)
    {
        RequireAdmin(actor);
        RequireNotSelf(actor, userId);
        var user = await GetAsync(actor, userId, ct);
        RequireNotDemo(user);

        if (user.IsActive == active)
        {
            return;
        }

        if (!active && user.Roles.Contains(Roles.Admin))
        {
            await RequireAnotherActiveAdminAsync(actor, ct);
        }

        await store.SetActiveAsync(userId, active, ct);
        audit.Record(actor, active ? AuditActions.UserReactivated : AuditActions.UserDeactivated, AuditEntityTypes.User, userId);
        await unitOfWork.SaveChangesAsync(ct);
    }

    public Task<PagedResult<AuditEntry>> AuditLogAsync(Actor actor, AuditQuery query, CancellationToken ct)
    {
        RequireAdmin(actor);
        var errors = new ValidationErrors();
        if (query.Page < 1)
        {
            errors.Add(nameof(query.Page), "Page must be 1 or more.");
        }

        if (query.PageSize is < 1 or > 100)
        {
            errors.Add(nameof(query.PageSize), "Page size must be 1–100.");
        }

        errors.ThrowIfAny();
        return auditRepository.SearchAsync(query with { OrganizationId = actor.OrganizationId, OldestFirst = false }, ct);
    }

    private async Task RequireAnotherActiveAdminAsync(Actor actor, CancellationToken ct)
    {
        if (await store.CountActiveInRoleAsync(actor.OrganizationId, Roles.Admin, ct) <= 1)
        {
            throw new DomainException(ErrorCodes.LastAdmin, "At least one active Admin must remain.");
        }
    }

    /// <summary>RB-01: every user has at least one role, and only known roles.</summary>
    private static void ValidateRoles(IReadOnlyCollection<string> roles, ValidationErrors errors)
    {
        if (roles.Count == 0)
        {
            errors.Add("Roles", "Select at least one role.");
        }

        foreach (var role in roles.Where(r => !Roles.All.Contains(r)))
        {
            errors.Add("Roles", $"Unknown role '{role}'.");
        }
    }

    /// <summary>
    /// AUTH-08: users are people, so their address is on a dotted domain ("example.com"). A dotless
    /// domain ("localhost", "intranet") names one machine or a local network. The format itself
    /// is checked by the form; this checks the domain has two or more non-empty labels.
    /// </summary>
    internal static bool IsPersonalEmail(string? email)
    {
        var at = email?.LastIndexOf('@') ?? -1;
        if (at <= 0)
        {
            return false;
        }

        var labels = email![(at + 1)..].Trim().Split('.');
        return labels.Length >= 2 && labels.All(l => l.Length > 0);
    }

    private static void RequireAdmin(Actor actor)
    {
        if (!actor.IsInRole(Roles.Admin))
        {
            throw new ForbiddenException();
        }
    }

    /// <summary>RB-05: Admins can't change their own roles or deactivate themselves.</summary>
    private static void RequireNotSelf(Actor actor, string userId)
    {
        if (string.Equals(actor.UserId, userId, StringComparison.Ordinal))
        {
            throw new DomainException(ErrorCodes.SelfModification, "You can't change your own roles or deactivate your own account.");
        }
    }

    /// <summary>DM-02: demo accounts can't have their roles changed.</summary>
    private static void RequireNotDemo(UserSummary user)
    {
        if (user.IsDemoAccount)
        {
            throw new DomainException(ErrorCodes.DemoAccount, "Demo accounts can't be changed.");
        }
    }
}
