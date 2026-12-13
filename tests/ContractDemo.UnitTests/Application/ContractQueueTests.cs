using ContractDemo.Application;
using ContractDemo.UnitTests.TestSupport;
using static ContractDemo.UnitTests.TestSupport.TestData;

namespace ContractDemo.UnitTests.Application;

/// <summary>UI-05: which contracts wait on a user's action (dashboard lists and counter, "Needs my action" filter).</summary>
public sealed class ContractQueueTests
{
    private readonly InMemoryContractRepository _contracts = new();
    private readonly ContractService _service;

    public ContractQueueTests()
    {
        var clock = new FakeClock(Now);
        var auditRepository = new FakeAuditRepository();
        var notifications = new NotificationWriter(new FakeNotificationRepository(), new FakeUserDirectory(), clock);
        _service = new ContractService(_contracts, auditRepository, new FakeUnitOfWork(), new AuditWriter(auditRepository, clock), notifications, clock);
    }

    private Contract Seed(Contract contract)
    {
        _contracts.Add(contract);
        return contract;
    }

    private async Task<IReadOnlyList<Contract>> QueueAsync(Actor actor, ContractQueue queue) =>
        (await _service.SearchAsync(actor, new ContractQuery { Queue = queue }, Ct)).Items;

    [Fact]
    [Trait("Requirement", "UI-05")]
    public async Task MyDrafts_HoldsOnlyMyOwnDrafts()
    {
        var mine = Seed(Draft());
        Seed(Draft(owner: Other));
        Seed(InReview());

        Assert.Equal([mine], await QueueAsync(Actors.Author(), ContractQueue.MyDrafts));
    }

    [Fact]
    [Trait("Requirement", "UI-05")]
    [Trait("Requirement", "BR-01")]
    public async Task Review_HoldsContractsInReview_ExceptMyOwn()
    {
        var theirs = Seed(InReview(owner: Other));
        Seed(InReview(owner: "user-dual"));
        Seed(PendingApproval(owner: Other));

        var dual = Actors.User("user-dual", Roles.Author, Roles.Reviewer);
        Assert.Equal([theirs], await QueueAsync(dual, ContractQueue.Review));
    }

    [Fact]
    [Trait("Requirement", "UI-05")]
    [Trait("Requirement", "BR-01")]
    [Trait("Requirement", "BR-02")]
    [Trait("Requirement", "BR-04")]
    public async Task Approval_LeavesOutContracts_TheApproverCantDecide()
    {
        var waiting = Seed(PendingApproval(owner: Other));
        Seed(PendingApproval(owner: Approver1)); // BR-01: I own it
        Seed(PendingApproval(owner: Other, reviewer: Approver1)); // BR-02: I forwarded it
        var decided = Seed(PendingApproval(Details(value: 60_000m), owner: Other)); // needs 2 approvals
        decided.Approve(Approver1, null, Today, Now); // BR-04: I've already approved it this round

        var approver = Actors.User(Approver1, Roles.Approver, Roles.Author, Roles.Reviewer);
        Assert.Equal([waiting], await QueueAsync(approver, ContractQueue.Approval));
        Assert.Single(await QueueAsync(Actors.Approver(Approver2), ContractQueue.Approval), c => c == decided);
    }

    [Theory]
    [Trait("Requirement", "UI-05")]
    [InlineData(ContractQueue.MyDrafts)]
    [InlineData(ContractQueue.Review)]
    [InlineData(ContractQueue.Approval)]
    public async Task Queue_IsEmpty_WithoutTheRoleForIt(ContractQueue queue)
    {
        Seed(Draft());
        Seed(InReview(owner: Other));
        Seed(PendingApproval(owner: Other));

        var result = await _service.SearchAsync(Actors.Viewer(), new ContractQuery { Queue = queue }, Ct);
        Assert.Empty(result.Items);
        Assert.Equal(0, result.TotalCount);
    }

    [Fact]
    [Trait("Requirement", "SR-01")]
    public async Task DateRange_ThatEndsBeforeItBegins_IsRejected()
    {
        var ex = await Assert.ThrowsAsync<ValidationException>(() =>
            _service.SearchAsync(Actors.Viewer(), new ContractQuery { EndFrom = Today, EndTo = Today.AddDays(-1) }, Ct));
        Assert.Contains("EndFrom", ex.Errors.Keys);
    }
}
