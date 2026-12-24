using ContractDemo.Application;
using ContractDemo.Infrastructure.Seeding;

namespace ContractDemo.Web.Infrastructure;

/// <summary>The public demo site (spec §10.4). On in prod only.</summary>
public sealed class DemoOptions
{
    public const string Section = "Demo";

    /// <summary>
    /// Lists the demo sign-ins on the sign-in page (DM-01) and allows the demo-reset job (DM-03),
    /// which deletes all data. Off everywhere but prod: dev and QA reset through test hooks.
    /// </summary>
    public bool Enabled { get; set; }

    /// <summary>
    /// When the weekly demo reset runs (DM-03), in UTC, for the warning banner (DM-04). The
    /// defaults match the reset job's schedule in Terraform (infra/modules/environment/jobs.tf,
    /// <c>demo_reset</c>); a unit test fails if they don't.
    /// </summary>
    public DayOfWeek ResetDay { get; set; } = DayOfWeek.Monday;

    public int ResetHourUtc { get; set; } = 5;

    /// <summary>How long before the reset every page shows the warning banner (DM-04).</summary>
    public int ResetWarningMinutes { get; set; } = 60;
}

/// <summary>
/// The warning shown on every page shortly before the weekly demo reset (DM-04): when it is, and
/// how many minutes are left. Only on the demo site, since nothing else is reset on a schedule.
/// </summary>
public sealed record DemoResetWarning(DateTimeOffset ResetAt, int MinutesLeft)
{
    /// <summary>The warning to show at <paramref name="now"/>, or null if there's none.</summary>
    public static DemoResetWarning? At(DemoOptions demo, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(demo);
        if (!demo.Enabled || demo.ResetWarningMinutes <= 0)
        {
            return null;
        }

        var resetAt = NextReset(demo, now);
        var left = resetAt - now;
        if (left > TimeSpan.FromMinutes(demo.ResetWarningMinutes))
        {
            return null;
        }

        // Rounded up, so the last minute says "1 minute", never "0 minutes".
        return new DemoResetWarning(resetAt, Math.Max(1, (int)Math.Ceiling(left.TotalMinutes)));
    }

    /// <summary>The first reset after <paramref name="now"/> (a reset exactly at now has already started).</summary>
    public static DateTimeOffset NextReset(DemoOptions demo, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(demo);
        var utc = now.ToUniversalTime();
        var daysAhead = ((int)demo.ResetDay - (int)utc.DayOfWeek + 7) % 7;
        var candidate = new DateTimeOffset(utc.Date, TimeSpan.Zero).AddDays(daysAhead).AddHours(demo.ResetHourUtc);
        return candidate > utc ? candidate : candidate.AddDays(7);
    }
}

/// <summary>
/// Job mode (spec JOB-03, DM-03, ADR 0021): started as <c>ContractDemo.Web --job &lt;name&gt;</c>, the
/// app runs one job and exits instead of serving requests. Azure Container Apps scheduled Jobs run
/// the same image as the web app this way, so a job always runs the build that was tested.
/// </summary>
public static class JobRunner
{
    public const string DemoReset = "demo-reset";
    public const string Daily = DailyJobService.JobName;

    public static readonly IReadOnlyList<string> Names = [DemoReset, Daily];

    /// <summary>Exit codes: 0 the job succeeded, 1 it failed, 2 it can't run here (unknown name, or not allowed).</summary>
    public static async Task<int> RunAsync(IServiceProvider services, string name, CancellationToken ct)
    {
        var logger = services.GetRequiredService<ILoggerFactory>().CreateLogger("ContractDemo.Jobs");
        if (!Names.Contains(name, StringComparer.Ordinal))
        {
            logger.LogError("Unknown job {Job}. Jobs: {Jobs}", name, string.Join(", ", Names));
            return 2;
        }

        var demo = services.GetRequiredService<DemoOptions>();
        if (name == DemoReset && !demo.Enabled)
        {
            // The reset deletes every contract and user: only the demo site may run it.
            logger.LogError("Refusing to run {Job}: Demo:Enabled is off in this environment", name);
            return 2;
        }

        try
        {
            await using var scope = services.CreateAsyncScope();
            if (name == DemoReset)
            {
                await scope.ServiceProvider.GetRequiredService<DataSeeder>().ResetAsync(ct);
                logger.LogInformation("Job {Job} succeeded: demo data restored to the baseline", name);
            }
            else
            {
                var result = await scope.ServiceProvider.GetRequiredService<DailyJobService>().RunAsync(ct);
                logger.LogInformation(
                    "Job {Job} succeeded for {RunDate}: already ran {AlreadyRan}, {Activated} activated, {Renewed} renewed, {Expired} expired, {Notified} expiring-soon notifications",
                    name, result.RunDate, result.AlreadyRan, result.Activated, result.Renewed, result.Expired, result.ExpiringNotified);
            }

            return 0;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "Job {Job} failed", name);
            return 1;
        }
    }
}
