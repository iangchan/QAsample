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
