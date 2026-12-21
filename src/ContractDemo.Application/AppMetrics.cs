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

    /// <summary>One contract action, named as in the audit trail (<see cref="AuditActions"/>).</summary>
    public static void ContractAction(string action) =>
        ContractActions.Add(1, new KeyValuePair<string, object?>("action", action));

    /// <summary>
    /// One sign-in attempt. <paramref name="account"/> must come from a small fixed set (a seeded
    /// demo account's name, or "other" / "unknown"), never from what was typed.
    /// </summary>
    public static void SignIn(string outcome, string account, string channel) =>
        SignIns.Add(
            1,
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
