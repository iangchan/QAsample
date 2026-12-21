using System.Security.Claims;
using System.Text;
using ContractDemo.Application;
using ContractDemo.Domain;
using ContractDemo.Infrastructure.Identity;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Identity;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace ContractDemo.Web.Infrastructure;

public static class RateLimitPolicies
{
    public const string SignIn = "sign-in";
}

public sealed class JwtOptions
{
    public const string Section = "Jwt";

    public string Issuer { get; set; } = "contractdemo";

    public string Audience { get; set; } = "contractdemo-api";

    /// <summary>At least 32 bytes. From configuration (Key Vault in Azure); never committed except the local example.</summary>
    public string SigningKey { get; set; } = string.Empty;

    public int LifetimeMinutes { get; set; } = 60;

    public SymmetricSecurityKey Key()
    {
        var bytes = Encoding.UTF8.GetBytes(SigningKey);
        if (bytes.Length < 32)
        {
            throw new InvalidOperationException("Jwt:SigningKey must be at least 32 bytes.");
        }

        return new SymmetricSecurityKey(bytes);
    }
}

public sealed record TokenResult(string AccessToken, DateTimeOffset ExpiresAt);

/// <summary>Issues API bearer tokens (AUTH-03).</summary>
public sealed class TokenService(JwtOptions options, UserManager<AppUser> users)
{
    public async Task<TokenResult> IssueAsync(AppUser user)
    {
        var expires = DateTimeOffset.UtcNow.AddMinutes(options.LifetimeMinutes);
        var claims = new List<Claim>
        {
            new(JwtRegisteredClaimNames.Sub, user.Id),
            new(JwtRegisteredClaimNames.UniqueName, user.UserName ?? user.Id),
            new(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString()),
            new(AppClaimTypes.DisplayName, user.DisplayName),
            new(AppClaimTypes.OrganizationId, user.OrganizationId.ToString()),
            new(AppClaimTypes.SecurityStamp, await users.GetSecurityStampAsync(user)),
        };
        claims.AddRange((await users.GetRolesAsync(user)).Select(r => new Claim("role", r)));

        var token = new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = options.Issuer,
            Audience = options.Audience,
            Subject = new ClaimsIdentity(claims),
            Expires = expires.UtcDateTime,
            SigningCredentials = new SigningCredentials(options.Key(), SecurityAlgorithms.HmacSha256),
        });
        return new TokenResult(token, expires);
    }

    public static void Configure(JwtBearerOptions bearer, JwtOptions options)
    {
        bearer.MapInboundClaims = false;
        bearer.TokenValidationParameters = new TokenValidationParameters
        {
            ValidIssuer = options.Issuer,
            ValidAudience = options.Audience,
            IssuerSigningKey = options.Key(),
            NameClaimType = JwtRegisteredClaimNames.UniqueName,
            RoleClaimType = "role",
            ClockSkew = TimeSpan.FromSeconds(30),
        };
        bearer.Events = new JwtBearerEvents
        {
            // RB-07: tokens stop working as soon as the user is deactivated or their roles change (new security stamp).
            OnTokenValidated = async context =>
            {
                var userManager = context.HttpContext.RequestServices.GetRequiredService<UserManager<AppUser>>();
                var userId = context.Principal?.FindFirstValue(JwtRegisteredClaimNames.Sub);
                var stamp = context.Principal?.FindFirstValue(AppClaimTypes.SecurityStamp);
                var user = userId is null ? null : await userManager.FindByIdAsync(userId);
                if (user is null || !user.IsActive || !string.Equals(stamp, user.SecurityStamp, StringComparison.Ordinal))
                {
                    context.Fail("The token is no longer valid.");
                }
            },
        };
    }
}

/// <summary>
/// Records sign-in attempts on real accounts in the audit trail (AU-01) without ever logging the
/// password (AU-04). What was typed in the user name box is never stored: someone who types their
/// password there by mistake would otherwise leave it in the log for every Admin to read. An entry
/// records the matched account's own user name.
///
/// An attempt that matches no account isn't about anyone, so it goes to the application logs
/// (without the typed text), not the audit trail.
/// </summary>
public sealed class SignInAuditor(AuditWriter audit, IUnitOfWork unitOfWork, ILogger<SignInAuditor> logger)
{
    public async Task RecordAsync(HttpContext context, AppUser? user, SignInResult result)
    {
        CountSignIn(context, user, result);

        if (user is null)
        {
            logger.LogInformation("Sign-in failed: the user name matches no account");
            return;
        }

        var actor = new Actor(
            user.Id,
            user.DisplayName,
            user.OrganizationId,
            new HashSet<string>(StringComparer.Ordinal),
            ActorFactory.CorrelationId(context));
        var entityId = user.Id;
        var details = new { userName = user.UserName };

        if (result.Succeeded)
        {
            audit.Record(actor, AuditActions.SignInSucceeded, AuditEntityTypes.User, entityId, details);
        }
        else
        {
            audit.Record(actor, AuditActions.SignInFailed, AuditEntityTypes.User, entityId, details);
            if (result.IsLockedOut)
            {
                audit.Record(actor, AuditActions.AccountLockedOut, AuditEntityTypes.User, entityId, details);
            }
        }

        await unitOfWork.SaveChangesAsync(context.RequestAborted);
    }

    /// <summary>
    /// OPS-04. The account tag names seeded demo accounts only, a small fixed set. Accounts an
    /// Admin creates are "other", and a name that matches no account is "unknown": what was typed
    /// is never a tag, so it can't leak or grow the number of series.
    /// </summary>
    internal static void CountSignIn(HttpContext context, AppUser? user, SignInResult result)
    {
        var outcome = result.Succeeded ? SignInOutcomes.Succeeded
            : result.IsLockedOut ? SignInOutcomes.LockedOut
            : SignInOutcomes.Failed;
        var account = user is null ? "unknown"
            : user.IsDemoAccount && user.UserName is { Length: > 0 } name ? name
            : "other";
        var channel = context.Request.Path.StartsWithSegments("/api") ? "api" : "web";
        AppMetrics.SignIn(outcome, account, channel);
    }
}
