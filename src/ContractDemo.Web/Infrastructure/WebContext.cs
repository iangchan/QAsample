using System.Diagnostics;
using System.Security.Claims;
using ContractDemo.Application;
using ContractDemo.Domain;
using ContractDemo.Infrastructure.Identity;
using ContractDemo.Infrastructure.Persistence;

namespace ContractDemo.Web.Infrastructure;

/// <summary>Builds the Application-layer <see cref="Actor"/> from the signed-in principal (cookie or JWT).</summary>
public static class ActorFactory
{
    public static Actor FromPrincipal(ClaimsPrincipal principal, HttpContext context)
    {
        var userId = principal.FindFirstValue(ClaimTypes.NameIdentifier) ?? principal.FindFirstValue("sub")
            ?? throw new InvalidOperationException("The principal has no user id.");
        var displayName = principal.FindFirstValue(AppClaimTypes.DisplayName) ?? principal.Identity?.Name ?? userId;
        var organizationId = Guid.TryParse(principal.FindFirstValue(AppClaimTypes.OrganizationId), out var org) ? org : Organization.DefaultId;
        var roles = principal.Identities
            .SelectMany(i => i.FindAll(i.RoleClaimType))
            .Select(c => c.Value)
            .ToHashSet(StringComparer.Ordinal);

        return new Actor(userId, displayName, organizationId, roles, CorrelationId(context));
    }

    /// <summary>The request's trace id, shared by logs, audit entries and API error responses (AU-02, API-02).</summary>
    public static string CorrelationId(HttpContext context) => Activity.Current?.TraceId.ToString() ?? context.TraceIdentifier;

    public static Actor CurrentActor(this HttpContext context) => FromPrincipal(context.User, context);
}

/// <summary>The tenant is the signed-in user's organization; anonymous requests have none, so they see no contracts.</summary>
public sealed class HttpTenantContext(IHttpContextAccessor accessor) : ITenantContext
{
    public Guid? OrganizationId
    {
        get
        {
            var user = accessor.HttpContext?.User;
            if (user?.Identity?.IsAuthenticated != true)
            {
                return null;
            }

            return Guid.TryParse(user.FindFirstValue(AppClaimTypes.OrganizationId), out var org) ? org : null;
        }
    }
}

/// <summary>Build and deployment metadata for /version and the page footer (OPS-03, UI-04).</summary>
public sealed class VersionInfo
{
    public string Version { get; init; } = "0.1.0-local";

    public string CommitSha { get; init; } = "unknown";

    /// <summary>
    /// The Container Apps revision serving this request, from the platform's own
    /// CONTAINER_APP_REVISION variable; null outside Azure. The image digest is not reported
    /// here: an image can't contain its own digest, so the app could only repeat a value it
    /// was given. The deploy pipeline reads the digest from Azure instead (DEP-04).
    /// </summary>
    public string? Revision { get; init; }

    public string? BuildTime { get; init; }

    /// <summary>
    /// The CI run that built the image; null for local builds. The version only changes when
    /// the app does, so this tells apart two builds of the same version (CI-08).
    /// </summary>
    public string? CiRunNumber { get; init; }

    public string Environment { get; init; } = "Local";

    public bool IsProduction { get; init; }

    public string ShortSha => CommitSha.Length > 7 ? CommitSha[..7] : CommitSha;

    /// <summary>Footer text: environment, version and commit outside prod; version only in prod.</summary>
    public string FooterText => IsProduction ? Version : $"{Environment} · {Version} · {ShortSha}";

    public static VersionInfo FromConfiguration(IConfiguration config, IHostEnvironment env) => new()
    {
        Version = config["App:Version"] is { Length: > 0 } v ? v : "0.1.0-local",
        CommitSha = config["App:CommitSha"] is { Length: > 0 } sha ? sha : "unknown",
        Revision = config["CONTAINER_APP_REVISION"] is { Length: > 0 } rev ? rev : null,
        BuildTime = config["App:BuildTime"],
        CiRunNumber = config["App:CiRunNumber"] is { Length: > 0 } run ? run : null,
        Environment = config["App:EnvironmentName"] is { Length: > 0 } name ? name : env.EnvironmentName,
        IsProduction = env.IsProduction(),
    };
}

/// <summary>OPS-07: security headers on every response.</summary>
public sealed class SecurityHeadersMiddleware(RequestDelegate next)
{
    public Task InvokeAsync(HttpContext context)
    {
        var headers = context.Response.Headers;
        headers.XContentTypeOptions = "nosniff";
        headers["Referrer-Policy"] = "strict-origin-when-cross-origin";
        headers.XFrameOptions = "DENY";

        // Swagger UI needs inline scripts and styles; everything else is served from this origin only.
        headers.ContentSecurityPolicy = context.Request.Path.StartsWithSegments("/swagger")
            ? "default-src 'self'; script-src 'self' 'unsafe-inline'; style-src 'self' 'unsafe-inline'; img-src 'self' data:; frame-ancestors 'none'"
            : "default-src 'self'; img-src 'self' data:; frame-ancestors 'none'; form-action 'self'; base-uri 'self'";
        return next(context);
    }
}
