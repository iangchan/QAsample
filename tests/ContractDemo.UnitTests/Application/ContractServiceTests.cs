using ContractDemo.Application;
using ContractDemo.UnitTests.TestSupport;
using static ContractDemo.UnitTests.TestSupport.TestData;

namespace ContractDemo.UnitTests.Application;

/// <summary>Use-case rules: visibility, roles, audit, notifications and concurrency (spec §3, §8, CT-05).</summary>
public sealed class ContractServiceTests
{
    private readonly InMemoryContractRepository _contracts = new();
    private readonly FakeAuditRepository _audit = new();
    private readonly FakeNotificationRepository _notifications = new();
    private readonly FakeUnitOfWork _unitOfWork = new();
    private readonly FakeClock _clock = new(Now);
    private readonly ContractService _service;

    public ContractServiceTests()
    {
        var audit = new AuditWriter(_audit, _clock);
        var notifications = new NotificationWriter(_notifications, new FakeUserDirectory(), _clock);
        _service = new ContractService(_contracts, _audit, _unitOfWork, audit, notifications, _clock);
    }

    private Contract Seed(Contract contract)
    {
        _contracts.Add(contract);
        return contract;
    }

    [Fact]
    [Trait("Requirement", "CT-01")]
    public async Task Create_AssignsSequentialReferenceNumbers_InTheCurrentYear()
    {
        var first = await _service.CreateAsync(Actors.Author(), Details(), Ct);
        var second = await _service.CreateAsync(Actors.Author(), Details(), Ct);

        Assert.Equal("CTR-2026-0001", first.ReferenceNumber);
        Assert.Equal("CTR-2026-0002", second.ReferenceNumber);
        Assert.Equal(2, _unitOfWork.Transactions);
    }

    [Fact]
    [Trait("Requirement", "CT-01")]
    public async Task Create_WithInvalidFields_DoesNotConsumeAReferenceNumber()
    {
        await Assert.ThrowsAsync<ValidationException>(() => _service.CreateAsync(Actors.Author(), Details(title: "x"), Ct));
        Assert.Equal(0, _contracts.ReferenceNumbersIssued);
    }

    [Fact]
    [Trait("Requirement", "OPS-04")]
    public async Task ContractActions_AreCounted_ByTheirAuditAction()
    {
        using var metrics = new MetricRecorder();

        var contract = await _service.CreateAsync(Actors.Author(), Details(), Ct);
        await _service.SubmitAsync(Actors.Author(), contract.Id, null, Ct);

        var actions = metrics.For("contractdemo.contract.actions");
        Assert.Equal([AuditActions.ContractCreated, AuditActions.ContractSubmitted], actions.Select(m => m.Tags["action"]));
        Assert.All(actions, m => Assert.Equal(1, m.Value));
    }

    [Theory]
    [Trait("Requirement", "RB-02")]
    [InlineData(Roles.Viewer)]
    [InlineData(Roles.Reviewer)]
    [InlineData(Roles.Approver)]
    [InlineData(Roles.Admin)]
    public async Task Create_WithoutAuthorRole_IsForbidden(string role) =>
        await Assert.ThrowsAsync<ForbiddenException>(() => _service.CreateAsync(Actors.User("someone", role), Details(), Ct));

    [Fact]
    [Trait("Requirement", "AU-01")]
    public async Task Create_RecordsAnAuditEntry_WithActorAndCorrelationId()
    {
        var contract = await _service.CreateAsync(Actors.Author(), Details(), Ct);

        var entry = Assert.Single(_audit.Entries);
        Assert.Equal(AuditActions.ContractCreated, entry.Action);
        Assert.Equal(contract.Id.ToString(), entry.EntityId);
        Assert.Equal(Owner, entry.ActorUserId);
        Assert.Equal("test-correlation", entry.CorrelationId);
        Assert.Equal(Now, entry.Timestamp);
    }

    [Fact]
    [Trait("Requirement", "AU-02")]
    public async Task AuditEntries_NameStatusesAndTypes_RatherThanNumberThem()
    {
        var contract = await _service.CreateAsync(Actors.Author(), Details(), Ct);
        await _service.SubmitAsync(Actors.Author(), contract.Id, null, Ct);

        Assert.Contains("\"Status\":\"Draft\"", _audit.Entries[0].Changes, StringComparison.Ordinal);
        Assert.Contains("\"ContractType\":\"Services\"", _audit.Entries[0].Changes, StringComparison.Ordinal);
        Assert.Equal("{\"from\":\"Draft\",\"to\":\"InReview\"}", _audit.Entries[1].Changes);
    }

    [Fact]
    [Trait("Requirement", "AU-01")]
    public async Task Update_AuditsOnlyTheFieldsThatChanged()
    {
        var c = Seed(Draft());
        await _service.UpdateAsync(Actors.Author(), c.Id, Details(title: "New title"), null, Ct);

        var entry = Assert.Single(_audit.Entries);
        Assert.Equal(AuditActions.ContractUpdated, entry.Action);
        Assert.Contains("\"Title\"", entry.Changes, StringComparison.Ordinal);
        Assert.DoesNotContain("\"Value\"", entry.Changes, StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Requirement", "RB-04")]
    public async Task Draft_IsNotFound_ForOtherUsers_EvenReviewers()
    {
        var c = Seed(Draft());
        await Assert.ThrowsAsync<NotFoundException>(() => _service.GetAsync(Actors.Reviewer(), c.Id, Ct));
        await Assert.ThrowsAsync<NotFoundException>(() => _service.GetAsync(Actors.Author(Other), c.Id, Ct));
    }

    [Fact]
    [Trait("Requirement", "RB-04")]
    public async Task Draft_IsVisible_ToOwnerAndAdmin()
    {
        var c = Seed(Draft());
        Assert.Same(c, await _service.GetAsync(Actors.Author(), c.Id, Ct));
        Assert.Same(c, await _service.GetAsync(Actors.Admin(), c.Id, Ct));
    }

    [Fact]
    [Trait("Requirement", "RB-04")]
    public async Task Contract_FromAnotherOrganization_IsNotFound()
    {
        var c = Seed(Contract.Create(Guid.NewGuid(), Owner, "CTR-2026-0009", Details(), Now));
        c.Submit(Owner, Today, Now);
        await Assert.ThrowsAsync<NotFoundException>(() => _service.GetAsync(Actors.Viewer(), c.Id, Ct));
    }

    [Fact]
    [Trait("Requirement", "SR-05")]
    public async Task Search_HidesOtherUsersDrafts()
    {
        Seed(Draft(owner: Owner));
        Seed(Draft(owner: Other));
        Seed(InReview(owner: Other));

        var mine = await _service.SearchAsync(Actors.Author(), new ContractQuery(), Ct);
        var admin = await _service.SearchAsync(Actors.Admin(), new ContractQuery(), Ct);

        Assert.Equal(2, mine.TotalCount);
        Assert.Equal(3, admin.TotalCount);
    }

    [Theory]
    [Trait("Requirement", "SR-04")]
    [InlineData(0, 20)]
    [InlineData(1, 0)]
    [InlineData(1, 101)]
    public async Task Search_WithOutOfRangePaging_IsAValidationError(int page, int pageSize) =>
        await Assert.ThrowsAsync<ValidationException>(() => _service.SearchAsync(Actors.Viewer(), new ContractQuery { Page = page, PageSize = pageSize }, Ct));

    [Fact]
    [Trait("Requirement", "RB-03")]
    public async Task VisibilityIsChecked_BeforeRole_SoHiddenDraftsGive404Not403()
    {
        var c = Seed(Draft());
        await Assert.ThrowsAsync<NotFoundException>(() => _service.ApproveAsync(Actors.Viewer(), c.Id, null, null, Ct));
    }

    [Fact]
    [Trait("Requirement", "RB-03")]
    public async Task Approve_WithoutApproverRole_IsForbidden()
    {
        var c = Seed(PendingApproval());
        await Assert.ThrowsAsync<ForbiddenException>(() => _service.ApproveAsync(Actors.Reviewer("user-reviewer-2"), c.Id, null, null, Ct));
    }

    [Fact]
    [Trait("Requirement", "RB-02")]
    public async Task Admin_HasNoWorkflowPowers_WithoutTheRelevantRole()
    {
        var c = Seed(PendingApproval());
        await Assert.ThrowsAsync<ForbiddenException>(() => _service.ApproveAsync(Actors.Admin(), c.Id, null, null, Ct));
        await Assert.ThrowsAsync<ForbiddenException>(() => _service.TerminateAsync(Actors.Admin(), c.Id, "A valid termination reason.", null, Ct));
    }

    [Fact]
    [Trait("Requirement", "BR-01")]
    public async Task DualRoleUser_CannotApproveTheirOwnContract()
    {
        var dual = Actors.User(Owner, Roles.Author, Roles.Approver);
        var c = Seed(PendingApproval(owner: Owner));
        var ex = await Assert.ThrowsAsync<DomainException>(() => _service.ApproveAsync(dual, c.Id, null, null, Ct));
        Assert.Equal(ErrorCodes.SeparationOfDuties, ex.Code);
    }

    [Fact]
    [Trait("Requirement", "CT-05")]
    public async Task Update_WithStaleVersion_IsAConcurrencyConflict()
    {
        var c = Seed(Draft());
        await Assert.ThrowsAsync<ConcurrencyException>(() => _service.UpdateAsync(Actors.Author(), c.Id, Details(title: "New title"), [1, 2, 3], Ct));
        Assert.Equal("Cleaning services", c.Title);
    }

    [Fact]
    [Trait("Requirement", "LC-02")]
    public async Task Submit_NotifiesReviewers_ButNotTheOwner()
    {
        var c = Seed(Draft());
        await _service.SubmitAsync(Actors.Author(), c.Id, null, Ct);

        var recipients = _notifications.Items.Select(n => n.UserId).ToList();
        Assert.Equal(new[] { Reviewer, "user-reviewer-2" }, recipients);
        Assert.All(_notifications.Items, n => Assert.Equal(NotificationTypes.SubmittedForReview, n.Type));
    }

    [Fact]
    [Trait("Requirement", "LC-04")]
    public async Task Forward_NotifiesApprovers_ExceptOwnerAndForwardingReviewer()
    {
        var c = Seed(InReview());
        await _service.ForwardAsync(Actors.Reviewer(), c.Id, null, null, Ct);

        Assert.Equal(new[] { Approver1, Approver2 }, _notifications.Items.Select(n => n.UserId));
    }

    [Fact]
    [Trait("Requirement", "LC-14")]
    public async Task Transition_SavesStateAuditAndNotificationsInOneUnitOfWork()
    {
        var c = Seed(PendingApproval());
        await _service.ApproveAsync(Actors.Approver(), c.Id, "Fine.", null, Ct);

        Assert.Equal(1, _unitOfWork.Saves);
        Assert.Equal(ContractStatus.Approved, c.Status);
        Assert.Single(_audit.Entries, e => e.Action == AuditActions.ContractApproved);
        Assert.Single(_notifications.Items, n => n.UserId == Owner && n.Type == NotificationTypes.Approved);
    }

    [Fact]
    [Trait("Requirement", "LC-07")]
    public async Task Approval_ThatActivatesImmediately_AuditsBothTransitions()
    {
        var c = Seed(PendingApproval(Details(start: Today)));
        await _service.ApproveAsync(Actors.Approver(), c.Id, null, null, Ct);

        Assert.Equal(
            new[] { AuditActions.ContractApproved, AuditActions.ContractActivated },
            _audit.Entries.Select(e => e.Action));
    }

    [Theory]
    [Trait("Requirement", "RB-02")]
    [InlineData(Roles.Viewer, false)]
    [InlineData(Roles.Reviewer, true)]
    [InlineData(Roles.Approver, true)]
    [InlineData(Roles.Admin, true)]
    public async Task History_Visibility_ByRole(string role, bool allowed)
    {
        var c = Seed(InReview());
        var task = _service.GetHistoryAsync(Actors.User("someone", role), c.Id, 1, 50, Ct);
        if (allowed)
        {
            await task;
        }
        else
        {
            await Assert.ThrowsAsync<ForbiddenException>(() => task);
        }
    }

    [Fact]
    [Trait("Requirement", "RB-02")]
    public async Task History_ForAuthors_IsLimitedToTheirOwnContracts()
    {
        var mine = Seed(InReview(owner: Owner));
        var theirs = Seed(InReview(owner: Other));

        await _service.GetHistoryAsync(Actors.Author(), mine.Id, 1, 50, Ct);
        await Assert.ThrowsAsync<ForbiddenException>(() => _service.GetHistoryAsync(Actors.Author(), theirs.Id, 1, 50, Ct));
    }

    [Fact]
    public void Permissions_ForAnApproverWhoForwardedTheContract_HideApproveAndReject()
    {
        var c = PendingApproval(reviewer: Approver1);
        var p = _service.PermissionsFor(Actors.User(Approver1, Roles.Reviewer, Roles.Approver), c);

        Assert.False(p.CanApprove);
        Assert.False(p.CanReject);
    }

    [Fact]
    public void Permissions_ForOwnerOfDraft_AllowEditDeleteSubmitOnly()
    {
        var p = _service.PermissionsFor(Actors.Author(), Draft());

        Assert.True(p.CanEdit && p.CanDelete && p.CanSubmit);
        Assert.False(p.CanReturn || p.CanForward || p.CanApprove || p.CanReject || p.CanTerminate || p.CanRenew);
    }
}
