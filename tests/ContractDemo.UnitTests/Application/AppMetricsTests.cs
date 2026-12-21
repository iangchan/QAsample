using ContractDemo.Application;
using ContractDemo.UnitTests.TestSupport;

namespace ContractDemo.UnitTests.Application;

/// <summary>Metrics (OPS-04): the zeros reported at startup, so Grafana sees each count's first rise.</summary>
public sealed class AppMetricsTests
{
    [Fact]
    [Trait("Requirement", "OPS-04")]
    public void ReportZeros_ReportsEveryContractActionAtZero()
    {
        using var metrics = new MetricRecorder();

        AppMetrics.ReportZeros([]);

        var actions = metrics.For("contractdemo.contract.actions");
        Assert.All(actions, m => Assert.Equal(0, m.Value));
        Assert.Equal(
            [AuditActions.ContractActivated, AuditActions.ContractApprovalRecorded, AuditActions.ContractApproved, AuditActions.ContractAutoRenewed,
             AuditActions.ContractCreated, AuditActions.ContractDeleted, AuditActions.ContractExpired, AuditActions.ContractForwarded,
             AuditActions.ContractRejected, AuditActions.ContractRenewed, AuditActions.ContractReturned, AuditActions.ContractSubmitted,
             AuditActions.ContractTerminated, AuditActions.ContractUpdated],
            actions.Select(m => m.Tags["action"]).Order(StringComparer.Ordinal));
    }

    [Fact]
    [Trait("Requirement", "OPS-04")]
    public void ReportZeros_ReportsEachSignInOutcomeForUnknownAndOtherAccountsAtZero()
    {
        using var metrics = new MetricRecorder();

        AppMetrics.ReportZeros([]);

        var signIns = metrics.For("contractdemo.sign_ins");
        Assert.All(signIns, m => Assert.Equal(0, m.Value));
        Assert.Equal(12, signIns.Select(m => (m.Tags["outcome"], m.Tags["account"], m.Tags["channel"])).Distinct().Count());
        Assert.Equal(["other", "unknown"], signIns.Select(m => m.Tags["account"]).Distinct().Order(StringComparer.Ordinal));
    }

    [Fact]
    [Trait("Requirement", "OPS-04")]
    public void ReportZeros_ReportsEachDemoAccountsSuccessesAndFailuresAtZero()
    {
        using var metrics = new MetricRecorder();

        AppMetrics.ReportZeros(["author1", "viewer1"]);

        var author1 = metrics.For("contractdemo.sign_ins").Where(m => m.Tags["account"] == "author1").ToList();
        Assert.All(author1, m => Assert.Equal(0, m.Value));
        Assert.Equal(
            ["failed api", "failed web", "succeeded api", "succeeded web"],
            author1.Select(m => $"{m.Tags["outcome"]} {m.Tags["channel"]}").Order(StringComparer.Ordinal));
        Assert.Equal(4, metrics.For("contractdemo.sign_ins").Count(m => m.Tags["account"] == "viewer1"));
    }
}
