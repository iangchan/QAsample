using ContractDemo.Application;
using ContractDemo.UnitTests.TestSupport;
using Microsoft.Extensions.Logging.Abstractions;
using static ContractDemo.UnitTests.TestSupport.TestData;

namespace ContractDemo.UnitTests.Application;

/// <summary>The daily job (spec §6.3).</summary>
public sealed class DailyJobServiceTests
{
    private readonly InMemoryContractRepository _contracts = new();
    private readonly FakeAuditRepository _audit = new();
    private readonly FakeNotificationRepository _notifications = new();
    private readonly FakeJobRunRepository _jobRuns = new();
    private readonly FakeClock _clock = new(Now);
    private readonly DailyJobService _job;

    public DailyJobServiceTests()
    {
        _job = new DailyJobService(
            _contracts, _jobRuns, new FakeUnitOfWork(), new AuditWriter(_audit, _clock),
            new NotificationWriter(_notifications, new FakeUserDirectory(), _clock), _clock, NullLogger<DailyJobService>.Instance);
    }

    [Fact]
    [Trait("Requirement", "JOB-01")]
    public async Task Run_ActivatesRenewsExpiresAndNotifies()
    {
        var starting = Approved(Details(start: Today.AddDays(10)));
        var expiring = Active(Today.AddDays(-200), Today.AddDays(-1));
        var autoRenew = Active(Today.AddDays(-100), Today.AddDays(-1), RenewalType.Auto);
        var noticeDue = Active(Today.AddDays(-200), Today.AddDays(20));
        _contracts.Contracts.AddRange([starting, expiring, autoRenew, noticeDue]);
        _clock.UtcNow = Now.AddDays(10);

        var result = await _job.RunAsync(Ct);

        Assert.Equal(1, result.Activated);
        Assert.Equal(1, result.Renewed);
        Assert.Equal(1, result.Expired);
        Assert.Equal(1, result.ExpiringNotified);
        Assert.Equal(ContractStatus.Active, starting.Status);
        Assert.Equal(ContractStatus.Expired, expiring.Status);
        Assert.Equal(ContractStatus.Active, autoRenew.Status);
        Assert.All(_audit.Entries, e => Assert.Null(e.ActorUserId)); // JOB-04: the system is the actor
    }

    [Fact]
    [Trait("Requirement", "JOB-02")]
    public async Task Run_IsIdempotent_ForTheSameDate()
    {
        _contracts.Add(Active(Today.AddDays(-200), Today.AddDays(5)));

        var first = await _job.RunAsync(Ct);
        var second = await _job.RunAsync(Ct);

        Assert.False(first.AlreadyRan);
        Assert.True(second.AlreadyRan);
        Assert.Equal(0, second.ItemsChanged);
        Assert.Single(_jobRuns.Runs);
    }

    [Fact]
    [Trait("Requirement", "BR-09")]
    public async Task ExpiringSoon_NotifiesOwnerAndApprovers_Once()
    {
        _contracts.Add(Active(Today.AddDays(-200), Today.AddDays(5)));

        await _job.RunAsync(Ct);
        _clock.Advance(TimeSpan.FromDays(1));
        await _job.RunAsync(Ct);

        var recipients = _notifications.Items.Where(n => n.Type == NotificationTypes.ExpiringSoon).Select(n => n.UserId).ToList();
        Assert.Equal(new[] { Owner, Approver1, Approver2, Reviewer }, recipients);
    }
}
