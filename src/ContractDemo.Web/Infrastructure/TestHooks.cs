using System.Security.Cryptography;
using System.Text;
using ContractDemo.Application;
using ContractDemo.Infrastructure.Seeding;
using ContractDemo.Infrastructure.Time;

namespace ContractDemo.Web.Infrastructure;

public sealed class TestHookOptions
{
    public const string Section = "TestHooks";

    public bool Enabled { get; set; }

    /// <summary>Required in the X-Test-Key header (TH-03).</summary>
    public string Key { get; set; } = string.Empty;

    /// <summary>TH-01: hooks exist only outside Production, and only when explicitly enabled with a key.</summary>
    public static bool IsEnabled(IConfiguration config, IHostEnvironment env)
    {
        var options = config.GetSection(Section).Get<TestHookOptions>() ?? new TestHookOptions();
        return !env.IsProduction() && options.Enabled && !string.IsNullOrWhiteSpace(options.Key);
    }
}

public sealed record SeedRequest(string Scenario);

/// <summary>Either an absolute time or a relative move. Exactly one of the fields is set.</summary>
public sealed record ClockRequest(DateTimeOffset? UtcNow, int? AdvanceDays, long? AdvanceSeconds);

/// <summary>Test-only endpoints (spec §10.3). Not mapped at all in production, so the routes return 404 there (TH-02).</summary>
public static class TestHookEndpoints
{
    public const string KeyHeader = "X-Test-Key";

    public static void MapTestHooks(this IEndpointRouteBuilder app, string key)
    {
        var hooks = app.MapGroup("/api/test")
            .AddEndpointFilter(new TestKeyFilter(key))
            .ExcludeFromDescription();

        hooks.MapPost("/reset", async (DataSeeder seeder, CancellationToken ct) =>
        {
            await seeder.ResetAsync(ct);
            return Results.NoContent();
        });

        hooks.MapPost("/seed", async (SeedRequest request, DataSeeder seeder, CancellationToken ct) =>
        {
            await seeder.SeedScenarioAsync(request.Scenario, ct);
            return Results.NoContent();
        });

        hooks.MapGet("/clock", (TestClockService clock, CancellationToken ct) => clock.GetAsync(ct));

        hooks.MapPut("/clock", async (ClockRequest request, TestClockService clock, CancellationToken ct) =>
        {
            var set = new[] { request.UtcNow is not null, request.AdvanceDays is not null, request.AdvanceSeconds is not null }.Count(b => b);
            if (set != 1)
            {
                return Results.ValidationProblem(new Dictionary<string, string[]>
                {
                    ["clock"] = ["Set exactly one of utcNow, advanceDays or advanceSeconds."],
                });
            }

            var result = request.UtcNow is { } now ? await clock.SetAsync(now, ct)
                : request.AdvanceDays is { } days ? await clock.AdvanceAsync(TimeSpan.FromDays(days), ct)
                : await clock.AdvanceAsync(TimeSpan.FromSeconds(request.AdvanceSeconds!.Value), ct);
            return Results.Ok(result);
        });

        hooks.MapDelete("/clock", (TestClockService clock, CancellationToken ct) => clock.ResetAsync(ct));

        hooks.MapPost("/jobs/daily", (DailyJobService job, CancellationToken ct) => job.RunAsync(ct));
    }

    private sealed class TestKeyFilter(string key) : IEndpointFilter
    {
        private readonly byte[] _key = Encoding.UTF8.GetBytes(key);

        public ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
        {
            var supplied = Encoding.UTF8.GetBytes(context.HttpContext.Request.Headers[KeyHeader].ToString());
            if (!CryptographicOperations.FixedTimeEquals(supplied, _key))
            {
                return ValueTask.FromResult<object?>(Results.Problem(
                    ApiExceptionFilter.Problem(context.HttpContext, StatusCodes.Status401Unauthorized, "test_hooks.invalid_key", "A valid X-Test-Key header is required.")));
            }

            return next(context);
        }
    }
}
