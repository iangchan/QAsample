using System.Diagnostics.Metrics;

namespace ContractDemo.Application;

/// <summary>
/// The app's own metrics (OPS-04). Counting is in memory and touches nothing else: the numbers
/// are sent to Grafana Cloud by the web host's exporter, once a minute, only where it's set up.
/// Every tag has a small, fixed set of values, so each metric stays a handful of series.
/// </summary>
public static class AppMetrics
{
    public const string MeterName = "ContractDemo";

    private static readonly Meter Meter = new(MeterName);

    private static readonly Counter<long> ContractActions = Meter.CreateCounter<long>(
        "contractdemo.contract.actions",
        unit: "{action}",
        description: "Contract actions, by action: created, submitted, approved, rejected, expired and so on.");

    private static readonly Counter<long> SignIns = Meter.CreateCounter<long>(
        "contractdemo.sign_ins",
        unit: "{attempt}",
        description: "Sign-in attempts, by outcome, account and channel (web page or API token).");

    /// <summary>
    /// Reports every contract action and the common sign-in results at 0. Grafana works out "how
    /// many in this period" from how much a count rose, so the first value it sees of a new series
    /// is lost: an app that starts and then signs someone in reports "1" with no earlier "0" to
    /// rise from. Reporting 0 at startup gives it that starting point. Call it once metrics are
    /// being collected (after the host starts), with the seeded demo accounts' names. Demo
    /// accounts can't be locked out (AUTH-05), so only their successes and failures are reported.
    /// </summary>
    public static void ReportZeros(IEnumerable<string> demoAccounts)
    {
        ArgumentNullException.ThrowIfNull(demoAccounts);
        foreach (var account in demoAccounts)
        {
            foreach (var outcome in new[] { SignInOutcomes.Succeeded, SignInOutcomes.Failed })
            {
                foreach (var channel in new[] { "web", "api" })
                {
                    SignIn(outcome, account, channel, count: 0);
                }
            }
        }

        foreach (var action in ContractActionNames)
        {
            ContractActions.Add(0, new KeyValuePair<string, object?>("action", action));
        }

        foreach (var outcome in new[] { SignInOutcomes.Succeeded, SignInOutcomes.Failed, SignInOutcomes.LockedOut })
        {
            foreach (var account in new[] { "unknown", "other" })
            {
                foreach (var channel in new[] { "web", "api" })
                {
                    SignIn(outcome, account, channel, count: 0);
                }
            }
        }
    }

    /// <summary>The contract actions in <see cref="AuditActions"/>.</summary>
    internal static IReadOnlyList<string> ContractActionNames { get; } = typeof(AuditActions)
        .GetFields()
        .Where(f => f.IsLiteral && f.GetRawConstantValue() is string s && s.StartsWith("contract.", StringComparison.Ordinal))
        .Select(f => (string)f.GetRawConstantValue()!)
        .ToList();

    /// <summary>One contract action, named as in the audit trail (<see cref="AuditActions"/>).</summary>
    public static void ContractAction(string action) =>
        ContractActions.Add(1, new KeyValuePair<string, object?>("action", action));

    /// <summary>
    /// One sign-in attempt. <paramref name="account"/> must come from a small fixed set (a seeded
    /// demo account's name, or "other" / "unknown"), never from what was typed.
    /// </summary>
    public static void SignIn(string outcome, string account, string channel) => SignIn(outcome, account, channel, count: 1);

    private static void SignIn(string outcome, string account, string channel, long count) =>
        SignIns.Add(
            count,
            new KeyValuePair<string, object?>("outcome", outcome),
            new KeyValuePair<string, object?>("account", account),
            new KeyValuePair<string, object?>("channel", channel));
}

public static class SignInOutcomes
{
    public const string Succeeded = "succeeded";
    public const string Failed = "failed";
    public const string LockedOut = "locked_out";
}
