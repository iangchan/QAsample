using System.Diagnostics.Metrics;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using ContractDemo.Application;

namespace ContractDemo.Web.Infrastructure;

/// <summary>
/// Unique visitors per UTC day (OPS-04, ADR 0023), counted without keeping IP addresses.
///
/// Each visitor's address is turned into a fingerprint with a keyed hash (HMAC-SHA256). The key
/// is random, made in memory and replaced at midnight UTC, and the fingerprints are thrown away
/// with it, so nothing can be turned back into an address, matched across days or read from
/// anywhere else: only the two daily counts leave the app, as metrics.
///
/// The counts are approximate: several people can share an address (a home, an office) and one
/// person's address can change (a phone). They restart when the app does, and assume one copy of
/// the app is running, as in prod.
/// </summary>
public sealed class VisitorCounter
{
    /// <summary>
    /// The most fingerprints kept per day, so a flood of made-up addresses can't use up memory.
    /// Past it, the counts stop growing; a real day is far below it.
    /// </summary>
    public const int MaxPerDay = 100_000;

    private readonly TimeProvider _time;
    private readonly Lock _lock = new();
    private readonly HashSet<UInt128> _visitors = [];
    private readonly HashSet<UInt128> _signedIn = [];
    private byte[] _key = [];
    private DateOnly _day;

    public VisitorCounter(TimeProvider time, IMeterFactory meters)
    {
        _time = time;
        var meter = meters.Create(AppMetrics.MeterName);
        meter.CreateObservableGauge(
            "contractdemo.visitors.today",
            () => Today(),
            unit: "{visitor}",
            description: "Unique visitors so far today (UTC), by whether they were signed in. Approximate: one per IP address.");
    }

    /// <summary>Counts a page view by this address; <paramref name="signedIn"/> if the viewer was signed in.</summary>
    public void Visit(IPAddress? address, bool signedIn)
    {
        if (address is null)
        {
            return;
        }

        lock (_lock)
        {
            StartTheDay();
            var fingerprint = Fingerprint(address);
            if (_visitors.Count < MaxPerDay)
            {
                _visitors.Add(fingerprint);
            }

            if (signedIn && _signedIn.Count < MaxPerDay)
            {
                _signedIn.Add(fingerprint);
            }
        }
    }

    /// <summary>Today's counts: all visitors, and those who were signed in.</summary>
    public Measurement<int>[] Today()
    {
        lock (_lock)
        {
            StartTheDay();
            return
            [
                new(_visitors.Count, new KeyValuePair<string, object?>("signed_in", "any")),
                new(_signedIn.Count, new KeyValuePair<string, object?>("signed_in", "yes")),
            ];
        }
    }

    /// <summary>At the first use each UTC day: a new key, and yesterday's fingerprints forgotten.</summary>
    private void StartTheDay()
    {
        var today = DateOnly.FromDateTime(_time.GetUtcNow().UtcDateTime);
        if (today == _day && _key.Length > 0)
        {
            return;
        }

        CryptographicOperations.ZeroMemory(_key);
        _key = RandomNumberGenerator.GetBytes(32);
        _visitors.Clear();
        _signedIn.Clear();
        _day = today;
    }

    private UInt128 Fingerprint(IPAddress address)
    {
        var hash = HMACSHA256.HashData(_key, Normalize(address));
        return BitConverter.ToUInt128(hash, 0);
    }

    /// <summary>
    /// The part of the address that identifies a visitor. An IPv6 device changes the last 64 bits
    /// often (privacy addresses), so only the first 64, its network, are used. IPv4 addresses
    /// written as IPv6 count as the IPv4 address.
    /// </summary>
    internal static byte[] Normalize(IPAddress address)
    {
        if (address.IsIPv4MappedToIPv6)
        {
            address = address.MapToIPv4();
        }

        var bytes = address.GetAddressBytes();
        return address.AddressFamily == AddressFamily.InterNetworkV6 ? bytes[..8] : bytes;
    }
}

/// <summary>
/// Counts page views for <see cref="VisitorCounter"/>: a successful web page (HTML) fetched by
/// what looks like a person's browser. Health checks, scripts, images, the API, error pages,
/// search engine crawlers and the test suites' browsers don't count.
/// </summary>
public sealed class VisitorCountingMiddleware(RequestDelegate next, VisitorCounter visitors)
{
    private static readonly string[] NotAPerson = ["bot", "crawl", "spider", "slurp", "headless", "preview", "monitor"];

    public async Task InvokeAsync(HttpContext context)
    {
        await next(context);

        if (IsPageView(context))
        {
            visitors.Visit(context.Connection.RemoteIpAddress, context.User.Identity?.IsAuthenticated == true);
        }
    }

    internal static bool IsPageView(HttpContext context)
    {
        if (!HttpMethods.IsGet(context.Request.Method) || context.Response.StatusCode != StatusCodes.Status200OK)
        {
            return false;
        }

        if (context.Response.ContentType?.StartsWith("text/html", StringComparison.OrdinalIgnoreCase) != true)
        {
            return false;
        }

        // Every desktop and phone browser's user agent starts with "Mozilla/"; scripts and tools don't.
        var userAgent = context.Request.Headers.UserAgent.ToString();
        return userAgent.StartsWith("Mozilla/", StringComparison.Ordinal)
            && !NotAPerson.Any(word => userAgent.Contains(word, StringComparison.OrdinalIgnoreCase));
    }
}
