using ContractDemo.Application;
using ContractDemo.UnitTests.TestSupport;
using static ContractDemo.UnitTests.TestSupport.TestData;

namespace ContractDemo.UnitTests.Application;

/// <summary>Admin rules (spec RB-05, RB-06, AUTH-04, DM-02).</summary>
public sealed class UserAdminServiceTests
{
    private readonly FakeUserAccountStore _store = new();
    private readonly FakeAuditRepository _audit = new();
    private readonly UserAdminService _service;
    private readonly Actor _admin = Actors.Admin("admin-1");

    public UserAdminServiceTests()
    {
        _service = new UserAdminService(_store, _audit, new AuditWriter(_audit, new FakeClock(Now)), new FakeUnitOfWork());
        _store.Users.Add(new UserSummary("admin-1", "admin1", "Iris Admin", null, true, false, [Roles.Admin]));
        _store.Users.Add(new UserSummary("author-1", "author1", "Ada Author", null, true, false, [Roles.Author]));
    }

    [Fact]
    public async Task NonAdmin_CannotManageUsers() =>
        await Assert.ThrowsAsync<ForbiddenException>(() => _service.ListAsync(Actors.Approver(), Ct));

    [Fact]
    [Trait("Requirement", "RB-05")]
    public async Task Admin_CannotChangeTheirOwnRoles()
    {
        var ex = await Assert.ThrowsAsync<DomainException>(() => _service.SetRolesAsync(_admin, "admin-1", [Roles.Viewer], Ct));
        Assert.Equal(ErrorCodes.SelfModification, ex.Code);
    }

    [Fact]
    [Trait("Requirement", "RB-05")]
    public async Task Admin_CannotDeactivateThemselves()
    {
        var ex = await Assert.ThrowsAsync<DomainException>(() => _service.SetActiveAsync(_admin, "admin-1", false, Ct));
        Assert.Equal(ErrorCodes.SelfModification, ex.Code);
    }

    [Fact]
    [Trait("Requirement", "RB-06")]
    public async Task RemovingTheLastActiveAdmin_IsRejected()
    {
        _store.Users.Add(new UserSummary("admin-2", "admin2", "Ivan Admin", null, true, false, [Roles.Admin]));
        await _service.SetActiveAsync(_admin, "admin-2", false, Ct); // admin-1 remains: allowed

        // Now only admin-1 is active, so a second admin can't demote them.
        _store.Users.Add(new UserSummary("admin-3", "admin3", "Third Admin", null, false, false, [Roles.Admin]));
        var other = Actors.Admin("admin-3");
        var ex = await Assert.ThrowsAsync<DomainException>(() => _service.SetRolesAsync(other, "admin-1", [Roles.Viewer], Ct));
        Assert.Equal(ErrorCodes.LastAdmin, ex.Code);
    }

    [Fact]
    [Trait("Requirement", "RB-01")]
    public async Task EveryUser_NeedsAtLeastOneRole()
    {
        var ex = await Assert.ThrowsAsync<ValidationException>(() => _service.SetRolesAsync(_admin, "author-1", [], Ct));
        Assert.Contains("Roles", ex.Errors.Keys);
    }

    [Fact]
    [Trait("Requirement", "RB-01")]
    public async Task UnknownRoles_AreRejected() =>
        await Assert.ThrowsAsync<ValidationException>(() => _service.SetRolesAsync(_admin, "author-1", ["SuperUser"], Ct));

    [Fact]
    [Trait("Requirement", "AU-01")]
    public async Task RoleChange_IsAudited()
    {
        await _service.SetRolesAsync(_admin, "author-1", [Roles.Author, Roles.Approver], Ct);

        var entry = Assert.Single(_audit.Entries);
        Assert.Equal(AuditActions.UserRolesChanged, entry.Action);
        Assert.Equal("author-1", entry.EntityId);
    }

    [Fact]
    [Trait("Requirement", "AUTH-04")]
    public async Task Password_ContainingTheUserName_IsRejected()
    {
        var ex = await Assert.ThrowsAsync<ValidationException>(() =>
            _service.CreateAsync(_admin, new NewUser("newuser", "New User", "new@example.test", "my-NEWUSER-password", [Roles.Viewer]), Ct));
        Assert.Contains("Password", ex.Errors.Keys);
    }

    [Theory]
    [Trait("Requirement", "AUTH-08")]
    [InlineData("new@localhost")]
    [InlineData("new@example")]
    [InlineData("new@.example")]
    [InlineData("new@example.")]
    [InlineData("new@example..test")]
    [InlineData("new@")]
    public async Task Email_OnADotlessOrMalformedDomain_IsRejected(string email)
    {
        var ex = await Assert.ThrowsAsync<ValidationException>(() =>
            _service.CreateAsync(_admin, new NewUser("newuser", "New User", email, "correct-horse-battery", [Roles.Viewer]), Ct));
        Assert.Contains("Email", ex.Errors.Keys);
    }

    [Theory]
    [Trait("Requirement", "AUTH-08")]
    [InlineData("new@example.test")]
    [InlineData("first.last@mail.example.co.uk")]
    public async Task Email_OnADottedDomain_IsAccepted(string email)
    {
        await _service.CreateAsync(_admin, new NewUser("newuser", "New User", email, "correct-horse-battery", [Roles.Viewer]), Ct);
        Assert.Single(_audit.Entries);
    }

    [Fact]
    [Trait("Requirement", "AU-04")]
    public async Task CreatedUser_AuditEntry_NeverContainsThePassword()
    {
        await _service.CreateAsync(_admin, new NewUser("newuser", "New User", "new@example.test", "correct-horse-battery", [Roles.Viewer]), Ct);
        Assert.DoesNotContain("correct-horse-battery", Assert.Single(_audit.Entries).Changes, StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Requirement", "DM-02")]
    public async Task DemoAccounts_CannotBeChanged()
    {
        _store.Users.Add(new UserSummary("demo-1", "demo.author", "Demo Author", null, true, true, [Roles.Author]));
        var ex = await Assert.ThrowsAsync<DomainException>(() => _service.SetRolesAsync(_admin, "demo-1", [Roles.Viewer], Ct));
        Assert.Equal(ErrorCodes.DemoAccount, ex.Code);
    }
}
