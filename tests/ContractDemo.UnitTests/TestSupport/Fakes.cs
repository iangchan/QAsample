using ContractDemo.Application;

namespace ContractDemo.UnitTests.TestSupport;

public sealed class FakeClock(DateTimeOffset now) : IClock
{
    public DateTimeOffset UtcNow { get; set; } = now;

    public void Advance(TimeSpan by) => UtcNow = UtcNow.Add(by);
}

public sealed class FakeUnitOfWork : IUnitOfWork
{
    public int Saves { get; private set; }

    public int Transactions { get; private set; }

    public Task SaveChangesAsync(CancellationToken ct)
    {
        Saves++;
        return Task.CompletedTask;
    }

    public async Task<T> InTransactionAsync<T>(Func<CancellationToken, Task<T>> work, CancellationToken ct)
    {
        Transactions++;
        return await work(ct);
    }
}

public sealed class InMemoryContractRepository : IContractRepository
{
    public List<Contract> Contracts { get; } = [];

    public int ReferenceNumbersIssued { get; private set; }

    public Task<Contract?> GetAsync(Guid id, CancellationToken ct) =>
        Task.FromResult(Contracts.FirstOrDefault(c => c.Id == id && !c.IsDeleted));

    public void Add(Contract contract) => Contracts.Add(contract);

    public Task<PagedResult<Contract>> SearchAsync(ContractQuery query, ContractVisibility visibility, DateOnly today, CancellationToken ct)
    {
        var q = Contracts.Where(c => !c.IsDeleted)
            .Where(c => c.Status != ContractStatus.Draft || visibility.AllDrafts || c.OwnerId == visibility.DraftsOwnedBy);
        if (query.Statuses is { Count: > 0 } statuses)
        {
            q = q.Where(c => statuses.Contains(c.Status));
        }

        if (query.OwnerId is not null)
        {
            q = q.Where(c => c.OwnerId == query.OwnerId);
        }

        if (query.ExpiringSoon)
        {
            q = q.Where(c => c.IsExpiringSoon(today));
        }

        if (query is { Queue: { } queue, QueueUserId: { } queueUser })
        {
            q = q.Where(ContractQueues.Predicate(queue, queueUser).Compile());
        }

        var all = q.ToList();
        var page = all.Skip((query.Page - 1) * query.PageSize).Take(query.PageSize).ToList();
        return Task.FromResult(new PagedResult<Contract>(page, all.Count, query.Page, query.PageSize));
    }

    public Task<IReadOnlyList<Contract>> GetForDailyJobAsync(CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<Contract>>(Contracts
            .Where(c => !c.IsDeleted && c.Status is ContractStatus.Approved or ContractStatus.Active)
            .ToList());

    public Task<int> NextReferenceNumberAsync(Guid organizationId, int year, CancellationToken ct) => Task.FromResult(++ReferenceNumbersIssued);
}

public sealed class FakeAuditRepository : IAuditRepository
{
    public List<AuditEntry> Entries { get; } = [];

    public void Add(AuditEntry entry) => Entries.Add(entry);

    public Task<PagedResult<AuditEntry>> SearchAsync(AuditQuery query, CancellationToken ct)
    {
        var items = Entries.Where(e => (query.EntityId == null || e.EntityId == query.EntityId) && (query.EntityType == null || e.EntityType == query.EntityType)).ToList();
        return Task.FromResult(new PagedResult<AuditEntry>(items, items.Count, query.Page, query.PageSize));
    }
}

public sealed class FakeNotificationRepository : INotificationRepository
{
    public List<Notification> Items { get; } = [];

    public void Add(Notification notification) => Items.Add(notification);

    public Task<Notification?> GetAsync(Guid id, CancellationToken ct) => Task.FromResult(Items.FirstOrDefault(n => n.Id == id));

    public Task<IReadOnlyList<Notification>> ForUserAsync(string userId, bool unreadOnly, CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<Notification>>(Items.Where(n => n.UserId == userId && (!unreadOnly || n.ReadAt == null)).ToList());

    public Task<int> UnreadCountAsync(string userId, CancellationToken ct) => Task.FromResult(Items.Count(n => n.UserId == userId && n.ReadAt == null));
}

public sealed class FakeJobRunRepository : IJobRunRepository
{
    public List<JobRun> Runs { get; } = [];

    public Task<bool> HasSucceededAsync(string jobName, DateOnly runDate, CancellationToken ct) =>
        Task.FromResult(Runs.Any(r => r.JobName == jobName && r.RunDate == runDate && r.Status == JobRunStatus.Succeeded));

    public void Add(JobRun run) => Runs.Add(run);
}

public sealed class FakeUserDirectory : IUserDirectory
{
    public Dictionary<string, List<string>> UsersByRole { get; } = new(StringComparer.Ordinal)
    {
        [Roles.Reviewer] = [TestData.Reviewer, "user-reviewer-2", TestData.Owner],
        [Roles.Approver] = [TestData.Approver1, TestData.Approver2, TestData.Owner, TestData.Reviewer],
    };

    public Task<IReadOnlyList<string>> ActiveUserIdsInRoleAsync(Guid organizationId, string role, CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<string>>(UsersByRole.GetValueOrDefault(role, []));

    public Task<IReadOnlyDictionary<string, string>> DisplayNamesAsync(IEnumerable<string> userIds, CancellationToken ct) =>
        Task.FromResult<IReadOnlyDictionary<string, string>>(userIds.Distinct().ToDictionary(id => id, id => id));

    public Task<IReadOnlyList<UserOption>> UsersInRoleAsync(Guid organizationId, string role, CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<UserOption>>(UsersByRole.GetValueOrDefault(role, []).Select(id => new UserOption(id, id, true)).ToList());
}

public sealed class FakeUserAccountStore : IUserAccountStore
{
    public List<UserSummary> Users { get; } = [];

    public Task<IReadOnlyList<UserSummary>> ListAsync(Guid organizationId, CancellationToken ct) => Task.FromResult<IReadOnlyList<UserSummary>>(Users);

    public Task<UserSummary?> GetAsync(Guid organizationId, string userId, CancellationToken ct) => Task.FromResult(Users.FirstOrDefault(u => u.Id == userId));

    public Task<string> CreateAsync(Guid organizationId, NewUser user, CancellationToken ct)
    {
        var id = $"user-{Users.Count + 1}";
        Users.Add(new UserSummary(id, user.UserName, user.DisplayName, user.Email, true, false, user.Roles.ToList()));
        return Task.FromResult(id);
    }

    public Task SetRolesAsync(string userId, IReadOnlyCollection<string> roles, CancellationToken ct)
    {
        var i = Users.FindIndex(u => u.Id == userId);
        Users[i] = Users[i] with { Roles = roles.ToList() };
        return Task.CompletedTask;
    }

    public Task SetActiveAsync(string userId, bool active, CancellationToken ct)
    {
        var i = Users.FindIndex(u => u.Id == userId);
        Users[i] = Users[i] with { IsActive = active };
        return Task.CompletedTask;
    }

    public Task<int> CountActiveInRoleAsync(Guid organizationId, string role, CancellationToken ct) =>
        Task.FromResult(Users.Count(u => u.IsActive && u.Roles.Contains(role)));
}

public static class Actors
{
    public static Actor User(string userId, params string[] roles) =>
        new(userId, userId, TestData.Org, roles.ToHashSet(StringComparer.Ordinal), "test-correlation");

    public static Actor Author(string id = TestData.Owner) => User(id, Roles.Author);

    public static Actor Reviewer(string id = TestData.Reviewer) => User(id, Roles.Reviewer);

    public static Actor Approver(string id = TestData.Approver1) => User(id, Roles.Approver);

    public static Actor Viewer(string id = "user-viewer") => User(id, Roles.Viewer);

    public static Actor Admin(string id = "user-admin") => User(id, Roles.Admin);
}
