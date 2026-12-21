using System.Diagnostics.Metrics;
using System.Net;
using ContractDemo.Web.Infrastructure;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace ContractDemo.UnitTests.Web;

/// <summary>Unique visitors per day (OPS-04, ADR 0023): who counts, and that each day starts afresh.</summary>
public sealed class VisitorCounterTests : IDisposable
{
    private readonly ServiceProvider _services = new ServiceCollection().AddMetrics().BuildServiceProvider();
    private readonly SettableTime _time = new(new DateTimeOffset(2026, 12, 21, 9, 0, 0, TimeSpan.Zero));
    private readonly VisitorCounter _counter;

    public VisitorCounterTests() => _counter = new VisitorCounter(_time, _services.GetRequiredService<IMeterFactory>());

    public void Dispose() => _services.Dispose();

    private (int Visitors, int SignedIn) Counts()
    {
        var today = _counter.Today();
        return (Value("any"), Value("yes"));

        int Value(string signedIn) => today.Single(m => (string?)m.Tags[0].Value == signedIn).Value;
    }

    private void Visit(string address, bool signedIn = false) => _counter.Visit(IPAddress.Parse(address), signedIn);

    [Fact]
    [Trait("Requirement", "OPS-04")]
    public void TheSameAddress_CountsOnce()
    {
        Visit("203.0.113.7");
        Visit("203.0.113.7");
        Visit("198.51.100.20");

        Assert.Equal((2, 0), Counts());
    }

    [Fact]
    [Trait("Requirement", "OPS-04")]
    public void SignedIn_CountsOnlyVisitorsWhoWereSignedIn()
    {
        Visit("203.0.113.7");
        Visit("203.0.113.7", signedIn: true);
        Visit("198.51.100.20");

        Assert.Equal((2, 1), Counts());
    }

    [Fact]
    [Trait("Requirement", "OPS-04")]
    public void ANewUtcDay_StartsFromZero()
    {
        Visit("203.0.113.7", signedIn: true);
        _time.Now = _time.Now.AddDays(1);

        Assert.Equal((0, 0), Counts());

        Visit("203.0.113.7");
        Assert.Equal((1, 0), Counts());
    }

    [Fact]
    [Trait("Requirement", "OPS-04")]
    public void AnIPv6Device_ChangingItsPrivacyAddress_CountsOnce()
    {
        Visit("2001:db8:1:2::1");
        Visit("2001:db8:1:2:abcd:1234:5678:9abc");
        Visit("2001:db8:1:3::1"); // another network

        Assert.Equal((2, 0), Counts());
    }

    [Fact]
    [Trait("Requirement", "OPS-04")]
    public void AnIPv4AddressWrittenAsIPv6_CountsAsTheSameVisitor()
    {
        Visit("203.0.113.7");
        Visit("::ffff:203.0.113.7");

        Assert.Equal((1, 0), Counts());
    }

    [Fact]
    [Trait("Requirement", "OPS-04")]
    public void NoAddress_IsNotCounted()
    {
        _counter.Visit(null, signedIn: true);

        Assert.Equal((0, 0), Counts());
    }

    private static DefaultHttpContext Response(
        string method = "GET",
        int status = 200,
        string? contentType = "text/html; charset=utf-8",
        string userAgent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36")
    {
        var context = new DefaultHttpContext();
        context.Request.Method = method;
        context.Request.Headers.UserAgent = userAgent;
        context.Response.StatusCode = status;
        context.Response.ContentType = contentType;
        return context;
    }

    [Fact]
    [Trait("Requirement", "OPS-04")]
    public void APageFetchedByABrowser_IsAPageView() =>
        Assert.True(VisitorCountingMiddleware.IsPageView(Response()));

    [Theory]
    [Trait("Requirement", "OPS-04")]
    [InlineData("POST", 200, "text/html")] // a form being sent, not a page being looked at
    [InlineData("GET", 302, null)] // a redirect: the page it leads to counts
    [InlineData("GET", 404, "text/html")] // an error page
    [InlineData("GET", 200, "application/json")] // the API, /version, health checks
    [InlineData("GET", 200, "text/css")] // a style sheet, a script, an image
    public void OtherResponses_AreNotPageViews(string method, int status, string? contentType) =>
        Assert.False(VisitorCountingMiddleware.IsPageView(Response(method, status, contentType)));

    [Theory]
    [Trait("Requirement", "OPS-04")]
    [InlineData("Mozilla/5.0 (compatible; Googlebot/2.1; +http://www.google.com/bot.html)")]
    [InlineData("Mozilla/5.0 (X11; Linux x86_64) AppleWebKit/537.36 (KHTML, like Gecko) HeadlessChrome/131.0.0.0 Safari/537.36")]
    [InlineData("curl/8.11.1")]
    [InlineData("python-requests/2.32.3")]
    [InlineData("")]
    public void RobotsAndScripts_AreNotPageViews(string userAgent) =>
        Assert.False(VisitorCountingMiddleware.IsPageView(Response(userAgent: userAgent)));

    private sealed class SettableTime(DateTimeOffset now) : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = now;

        public override DateTimeOffset GetUtcNow() => Now;
    }
}
