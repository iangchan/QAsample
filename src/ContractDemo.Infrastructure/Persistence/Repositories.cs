using ContractDemo.Application;
using ContractDemo.Domain;
using Microsoft.EntityFrameworkCore;

namespace ContractDemo.Infrastructure.Persistence;

public sealed class ContractRepository(AppDbContext db) : IContractRepository
{
    public Task<Contract?> GetAsync(Guid id, CancellationToken ct) =>
        db.Contracts
            .Include(c => c.Approvals)
            .Include(c => c.ReviewComments)
            .AsSplitQuery()
            .FirstOrDefaultAsync(c => c.Id == id, ct);

    public void Add(Contract contract) => db.Contracts.Add(contract);

    public async Task<PagedResult<Contract>> SearchAsync(ContractQuery query, ContractVisibility visibility, DateOnly today, CancellationToken ct)
    {
        var owner = visibility.DraftsOwnedBy;
        var q = db.Contracts.AsNoTracking()
            .Where(c => c.Status != ContractStatus.Draft || visibility.AllDrafts || c.OwnerId == owner);

        if (query.Statuses is { Count: > 0 } statuses)
        {
            q = q.Where(c => statuses.Contains(c.Status));
        }

        if (query.ContractType is { } type)
        {
            q = q.Where(c => c.ContractType == type);
        }

        if (!string.IsNullOrWhiteSpace(query.Counterparty))
        {
            var counterparty = query.Counterparty.Trim();
            q = q.Where(c => c.CounterpartyName.Contains(counterparty));
        }

        if (query.ValueMin is { } min)
        {
            q = q.Where(c => c.Value >= min);
        }

        if (query.ValueMax is { } max)
        {
            q = q.Where(c => c.Value <= max);
        }

        if (query.StartFrom is { } startFrom)
        {
            q = q.Where(c => c.StartDate >= startFrom);
        }

        if (query.StartTo is { } startTo)
        {
            q = q.Where(c => c.StartDate <= startTo);
        }

        if (query.EndFrom is { } endFrom)
        {
            q = q.Where(c => c.EndDate >= endFrom);
        }

        if (query.EndTo is { } endTo)
        {
            q = q.Where(c => c.EndDate <= endTo);
        }

        if (!string.IsNullOrWhiteSpace(query.OwnerId))
        {
            q = q.Where(c => c.OwnerId == query.OwnerId);
        }

        if (query is { Queue: { } queue, QueueUserId: { } queueUser })
        {
            q = q.Where(ContractQueues.Predicate(queue, queueUser));
        }

        if (query.ExpiringSoon)
        {
            // BR-08: today >= EndDate - RenewalNoticeDays
            q = q.Where(c => c.Status == ContractStatus.Active && c.EndDate.AddDays(-c.RenewalNoticeDays) <= today);
        }

        if (!string.IsNullOrWhiteSpace(query.Q))
        {
            var term = query.Q.Trim();
            q = q.Where(c => c.ReferenceNumber.StartsWith(term) || c.Title.Contains(term) || c.CounterpartyName.Contains(term));
        }

        var total = await q.CountAsync(ct);
        var items = await Sort(q, query.Sort, query.IsDescending)
            .Skip((query.Page - 1) * query.PageSize)
            .Take(query.PageSize)
            .ToListAsync(ct);

        return new PagedResult<Contract>(items, total, query.Page, query.PageSize);
    }

    public async Task<IReadOnlyList<Contract>> GetForDailyJobAsync(CancellationToken ct) =>
        await db.Contracts
            .IgnoreQueryFilters([QueryFilters.Tenant]) // every organization; deleted ones stay hidden
            .Where(c => c.Status == ContractStatus.Approved || c.Status == ContractStatus.Active)
            .OrderBy(c => c.Id)
            .ToListAsync(ct);

    public async Task<int> NextReferenceNumberAsync(Guid organizationId, int year, CancellationToken ct)
    {
        // HOLDLOCK makes the read-increment atomic, so concurrent creates never share a number (CT-01).
        var yearValue = (short)year;
        var numbers = await db.Database.SqlQuery<int>($"""
            MERGE [ReferenceCounters] WITH (HOLDLOCK) AS t
            USING (SELECT {organizationId} AS OrganizationId, {yearValue} AS [Year]) AS s
                ON t.OrganizationId = s.OrganizationId AND t.[Year] = s.[Year]
            WHEN MATCHED THEN UPDATE SET LastNumber = t.LastNumber + 1
            WHEN NOT MATCHED THEN INSERT (OrganizationId, [Year], LastNumber) VALUES (s.OrganizationId, s.[Year], 1)
            OUTPUT inserted.LastNumber AS [Value];
            """).ToListAsync(ct);
        return numbers.Single();
    }

    private static IQueryable<Contract> Sort(IQueryable<Contract> q, ContractSort sort, bool descending) => sort switch
    {
        ContractSort.ReferenceNumber => descending ? q.OrderByDescending(c => c.ReferenceNumber) : q.OrderBy(c => c.ReferenceNumber),
        ContractSort.Title => descending ? q.OrderByDescending(c => c.Title) : q.OrderBy(c => c.Title),
        ContractSort.CounterpartyName => descending ? q.OrderByDescending(c => c.CounterpartyName) : q.OrderBy(c => c.CounterpartyName),
        ContractSort.Value => descending ? q.OrderByDescending(c => c.Value) : q.OrderBy(c => c.Value),
        ContractSort.StartDate => descending ? q.OrderByDescending(c => c.StartDate) : q.OrderBy(c => c.StartDate),
        ContractSort.EndDate => descending ? q.OrderByDescending(c => c.EndDate) : q.OrderBy(c => c.EndDate),
        ContractSort.Status => descending ? q.OrderByDescending(c => c.Status) : q.OrderBy(c => c.Status),
        _ => descending ? q.OrderByDescending(c => c.UpdatedAt) : q.OrderBy(c => c.UpdatedAt),
    };
}

public sealed class AuditRepository(AppDbContext db) : IAuditRepository
{
    public void Add(AuditEntry entry) => db.AuditEntries.Add(entry);

    public async Task<PagedResult<AuditEntry>> SearchAsync(AuditQuery query, CancellationToken ct)
    {
        var q = db.AuditEntries.AsNoTracking();
        if (query.OrganizationId is { } org)
        {
            q = q.Where(a => a.OrganizationId == org);
        }

        if (!string.IsNullOrWhiteSpace(query.EntityType))
        {
            q = q.Where(a => a.EntityType == query.EntityType);
        }

        if (!string.IsNullOrWhiteSpace(query.EntityId))
        {
            q = q.Where(a => a.EntityId == query.EntityId);
        }

        if (!string.IsNullOrWhiteSpace(query.ActorUserId))
        {
            q = q.Where(a => a.ActorUserId == query.ActorUserId);
        }

        if (!string.IsNullOrWhiteSpace(query.Action))
        {
            q = q.Where(a => a.Action == query.Action);
        }

        var total = await q.CountAsync(ct);
        var ordered = query.OldestFirst ? q.OrderBy(a => a.Id) : q.OrderByDescending(a => a.Id);
        var items = await ordered.Skip((query.Page - 1) * query.PageSize).Take(query.PageSize).ToListAsync(ct);
        return new PagedResult<AuditEntry>(items, total, query.Page, query.PageSize);
    }
}

public sealed class NotificationRepository(AppDbContext db) : INotificationRepository
{
    public void Add(Notification notification) => db.Notifications.Add(notification);

    public Task<Notification?> GetAsync(Guid id, CancellationToken ct) =>
        db.Notifications.FirstOrDefaultAsync(n => n.Id == id, ct);

    public async Task<IReadOnlyList<Notification>> ForUserAsync(string userId, bool unreadOnly, CancellationToken ct) =>
        await db.Notifications.AsNoTracking()
            .Where(n => n.UserId == userId && (!unreadOnly || n.ReadAt == null))
            .OrderByDescending(n => n.CreatedAt)
            .Take(100)
            .ToListAsync(ct);

    public Task<int> UnreadCountAsync(string userId, CancellationToken ct) =>
        db.Notifications.CountAsync(n => n.UserId == userId && n.ReadAt == null, ct);
}

public sealed class JobRunRepository(AppDbContext db) : IJobRunRepository
{
    public Task<bool> HasSucceededAsync(string jobName, DateOnly runDate, CancellationToken ct) =>
        db.JobRuns.AnyAsync(j => j.JobName == jobName && j.RunDate == runDate && j.Status == JobRunStatus.Succeeded, ct);

    public void Add(JobRun run) => db.JobRuns.Add(run);
}
