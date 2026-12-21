using ContractDemo.Infrastructure.Identity;
using ContractDemo.UnitTests.TestSupport;
using ContractDemo.Web.Infrastructure;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using OpenTelemetry.Metrics;

namespace ContractDemo.UnitTests.Web;

/// <summary>Metrics (OPS-04, ADR 0023): what sign-ins count as, and when metrics are sent at all.</summary>
public sealed class MetricsTests
{
    private static DefaultHttpContext Request(string path)
    {
        var context = new DefaultHttpContext();
        context.Request.Path = path;
        return context;
    }

    private static IReadOnlyDictionary<string, string?> CountOne(string path, AppUser? user, SignInResult result)
    {
        using var metrics = new MetricRecorder();
        SignInAuditor.CountSignIn(Request(path), user, result);
        return Assert.Single(metrics.For("contractdemo.sign_ins")).Tags;
    }

    [Fact]
    [Trait("Requirement", "OPS-04")]
    public void SignIn_ToADemoAccount_IsCountedUnderItsName()
    {
        var tags = CountOne("/account/login", new AppUser { UserName = "approver1", IsDemoAccount = true }, SignInResult.Success);

        Assert.Equal("succeeded", tags["outcome"]);
        Assert.Equal("approver1", tags["account"]);
        Assert.Equal("web", tags["channel"]);
    }

    [Fact]
    [Trait("Requirement", "OPS-04")]
    public void SignIn_ToAnAccountAnAdminCreated_IsCountedAsOther()
    {
        // Admins can create any number of accounts, so their names would grow the series without limit.
        var tags = CountOne("/api/v1/auth/token", new AppUser { UserName = "jdoe", IsDemoAccount = false }, SignInResult.Failed);

        Assert.Equal("failed", tags["outcome"]);
        Assert.Equal("other", tags["account"]);
        Assert.Equal("api", tags["channel"]);
    }

    [Fact]
    [Trait("Requirement", "OPS-04")]
    public void SignIn_WithAnUnknownUserName_NeverTagsWhatWasTyped()
    {
        var tags = CountOne("/account/login", user: null, SignInResult.Failed);

        Assert.Equal("failed", tags["outcome"]);
        Assert.Equal("unknown", tags["account"]);
    }

    [Fact]
    [Trait("Requirement", "OPS-04")]
    public void SignIn_ThatLocksTheAccount_IsCountedAsLockedOut()
    {
        var tags = CountOne("/account/login", new AppUser { UserName = "author2", IsDemoAccount = false }, SignInResult.LockedOut);

        Assert.Equal("locked_out", tags["outcome"]);
    }

    [Fact]
    [Trait("Requirement", "OPS-04")]
    public void AddAppMetrics_WithNoEndpoint_SendsNothing()
    {
        var services = new ServiceCollection().AddAppMetrics(new MetricsOptions(), new VersionInfo());

        using var provider = services.BuildServiceProvider();
        Assert.Null(provider.GetService<MeterProvider>());
        Assert.Null(provider.GetService<VisitorCounter>()); // and keeps no visitor fingerprints
    }

    [Fact]
    [Trait("Requirement", "OPS-04")]
    public void AddAppMetrics_WithAnEndpoint_SetsUpTheExporter()
    {
        var options = new MetricsOptions { Endpoint = "https://otlp.example.test/otlp", InstanceId = "123456", Token = "not-a-real-token" };
        var services = new ServiceCollection().AddLogging().AddAppMetrics(options, new VersionInfo());

        using var provider = services.BuildServiceProvider();
        Assert.NotNull(provider.GetService<MeterProvider>());
        Assert.NotNull(provider.GetService<VisitorCounter>());
    }

    [Theory]
    [Trait("Requirement", "OPS-04")]
    [InlineData(null, "token")]
    [InlineData("123456", null)]
    [InlineData("123456", " ")]
    public void AddAppMetrics_WithAnEndpointButNoCredentials_RefusesToStart(string? instanceId, string? token)
    {
        var options = new MetricsOptions { Endpoint = "https://otlp.example.test/otlp", InstanceId = instanceId, Token = token };

        Assert.Throws<InvalidOperationException>(() => new ServiceCollection().AddAppMetrics(options, new VersionInfo()));
    }

    [Fact]
    [Trait("Requirement", "OPS-04")]
    public void AddAppMetrics_SendingMoreThanEveryTenSeconds_RefusesToStart()
    {
        var options = new MetricsOptions { Endpoint = "https://otlp.example.test/otlp", InstanceId = "1", Token = "t", IntervalSeconds = 5 };

        Assert.Throws<InvalidOperationException>(() => new ServiceCollection().AddAppMetrics(options, new VersionInfo()));
    }
}
