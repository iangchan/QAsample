using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.RateLimiting;
using ContractDemo.Application;
using ContractDemo.Domain;
using ContractDemo.Infrastructure;
using ContractDemo.Infrastructure.Persistence;
using ContractDemo.Infrastructure.Seeding;
using ContractDemo.Web.Infrastructure;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection.Extensions;

var builder = WebApplication.CreateBuilder(args);
var config = builder.Configuration;
var env = builder.Environment;

// OPS-05: structured JSON logs, with the trace id in every scope.
builder.Logging.ClearProviders();
builder.Logging.AddJsonConsole(o =>
{
    o.IncludeScopes = true;
    o.TimestampFormat = "yyyy-MM-ddTHH:mm:ss.fffZ";
    o.UseUtcTimestamp = true;
});

var testHooksEnabled = TestHookOptions.IsEnabled(config, env);
var versionInfo = VersionInfo.FromConfiguration(config, env);
var jwtOptions = config.GetSection(JwtOptions.Section).Get<JwtOptions>() ?? new JwtOptions();
var dbStartup = config.GetSection(DatabaseStartupOptions.Section).Get<DatabaseStartupOptions>() ?? new DatabaseStartupOptions();
var demo = config.GetSection(DemoOptions.Section).Get<DemoOptions>() ?? new DemoOptions();
if (demo.ResetHourUtc is < 0 or > 23)
{
    throw new InvalidOperationException("Demo:ResetHourUtc must be an hour from 0 to 23.");
}
var metrics = config.GetSection(MetricsOptions.Section).Get<MetricsOptions>() ?? new MetricsOptions();

builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<ITenantContext, HttpTenantContext>();
builder.Services.AddApplication();
builder.Services.AddInfrastructure(config, testHooksEnabled);
builder.Services.AddSingleton(versionInfo);
builder.Services.AddSingleton(jwtOptions);
builder.Services.AddSingleton(dbStartup);
builder.Services.AddSingleton(demo);
builder.Services.TryAddSingleton(TimeProvider.System); // the reset warning (DM-04)
builder.Services.AddScoped<TokenService>();
builder.Services.AddScoped<SignInAuditor>();
builder.Services.AddHostedService<DatabaseInitializer>();
// OPS-04: metrics are pushed to Grafana Cloud once a minute, where an endpoint is configured.
builder.Services.AddAppMetrics(metrics, versionInfo);

// Cookies for the web UI (AUTH-02), bearer tokens for the API (AUTH-03).
builder.Services.AddAuthentication()
    .AddJwtBearer(JwtBearerDefaults.AuthenticationScheme, bearer => TokenService.Configure(bearer, jwtOptions));
builder.Services.ConfigureApplicationCookie(cookie =>
{
    cookie.LoginPath = "/account/login";
    cookie.LogoutPath = "/account/logout";
    cookie.AccessDeniedPath = "/account/access-denied";
    cookie.Cookie.Name = "contractdemo.auth";
    cookie.Cookie.HttpOnly = true;
    cookie.Cookie.SameSite = SameSiteMode.Lax;
    cookie.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
    cookie.ExpireTimeSpan = TimeSpan.FromHours(8);
    cookie.SlidingExpiration = true;
});
// The anti-forgery cookie follows the same Secure rule as the sign-in cookie. ASP.NET leaves the
// flag off it by default; the ZAP baseline scan (SEC-01) found it.
builder.Services.AddAntiforgery(antiforgery => antiforgery.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest);
builder.Services.AddAuthorization();

builder.Services
    .AddControllersWithViews(options =>
    {
        options.Filters.Add(new AutoValidateAntiforgeryTokenAttribute());
        // Dates in forms and query strings are yyyy-MM-dd only (UI-06).
        options.ModelBinderProviders.Insert(0, new IsoDateModelBinderProvider());
    })
    .AddJsonOptions(json =>
    {
        json.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter());
        json.JsonSerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.CamelCase;
    })
    .ConfigureApiBehaviorOptions(api =>
    {
        // Model-binding failures (e.g. an unknown enum value) use the same problem format as everything else (API-02).
        api.InvalidModelStateResponseFactory = context =>
        {
            var problem = new ValidationProblemDetails(context.ModelState)
            {
                Status = StatusCodes.Status400BadRequest,
                Title = "One or more fields are invalid.",
                Type = "https://httpstatuses.io/400",
                Instance = context.HttpContext.Request.Path,
            };
            problem.Extensions["code"] = ErrorCodes.Validation;
            problem.Extensions["traceId"] = ActorFactory.CorrelationId(context.HttpContext);
            return new BadRequestObjectResult(problem); // ProblemContentType labels it application/problem+json
        };
    });
builder.Services.ConfigureHttpJsonOptions(json => json.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));
// Problem details the framework writes itself (status-code pages for /api, [ApiController] client
// errors such as 415) get the same code and trace id as ours (API-02).
builder.Services.AddProblemDetails(options => options.CustomizeProblemDetails = context =>
{
    context.ProblemDetails.Extensions.TryAdd("code", ApiExceptionFilter.CodeFor(context.ProblemDetails.Status ?? context.HttpContext.Response.StatusCode));
    context.ProblemDetails.Extensions["traceId"] = ActorFactory.CorrelationId(context.HttpContext);
});

// AUTH-06: sign-in attempts per minute per client IP (the forwarded client address, see
// below). Generous on purpose: it slows one source trying many accounts, while several
// people on one network can still sign in. Guessing one account's password is stopped by
// lockout (AUTH-05), not here.
var signInPerMinute = builder.Configuration.GetValue("RateLimits:SignInPerMinute", 60);
if (signInPerMinute < 1)
{
    throw new InvalidOperationException("RateLimits:SignInPerMinute must be 1 or more.");
}

builder.Services.AddRateLimiter(limiter =>
{
    limiter.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    limiter.AddPolicy(RateLimitPolicies.SignIn, context => RateLimitPartition.GetFixedWindowLimiter(
        context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = signInPerMinute, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
    limiter.OnRejected = async (context, ct) =>
    {
        var problem = ApiExceptionFilter.Problem(context.HttpContext, StatusCodes.Status429TooManyRequests, "rate_limited", "Too many sign-in attempts. Try again in a minute.");
        await context.HttpContext.Response.WriteAsJsonAsync(problem, (JsonSerializerOptions?)null, "application/problem+json", ct);
    };
});

// Azure Container Apps terminates TLS at its ingress and forwards the original scheme and client IP.
builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    options.KnownIPNetworks.Clear();
    options.KnownProxies.Clear();
});

builder.Services.AddHealthChecks()
    .AddDbContextCheck<AppDbContext>("database", tags: ["ready"])
    .AddCheck<MigrationsHealthCheck>("migrations", tags: ["ready"]);

if (!env.IsProduction())
{
    builder.Services.AddOpenApi();
}

var app = builder.Build();

// Job mode (JOB-03, DM-03, ADR 0021): `--job <name>` runs one job and exits, without starting the
// web server or the startup migrations and seeding. The exit code tells Container Apps the result.
if (config["job"] is { Length: > 0 } job)
{
    Environment.ExitCode = await JobRunner.RunAsync(app.Services, job, CancellationToken.None);
    await app.DisposeAsync(); // flushes the console logger before the process exits
    return;
}

app.UseForwardedHeaders();
app.UseMiddleware<SecurityHeadersMiddleware>();

if (env.IsDevelopment())
{
    app.UseDeveloperExceptionPage();
}
else
{
    app.UseExceptionHandler("/error");
    app.UseHsts();
}

// API responses with no body (401, 404 for unknown routes, …) get problem details; web pages get a friendly status page.
app.UseWhen(c => c.Request.Path.StartsWithSegments("/api"), api => api.UseStatusCodePages());
app.UseWhen(c => !c.Request.Path.StartsWithSegments("/api"), web => web.UseStatusCodePagesWithReExecute("/status/{0}"));

app.UseRouting();
app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();
// OPS-04: unique visitors per day, only where metrics are sent (after authentication, to tell
// whether the visitor is signed in).
if (metrics.Enabled)
{
    app.UseMiddleware<VisitorCountingMiddleware>();
    // The exporter is listening by then. Every seeded account is a demo account (DM-02).
    app.Lifetime.ApplicationStarted.Register(() => AppMetrics.ReportZeros(DataSeeder.BaselineUsers.Select(u => u.UserName)));
}

app.MapStaticAssets();

// OPS-01 / OPS-02
app.MapHealthChecks("/health/live", new HealthCheckOptions { Predicate = _ => false }).AllowAnonymous();
app.MapHealthChecks("/health/ready", new HealthCheckOptions { Predicate = check => check.Tags.Contains("ready") }).AllowAnonymous();

// OPS-03
app.MapGet("/version", (VersionInfo v) => Results.Ok(new
{
    version = v.Version,
    commitSha = v.CommitSha,
    environment = v.Environment,
    revision = v.Revision,
    buildTime = v.BuildTime,
    ciRunNumber = v.CiRunNumber,
})).AllowAnonymous();

if (!env.IsProduction())
{
    app.MapOpenApi().AllowAnonymous();
    app.UseSwaggerUI(ui =>
    {
        ui.SwaggerEndpoint("/openapi/v1.json", "ContractDemo API v1");
        ui.RoutePrefix = "swagger";
    });
}

if (testHooksEnabled)
{
    app.MapTestHooks(config[$"{TestHookOptions.Section}:Key"]!);
    app.Logger.LogWarning("Test hooks are ENABLED in environment {Environment}", env.EnvironmentName);
}

app.MapControllers();
app.MapControllerRoute(name: "default", pattern: "{controller=Home}/{action=Index}/{id?}").WithStaticAssets();

app.Run();

/// <summary>Entry point marker for integration tests (WebApplicationFactory).</summary>
public partial class Program;
