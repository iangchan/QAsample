using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using ContractDemo.Domain;

namespace ContractDemo.Application;

/// <summary>Builds audit entries (spec §8). Entries are saved in the same unit of work as the change they describe.</summary>
public sealed class AuditWriter(IAuditRepository audit, IClock clock)
{
    /// <summary>
    /// Statuses, contract types and other enums are written by name (AU-02): readable to an
    /// Admin, and still right if the enum is ever reordered, which numbers wouldn't be.
    /// </summary>
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = false, Converters = { new JsonStringEnumConverter() } };

    public void Record(Actor actor, string action, string entityType, string entityId, object? changes = null)
    {
        audit.Add(new AuditEntry
        {
            OrganizationId = actor.OrganizationId,
            Timestamp = clock.UtcNow,
            ActorUserId = actor.UserId,
            ActorDisplayName = actor.DisplayName,
            Action = action,
            EntityType = entityType,
            EntityId = entityId,
            Changes = changes is null ? null : JsonSerializer.Serialize(changes, Json),
            CorrelationId = actor.CorrelationId,
        });
    }

    public void RecordContract(Actor actor, string action, Contract contract, object? changes = null)
    {
        Record(actor, action, AuditEntityTypes.Contract, contract.Id.ToString(), changes);
        AppMetrics.ContractAction(action); // OPS-04
    }

    /// <summary>Field-level before/after values for the fields that changed (AU-01).</summary>
    public static Dictionary<string, FieldChange> Diff(ContractSnapshot before, ContractSnapshot after)
    {
        var changes = new Dictionary<string, FieldChange>(StringComparer.Ordinal);
        foreach (var property in typeof(ContractSnapshot).GetProperties())
        {
            var from = property.GetValue(before);
            var to = property.GetValue(after);
            if (!Equals(from, to))
            {
                changes[property.Name] = new FieldChange(Format(from), Format(to));
            }
        }

        return changes;
    }

    private static string? Format(object? value) => value switch
    {
        null => null,
        DateOnly d => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        decimal m => m.ToString("0.00", CultureInfo.InvariantCulture),
        _ => Convert.ToString(value, CultureInfo.InvariantCulture),
    };
}

public sealed record FieldChange(string? From, string? To);

/// <summary>The audited view of a contract's state. Never includes secrets (AU-04).</summary>
public sealed record ContractSnapshot(
    string ReferenceNumber,
    string Title,
    string? Description,
    string CounterpartyName,
    ContractType ContractType,
    decimal Value,
    DateOnly StartDate,
    DateOnly EndDate,
    RenewalType RenewalType,
    int RenewalNoticeDays,
    ContractStatus Status,
    string? ReviewerId)
{
    public static ContractSnapshot Of(Contract c) => new(
        c.ReferenceNumber, c.Title, c.Description, c.CounterpartyName, c.ContractType, c.Value,
        c.StartDate, c.EndDate, c.RenewalType, c.RenewalNoticeDays, c.Status, c.ReviewerId);
}

public static class AuditEntityTypes
{
    public const string Contract = "Contract";
    public const string User = "User";
}

public static class AuditActions
{
    public const string ContractCreated = "contract.created";
    public const string ContractUpdated = "contract.updated";
    public const string ContractDeleted = "contract.deleted";
    public const string ContractSubmitted = "contract.submitted";
    public const string ContractReturned = "contract.returned";
    public const string ContractForwarded = "contract.forwarded";
    public const string ContractApproved = "contract.approved";
    public const string ContractApprovalRecorded = "contract.approval_recorded";
    public const string ContractRejected = "contract.rejected";
    public const string ContractActivated = "contract.activated";
    public const string ContractTerminated = "contract.terminated";
    public const string ContractRenewed = "contract.renewed";
    public const string ContractAutoRenewed = "contract.auto_renewed";
    public const string ContractExpired = "contract.expired";
    public const string UserCreated = "user.created";
    public const string UserRolesChanged = "user.roles_changed";
    public const string UserDeactivated = "user.deactivated";
    public const string UserReactivated = "user.reactivated";
    public const string SignInSucceeded = "auth.sign_in_succeeded";
    public const string SignInFailed = "auth.sign_in_failed";
    public const string AccountLockedOut = "auth.locked_out";
}
