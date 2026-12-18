using ContractDemo.Application;
using ContractDemo.Infrastructure.Seeding;
using ContractDemo.UnitTests.TestSupport;
using ContractDemo.Web.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using static ContractDemo.UnitTests.TestSupport.TestData;

namespace ContractDemo.UnitTests.Web;

/// <summary>Job mode (JOB-03, DM-03, ADR 0021): which jobs run where, and the exit codes Container Apps sees.</summary>
public sealed class JobRunnerTests
{
    private static ServiceProvider Services(bool demoEnabled, Action<IServiceCollection>? configure = null)
    {
        var services = new ServiceCollection();
        services.AddSingleton<ILoggerFactory>(NullLoggerFactory.Instance);
        services.AddSingleton(new DemoOptions { Enabled = demoEnabled });
        configure?.Invoke(services);
        return services.BuildServiceProvider();
    }

    private static void AddDailyJob(IServiceCollection services)
    {
        var clock = new FakeClock(Now);
        services.AddScoped(_ => new DailyJobService(
            new InMemoryContractRepository(), new FakeJobRunRepository(), new FakeUnitOfWork(),
            new AuditWriter(new FakeAuditRepository(), clock),
            new NotificationWriter(new FakeNotificationRepository(), new FakeUserDirectory(), clock),
            clock, NullLogger<DailyJobService>.Instance));
    }

    [Fact]
    [Trait("Requirement", "JOB-03")]
    public async Task Daily_Succeeds_ReturnsZero()
    {
        await using var services = Services(demoEnabled: false, AddDailyJob);

        Assert.Equal(0, await JobRunner.RunAsync(services, JobRunner.Daily, Ct));
    }

    [Fact]
    [Trait("Requirement", "JOB-03")]
    public async Task Daily_WhenItThrows_ReturnsOne()
    {
        await using var services = Services(demoEnabled: true,
            s => s.AddScoped<DailyJobService>(_ => throw new InvalidOperationException("Database unreachable.")));

        Assert.Equal(1, await JobRunner.RunAsync(services, JobRunner.Daily, Ct));
    }

    [Fact]
    [Trait("Requirement", "DM-03")]
    public async Task DemoReset_WhenDemoIsOff_RefusesWithoutTouchingData()
    {
        // No DataSeeder is registered: had the runner tried to reset, resolving it would throw and return 1.
        await using var services = Services(demoEnabled: false);

        Assert.Equal(2, await JobRunner.RunAsync(services, JobRunner.DemoReset, Ct));
    }

    [Theory]
    [Trait("Requirement", "JOB-03")]
    [InlineData("")]
    [InlineData("nightly")]
    [InlineData("Daily")]
    public async Task UnknownJob_ReturnsTwo(string name)
    {
        await using var services = Services(demoEnabled: true, AddDailyJob);

        Assert.Equal(2, await JobRunner.RunAsync(services, name, Ct));
    }

    [Fact]
    [Trait("Requirement", "DM-01")]
    public void DemoSignIns_AreOneActiveBaselineAccountPerRole()
    {
        var listed = DataSeeder.DemoSignIns.Select(u => u.UserName).ToList();

        Assert.Equal(["viewer1", "author1", "reviewer1", "approver1", "admin1", "author.approver"], listed);
        Assert.All(DataSeeder.DemoSignIns, u => Assert.True(u.Active));
        Assert.Equal(
            DataSeeder.BaselineUsers.Select(u => string.Join('+', u.Roles)).Distinct().Order(),
            DataSeeder.DemoSignIns.Select(u => string.Join('+', u.Roles)).Order());
    }
}
