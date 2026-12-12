using ContractDemo.Domain;
using Microsoft.Extensions.Logging;

namespace ContractDemo.Application;

public sealed record DailyJobResult(DateOnly RunDate, bool AlreadyRan, int Activated, int Renewed, int Expired, int ExpiringNotified)
{
    public int ItemsChanged => Activated + Renewed + Expired + ExpiringNotified;
}

/// <summary>
/// The daily job (spec §6.3): activate → auto-renew/expire → expiring-soon notifications.
/// Idempotent per business date (JOB-02). Invoked by a scheduled Container Apps Job, or the test hook.
/// </summary>
public sealed class DailyJobService(
    IContractRepository contracts,
    IJobRunRepository jobRuns,
    IUnitOfWork unitOfWork,
    AuditWriter audit,
    NotificationWriter notifications,
    IClock clock,
    ILogger<DailyJobService> logger)
{
    public const string JobName = "daily";

    public async Task<DailyJobResult> RunAsync(CancellationToken ct)
    {
        var today = clock.Today();
        if (await jobRuns.HasSucceededAsync(JobName, today, ct))
        {
            logger.LogInformation("Daily job already succeeded for {RunDate}; nothing to do", today);
            return new DailyJobResult(today, true, 0, 0, 0, 0);
        }

        var run = new JobRun { JobName = JobName, RunDate = today, StartedAt = clock.UtcNow, Status = JobRunStatus.Running };
        jobRuns.Add(run);

        int activated = 0, renewed = 0, expired = 0, notified = 0;
        var now = clock.UtcNow;
        var correlationId = $"job-{JobName}-{today:yyyyMMdd}";

        foreach (var contract in await contracts.GetForDailyJobAsync(ct))
        {
            var system = Actor.System(contract.OrganizationId, correlationId);

            if (contract.TryActivate(today, now))
            {
                activated++;
                audit.RecordContract(system, AuditActions.ContractActivated, contract, new { from = ContractStatus.Approved, to = ContractStatus.Active });
            }

            var oldEnd = contract.EndDate;
            switch (contract.ProcessEndOfTerm(today, now))
            {
                case EndOfTermOutcome.Renewed:
                    renewed++;
                    audit.RecordContract(system, AuditActions.ContractAutoRenewed, contract,
                        new Dictionary<string, FieldChange> { ["EndDate"] = new(oldEnd.ToString("yyyy-MM-dd"), contract.EndDate.ToString("yyyy-MM-dd")) });
                    break;
                case EndOfTermOutcome.Expired:
                    expired++;
                    audit.RecordContract(system, AuditActions.ContractExpired, contract, new { from = ContractStatus.Active, to = ContractStatus.Expired });
                    notifications.NotifyUser(contract.OwnerId, contract, NotificationTypes.Expired, $"{contract.ReferenceNumber} has expired.");
                    break;
            }

            if (contract.TryMarkExpiringNotified(today, now))
            {
                notified++;
                var message = $"{contract.ReferenceNumber} ends on {contract.EndDate:yyyy-MM-dd}.";
                notifications.NotifyUser(contract.OwnerId, contract, NotificationTypes.ExpiringSoon, message);
                await notifications.NotifyRoleAsync(contract, Roles.Approver, NotificationTypes.ExpiringSoon, message, [contract.OwnerId], ct);
            }
        }

        var result = new DailyJobResult(today, false, activated, renewed, expired, notified);
        run.Status = JobRunStatus.Succeeded;
        run.CompletedAt = clock.UtcNow;
        run.ItemsChanged = result.ItemsChanged;
        await unitOfWork.SaveChangesAsync(ct);

        logger.LogInformation(
            "Daily job for {RunDate}: {Activated} activated, {Renewed} renewed, {Expired} expired, {Notified} expiring-soon notices",
            today, activated, renewed, expired, notified);
        return result;
    }
}
