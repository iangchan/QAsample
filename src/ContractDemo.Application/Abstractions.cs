using ContractDemo.Domain;

namespace ContractDemo.Application;

/// <summary>The only source of "now" in the application (spec ARCH-02).</summary>
public interface IClock
{
    DateTimeOffset UtcNow { get; }
}

public static class ClockExtensions
{
    /// <summary>Today's calendar date in UTC (spec CT-04).</summary>
    public static DateOnly Today(this IClock clock) => DateOnly.FromDateTime(clock.UtcNow.UtcDateTime);
}

/// <summary>Who is performing an action. Passed explicitly so jobs can act as the system.</summary>
public sealed record Actor(
    string? UserId,
    string DisplayName,
    Guid OrganizationId,
    IReadOnlySet<string> Roles,
    string CorrelationId)
{
    public const string SystemDisplayName = "System";

    public bool IsSystem => UserId is null;

    public static Actor System(Guid organizationId, string correlationId) =>
        new(null, SystemDisplayName, organizationId, new HashSet<string>(StringComparer.Ordinal), correlationId);

    public bool IsInRole(string role) => Roles.Contains(role);

    /// <summary>The user id for a human actor; throws for the system actor.</summary>
    public string RequireUserId() => UserId ?? throw new InvalidOperationException("This action needs a signed-in user.");
}

public interface IContractRepository
{
    /// <summary>Loads a contract with its approvals and comments. Excludes soft-deleted contracts.</summary>
    Task<Contract?> GetAsync(Guid id, CancellationToken ct);

    void Add(Contract contract);

    Task<PagedResult<Contract>> SearchAsync(ContractQuery query, ContractVisibility visibility, DateOnly today, CancellationToken ct);

    /// <summary>Approved and Active contracts across all organizations, for the daily job.</summary>
    Task<IReadOnlyList<Contract>> GetForDailyJobAsync(CancellationToken ct);

    /// <summary>Next sequential number for the organization and year (CT-01). Must run inside the creating transaction.</summary>
    Task<int> NextReferenceNumberAsync(Guid organizationId, int year, CancellationToken ct);
}

/// <summary>Which drafts a search may return (RB-04, SR-05). Non-draft contracts are always visible.</summary>
public sealed record ContractVisibility(bool AllDrafts, string? DraftsOwnedBy);

public interface IAuditRepository
{
    void Add(AuditEntry entry);

    Task<PagedResult<AuditEntry>> SearchAsync(AuditQuery query, CancellationToken ct);
}

public interface INotificationRepository
{
    void Add(Notification notification);

    Task<Notification?> GetAsync(Guid id, CancellationToken ct);

    Task<IReadOnlyList<Notification>> ForUserAsync(string userId, bool unreadOnly, CancellationToken ct);

    Task<int> UnreadCountAsync(string userId, CancellationToken ct);
}

public interface IJobRunRepository
{
    Task<bool> HasSucceededAsync(string jobName, DateOnly runDate, CancellationToken ct);

    void Add(JobRun run);
}

/// <summary>Read-only lookups of users, implemented over ASP.NET Core Identity.</summary>
public interface IUserDirectory
{
    /// <summary>Active users in the organization holding the role.</summary>
    Task<IReadOnlyList<string>> ActiveUserIdsInRoleAsync(Guid organizationId, string role, CancellationToken ct);

    Task<IReadOnlyDictionary<string, string>> DisplayNamesAsync(IEnumerable<string> userIds, CancellationToken ct);

    /// <summary>Everyone in the organization holding the role, deactivated users included, by display name.</summary>
    Task<IReadOnlyList<UserOption>> UsersInRoleAsync(Guid organizationId, string role, CancellationToken ct);
}

public sealed record UserOption(string Id, string DisplayName, bool IsActive);

/// <summary>Commits all pending changes atomically (spec LC-14).</summary>
public interface IUnitOfWork
{
    Task SaveChangesAsync(CancellationToken ct);

    /// <summary>Runs work inside one database transaction, retrying the whole unit on transient failures.</summary>
    Task<T> InTransactionAsync<T>(Func<CancellationToken, Task<T>> work, CancellationToken ct);
}

/// <summary>The resource doesn't exist or isn't visible to this user (HTTP 404, RB-04).</summary>
public class NotFoundException(string message = "Not found.") : Exception(message);

/// <summary>The user may see the resource but not perform this action (HTTP 403).</summary>
public class ForbiddenException(string message = "You don't have permission to do that.") : Exception(message);

/// <summary>The resource changed since the caller read it (HTTP 412, CT-05).</summary>
public class ConcurrencyException(string message = "This contract was changed by someone else. Reload it and try again.") : Exception(message);
