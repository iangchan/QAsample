using ContractDemo.Application;
using ContractDemo.Domain;

namespace ContractDemo.Web.Api;

public sealed record TokenRequest(string UserName, string Password);

public sealed record TokenResponse(string AccessToken, string TokenType, DateTimeOffset ExpiresAt);

/// <summary>Create/update body. The Domain layer validates every field and reports all failures together (CT-06).</summary>
public sealed record ContractRequest(
    string? Title,
    string? Description,
    string? CounterpartyName,
    ContractType ContractType,
    decimal Value,
    DateOnly StartDate,
    DateOnly EndDate,
    RenewalType RenewalType,
    int? RenewalNoticeDays)
{
    public ContractDetails ToDetails() => new(
        Title ?? string.Empty, Description, CounterpartyName ?? string.Empty, ContractType, Value,
        StartDate, EndDate, RenewalType, RenewalNoticeDays ?? ContractDetails.DefaultRenewalNoticeDays);
}

public sealed record CommentRequest(string? Comment);

public sealed record TerminateRequest(string? Reason);

public sealed record RenewRequest(DateOnly NewEndDate);

public sealed record PagedResponse<T>(IReadOnlyList<T> Items, int TotalCount, int Page, int PageSize, int TotalPages);

public sealed record ContractListItem(
    Guid Id,
    string ReferenceNumber,
    string Title,
    string CounterpartyName,
    ContractType ContractType,
    decimal Value,
    DateOnly StartDate,
    DateOnly EndDate,
    ContractStatus Status,
    bool ExpiringSoon,
    string OwnerId,
    DateTimeOffset UpdatedAt);

public sealed record ApprovalResponse(string ApproverId, string? ApproverName, int Round, ApprovalDecision Decision, string? Comment, DateTimeOffset DecidedAt);

public sealed record ReviewCommentResponse(string AuthorId, string? AuthorName, ReviewCommentKind Kind, string Text, DateTimeOffset CreatedAt);

public sealed record ContractResponse(
    Guid Id,
    string ReferenceNumber,
    string Title,
    string? Description,
    string CounterpartyName,
    ContractType ContractType,
    decimal Value,
    DateOnly StartDate,
    DateOnly EndDate,
    DateOnly? InitialEndDate,
    RenewalType RenewalType,
    int RenewalNoticeDays,
    ContractStatus Status,
    bool ExpiringSoon,
    int RequiredApprovals,
    int ApprovalRound,
    string OwnerId,
    string? OwnerName,
    string? ReviewerId,
    string? TerminationReason,
    DateTimeOffset? TerminatedAt,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    IReadOnlyList<ApprovalResponse> Approvals,
    IReadOnlyList<ReviewCommentResponse> ReviewComments,
    IReadOnlyList<string> AllowedActions);

public sealed record AuditEntryResponse(
    long Id,
    DateTimeOffset Timestamp,
    string? ActorUserId,
    string ActorDisplayName,
    string Action,
    string? Changes,
    string CorrelationId);

public sealed record NotificationResponse(Guid Id, Guid? ContractId, string Type, string Message, DateTimeOffset CreatedAt, DateTimeOffset? ReadAt);

public static class ApiMapping
{
    /// <summary>API-03: money always has two decimal places in JSON (adding 0.00m sets the scale to 2).</summary>
    public static decimal Money(decimal value) => decimal.Round(value, 2) + 0.00m;

    public static ContractListItem ToListItem(Contract c, DateOnly today) => new(
        c.Id, c.ReferenceNumber, c.Title, c.CounterpartyName, c.ContractType, Money(c.Value), c.StartDate, c.EndDate,
        c.Status, c.IsExpiringSoon(today), c.OwnerId, c.UpdatedAt);

    public static ContractResponse ToResponse(Contract c, ContractPermissions permissions, IReadOnlyDictionary<string, string> names, DateOnly today) => new(
        c.Id, c.ReferenceNumber, c.Title, c.Description, c.CounterpartyName, c.ContractType, Money(c.Value),
        c.StartDate, c.EndDate, c.InitialEndDate, c.RenewalType, c.RenewalNoticeDays, c.Status, c.IsExpiringSoon(today),
        c.RequiredApprovals, c.ApprovalRound, c.OwnerId, names.GetValueOrDefault(c.OwnerId), c.ReviewerId,
        c.TerminationReason, c.TerminatedAt, c.CreatedAt, c.UpdatedAt,
        c.Approvals.OrderBy(a => a.DecidedAt)
            .Select(a => new ApprovalResponse(a.ApproverId, names.GetValueOrDefault(a.ApproverId), a.ApprovalRound, a.Decision, a.Comment, a.DecidedAt))
            .ToList(),
        c.ReviewComments.OrderBy(r => r.CreatedAt)
            .Select(r => new ReviewCommentResponse(r.AuthorId, names.GetValueOrDefault(r.AuthorId), r.Kind, r.Text, r.CreatedAt))
            .ToList(),
        AllowedActions(permissions));

    public static IReadOnlyList<string> AllowedActions(ContractPermissions p)
    {
        var actions = new List<string>();
        if (p.CanEdit) actions.Add("edit");
        if (p.CanDelete) actions.Add("delete");
        if (p.CanSubmit) actions.Add("submit");
        if (p.CanReturn) actions.Add("return");
        if (p.CanForward) actions.Add("forward");
        if (p.CanApprove) actions.Add("approve");
        if (p.CanReject) actions.Add("reject");
        if (p.CanTerminate) actions.Add("terminate");
        if (p.CanRenew) actions.Add("renew");
        return actions;
    }

    public static IEnumerable<string> UserIds(Contract c) =>
        new[] { c.OwnerId, c.ReviewerId }
            .Concat(c.Approvals.Select(a => a.ApproverId))
            .Concat(c.ReviewComments.Select(r => r.AuthorId))
            .Where(id => id is not null)
            .Select(id => id!);

    public static string ETag(byte[] rowVersion) => $"\"{Convert.ToBase64String(rowVersion)}\"";

    /// <summary>Parses an If-Match header; null when absent, empty array when malformed (never matches).</summary>
    public static byte[]? ParseIfMatch(string? header)
    {
        if (string.IsNullOrWhiteSpace(header))
        {
            return null;
        }

        var value = header.Trim();
        if (value.StartsWith("W/", StringComparison.Ordinal))
        {
            value = value[2..];
        }

        value = value.Trim('"');
        try
        {
            return Convert.FromBase64String(value);
        }
        catch (FormatException)
        {
            return [];
        }
    }
}
