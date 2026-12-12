namespace ContractDemo.Domain;

public sealed class Organization
{
    /// <summary>The single organization seeded in the MVP (spec ARCH-03, DB-06).</summary>
    public static readonly Guid DefaultId = new("6f1d1c7e-0c4a-4b8e-9a51-2d7f3c1b9e01");

    public Guid Id { get; set; }

    public string Name { get; set; } = string.Empty;

    public DateTimeOffset CreatedAt { get; set; }
}

public sealed class Approval
{
    public Guid Id { get; init; } = Guid.NewGuid();

    public Guid ContractId { get; init; }

    public int ApprovalRound { get; init; }

    public string ApproverId { get; init; } = string.Empty;

    public ApprovalDecision Decision { get; init; }

    public string? Comment { get; init; }

    public DateTimeOffset DecidedAt { get; init; }
}

public sealed class ReviewComment
{
    public const int TextMax = 2000;

    public Guid Id { get; init; } = Guid.NewGuid();

    public Guid ContractId { get; init; }

    public string AuthorId { get; init; } = string.Empty;

    public ReviewCommentKind Kind { get; init; }

    public string Text { get; init; } = string.Empty;

    public DateTimeOffset CreatedAt { get; init; }
}

public sealed class Notification
{
    public Guid Id { get; init; } = Guid.NewGuid();

    public string UserId { get; init; } = string.Empty;

    public Guid? ContractId { get; init; }

    public string Type { get; init; } = string.Empty;

    public string Message { get; init; } = string.Empty;

    public DateTimeOffset CreatedAt { get; init; }

    public DateTimeOffset? ReadAt { get; private set; }

    public void MarkRead(DateTimeOffset now) => ReadAt ??= now;
}

/// <summary>Append-only audit record (spec §8). Deliberately has no foreign keys.</summary>
public sealed class AuditEntry
{
    public long Id { get; init; }

    public Guid OrganizationId { get; init; }

    public DateTimeOffset Timestamp { get; init; }

    public string? ActorUserId { get; init; }

    public string ActorDisplayName { get; init; } = string.Empty;

    public string Action { get; init; } = string.Empty;

    public string EntityType { get; init; } = string.Empty;

    public string EntityId { get; init; } = string.Empty;

    public string? Changes { get; init; }

    public string CorrelationId { get; init; } = string.Empty;
}

public enum JobRunStatus
{
    Running,
    Succeeded,
    Failed,
}

/// <summary>One execution of a scheduled job (spec JOB-02, JOB-04).</summary>
public sealed class JobRun
{
    public long Id { get; init; }

    public string JobName { get; init; } = string.Empty;

    public DateOnly RunDate { get; init; }

    public DateTimeOffset StartedAt { get; init; }

    public DateTimeOffset? CompletedAt { get; set; }

    public JobRunStatus Status { get; set; }

    public int? ItemsChanged { get; set; }

    public string? Error { get; set; }
}

public static class NotificationTypes
{
    public const string SubmittedForReview = "contract.submitted";
    public const string ReturnedForChanges = "contract.returned";
    public const string AwaitingApproval = "contract.awaiting_approval";
    public const string Approved = "contract.approved";
    public const string Rejected = "contract.rejected";
    public const string Terminated = "contract.terminated";
    public const string Expired = "contract.expired";
    public const string ExpiringSoon = "contract.expiring_soon";
}
