namespace ContractDemo.UnitTests.TestSupport;

/// <summary>Shared fixtures: fixed dates, users, and contracts walked to a given status through real transitions.</summary>
public static class TestData
{
    public static readonly DateOnly Today = new(2026, 6, 15);
    public static readonly DateTimeOffset Now = new(2026, 6, 15, 9, 30, 0, TimeSpan.Zero);
    public static readonly Guid Org = Organization.DefaultId;

    public const string Owner = "user-author";
    public const string Reviewer = "user-reviewer";
    public const string Approver1 = "user-approver-1";
    public const string Approver2 = "user-approver-2";
    public const string Other = "user-other";

    public static CancellationToken Ct => TestContext.Current.CancellationToken;

    public static ContractDetails Details(
        decimal value = 10_000m,
        ContractType type = ContractType.Services,
        DateOnly? start = null,
        DateOnly? end = null,
        RenewalType renewal = RenewalType.None,
        int notice = 30,
        string title = "Cleaning services",
        string counterparty = "Bluefin Logistics",
        string? description = null)
    {
        var s = start ?? Today.AddDays(10);
        return new ContractDetails(title, description, counterparty, type, value, s, end ?? s.AddYears(1), renewal, notice);
    }

    public static Contract Draft(ContractDetails? details = null, string owner = Owner) =>
        Contract.Create(Org, owner, "CTR-2026-0001", details ?? Details(), Now);

    public static Contract InReview(ContractDetails? details = null, string owner = Owner)
    {
        var c = Draft(details, owner);
        c.Submit(owner, Today, Now);
        return c;
    }

    public static Contract PendingApproval(ContractDetails? details = null, string owner = Owner, string reviewer = Reviewer)
    {
        var c = InReview(details, owner);
        c.Forward(reviewer, null, Today, Now);
        return c;
    }

    /// <summary>Fully approved. With a future start date it stays Approved; with start ≤ today it becomes Active.</summary>
    public static Contract Approved(ContractDetails? details = null, string owner = Owner)
    {
        var c = PendingApproval(details, owner);
        foreach (var approver in new[] { Approver1, Approver2 }.Take(c.RequiredApprovals))
        {
            c.Approve(approver, null, Today, Now);
        }

        return c;
    }

    /// <summary>An Active contract that started on <paramref name="start"/>, walked through with "today" = its start date.</summary>
    public static Contract Active(DateOnly start, DateOnly end, RenewalType renewal = RenewalType.None, int notice = 30, decimal value = 10_000m, string owner = Owner)
    {
        var c = Contract.Create(Org, owner, "CTR-2026-0002", Details(value, start: start, end: end, renewal: renewal, notice: notice), Now);
        c.Submit(owner, start, Now);
        c.Forward(Reviewer, null, start, Now);
        foreach (var approver in new[] { Approver1, Approver2 }.Take(c.RequiredApprovals))
        {
            c.Approve(approver, null, start, Now);
        }

        Assert.Equal(ContractStatus.Active, c.Status);
        return c;
    }
}
