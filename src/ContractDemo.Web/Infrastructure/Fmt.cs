using System.Globalization;
using System.Text.RegularExpressions;
using ContractDemo.Application;
using ContractDemo.Domain;

namespace ContractDemo.Web.Infrastructure;

/// <summary>Display formatting for views.</summary>
public static partial class Fmt
{
    private static readonly CultureInfo Usd = CultureInfo.GetCultureInfo("en-US");

    public static string Money(decimal value) => value.ToString("C2", Usd);

    public static string Date(DateOnly date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    public static string Date(DateOnly? date) => date is { } d ? Date(d) : "—";

    /// <summary>The value for an &lt;input type="date"&gt;: yyyy-MM-dd, or empty.</summary>
    public static string Iso(DateOnly? date) => date is { } d ? Date(d) : string.Empty;

    public static string Time(DateTimeOffset time) => time.UtcDateTime.ToString("yyyy-MM-dd HH:mm 'UTC'", CultureInfo.InvariantCulture);

    public static string Time(DateTimeOffset? time) => time is { } t ? Time(t) : "—";

    /// <summary>"PendingApproval" → "Pending approval".</summary>
    public static string Words(Enum value)
    {
        var text = value.ToString();
        if (text == nameof(ContractType.NDA))
        {
            return text;
        }

        var spaced = WordBoundary().Replace(text, " $1").ToLowerInvariant();
        return char.ToUpperInvariant(spaced[0]) + spaced[1..];
    }

    /// <summary>What a queue holds, as the dashboard and the contract list's filter name it.</summary>
    public static string Queue(ContractQueue queue) => queue switch
    {
        ContractQueue.MyDrafts => "My drafts",
        ContractQueue.Review => "Awaiting my review",
        _ => "Awaiting my approval",
    };

    public static string StatusBadge(ContractStatus status) => status switch
    {
        ContractStatus.Draft => "text-bg-secondary",
        ContractStatus.InReview => "text-bg-info",
        ContractStatus.PendingApproval => "text-bg-warning",
        ContractStatus.Approved => "text-bg-primary",
        ContractStatus.Active => "text-bg-success",
        ContractStatus.Expired => "text-bg-dark",
        ContractStatus.Terminated => "text-bg-danger",
        _ => "text-bg-light",
    };

    [GeneratedRegex("(?<!^)([A-Z])")]
    private static partial Regex WordBoundary();
}
