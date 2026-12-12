namespace ContractDemo.Domain;

/// <summary>Contract lifecycle states (spec §6).</summary>
public enum ContractStatus
{
    Draft,
    InReview,
    PendingApproval,
    Approved,
    Active,
    Expired,
    Terminated,
}

public enum ContractType
{
    Services,
    Supply,
    NDA,
    License,
    Lease,
}

public enum RenewalType
{
    None,
    Manual,
    Auto,
}

public enum ApprovalDecision
{
    Approved,
    Rejected,
}

public enum ReviewCommentKind
{
    Return,
    Forward,
}

/// <summary>Role names (spec §3.1).</summary>
public static class Roles
{
    public const string Viewer = "Viewer";
    public const string Author = "Author";
    public const string Reviewer = "Reviewer";
    public const string Approver = "Approver";
    public const string Admin = "Admin";

    public static readonly IReadOnlyList<string> All = [Viewer, Author, Reviewer, Approver, Admin];
}
