using ContractDemo.Infrastructure.Persistence;
using ContractDemo.Infrastructure.Seeding;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace ContractDemo.Web.Infrastructure;

public sealed class DatabaseStartupOptions
{
    public const string Section = "Database";

    /// <summary>Local development only. In Azure the pipeline applies migrations before traffic moves (DB-02).</summary>
    public bool MigrateOnStartup { get; set; }

    /// <summary>Seed the baseline dataset when the database is empty. Local development only.</summary>
    public bool SeedOnStartup { get; set; }
}

/// <summary>
/// Applies migrations and seed data after startup, in the background, so /health/live answers immediately
/// and /health/ready reports 503 until the database is reachable and current (OPS-02, OPS-06).
/// </summary>
public sealed class DatabaseInitializer(IServiceProvider services, DatabaseStartupOptions options, ILogger<DatabaseInitializer> logger)
    : BackgroundService
{
    private static readonly TimeSpan Deadline = TimeSpan.FromSeconds(90);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!options.MigrateOnStartup && !options.SeedOnStartup)
        {
            return;
        }

        var started = DateTimeOffset.UtcNow;
        var delay = TimeSpan.FromSeconds(1);
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await using var scope = services.CreateAsyncScope();
                var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                if (options.MigrateOnStartup)
                {
                    await db.Database.MigrateAsync(stoppingToken);
                    logger.LogInformation("Database migrations applied");
                }

                var seeder = scope.ServiceProvider.GetRequiredService<DataSeeder>();
                if (options.SeedOnStartup && await seeder.IsEmptyAsync(stoppingToken))
                {
                    await seeder.SeedBaselineAsync(stoppingToken);
                }

                return;
            }
            catch (Exception ex) when (ex is not OperationCanceledException && DateTimeOffset.UtcNow - started < Deadline)
            {
                logger.LogWarning(ex, "Database not ready yet; retrying in {Delay}", delay);
                await Task.Delay(delay, stoppingToken);
                delay = TimeSpan.FromSeconds(Math.Min(delay.TotalSeconds * 2, 15));
            }
        }
    }
}

/// <summary>OPS-02: ready only when the database is reachable and has no pending migrations.</summary>
public sealed class MigrationsHealthCheck(AppDbContext db) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        try
        {
            var pending = (await db.Database.GetPendingMigrationsAsync(cancellationToken)).ToList();
            return pending.Count == 0
                ? HealthCheckResult.Healthy("Migrations are current.")
                : HealthCheckResult.Unhealthy($"{pending.Count} migration(s) pending.");
        }
        catch (Exception ex)
        {
            return HealthCheckResult.Unhealthy("Database unreachable.", ex);
        }
    }
}
