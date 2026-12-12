using ContractDemo.UnitTests.TestSupport;
using static ContractDemo.UnitTests.TestSupport.TestData;

namespace ContractDemo.UnitTests.Domain;

/// <summary>Lifecycle transitions from spec §6.</summary>
public sealed class LifecycleTests
{
    private static void AssertCode(string code, Action act) => Assert.Equal(code, Assert.Throws<DomainException>(act).Code);

    [Fact]
    [Trait("Requirement", "LC-02")]
    public void Submit_ByOwner_MovesToInReview()
    {
        var c = Draft();
        c.Submit(Owner, Today, Now);
        Assert.Equal(ContractStatus.InReview, c.Status);
    }

    [Fact]
    [Trait("Requirement", "LC-02")]
    public void Submit_ByAnyoneButOwner_IsRejected() =>
        AssertCode(ErrorCodes.SeparationOfDuties, () => Draft().Submit(Other, Today, Now));

    [Fact]
    [Trait("Requirement", "LC-02")]
    public void Submit_WithStartDateInThePast_IsAValidationError()
    {
        var c = Draft(Details(start: Today.AddDays(1)));
        var ex = Assert.Throws<ValidationException>(() => c.Submit(Owner, Today.AddDays(2), Now));
        Assert.Contains("StartDate", ex.Errors.Keys);
        Assert.Equal(ContractStatus.Draft, c.Status);
    }

    [Fact]
    [Trait("Requirement", "LC-02")]
    public void Submit_WithStartDateToday_IsAllowed()
    {
        var c = Draft(Details(start: Today));
        c.Submit(Owner, Today, Now);
        Assert.Equal(ContractStatus.InReview, c.Status);
    }

    [Fact]
    [Trait("Requirement", "LC-03")]
    public void Return_WithComment_MovesBackToDraft_AndRecordsComment()
    {
        var c = InReview();
        c.ReturnForChanges(Reviewer, "  Please fix the dates.  ", Now);

        Assert.Equal(ContractStatus.Draft, c.Status);
        var comment = Assert.Single(c.ReviewComments);
        Assert.Equal(ReviewCommentKind.Return, comment.Kind);
        Assert.Equal("Please fix the dates.", comment.Text);
        Assert.Equal(Reviewer, comment.AuthorId);
    }

    [Theory]
    [Trait("Requirement", "LC-03")]
    [InlineData("")]
    [InlineData("   ")]
    public void Return_WithoutComment_IsAValidationError(string comment)
    {
        var c = InReview();
        Assert.Throws<ValidationException>(() => c.ReturnForChanges(Reviewer, comment, Now));
        Assert.Equal(ContractStatus.InReview, c.Status);
    }

    [Fact]
    [Trait("Requirement", "LC-03")]
    public void Return_WithCommentOver2000Characters_IsAValidationError() =>
        Assert.Throws<ValidationException>(() => InReview().ReturnForChanges(Reviewer, new string('x', 2001), Now));

    [Fact]
    [Trait("Requirement", "LC-04")]
    public void Forward_MovesToPendingApproval_SetsReviewer_AndStartsRound()
    {
        var c = InReview();
        c.Forward(Reviewer, null, Today, Now);

        Assert.Equal(ContractStatus.PendingApproval, c.Status);
        Assert.Equal(Reviewer, c.ReviewerId);
        Assert.Equal(1, c.ApprovalRound);
    }

    [Fact]
    [Trait("Requirement", "LC-06")]
    public void FinalApproval_WithFutureStart_MovesToApproved_AndFreezesInitialEndDate()
    {
        var c = PendingApproval(Details(start: Today.AddDays(10)));
        var outcome = c.Approve(Approver1, null, Today, Now);

        Assert.Equal(ApprovalOutcome.Approved, outcome);
        Assert.Equal(ContractStatus.Approved, c.Status);
        Assert.Equal(c.EndDate, c.InitialEndDate);
    }

    [Fact]
    [Trait("Requirement", "LC-07")]
    public void FinalApproval_OnOrAfterStartDate_ActivatesImmediately()
    {
        var c = PendingApproval(Details(start: Today));
        var outcome = c.Approve(Approver1, null, Today, Now);

        Assert.Equal(ApprovalOutcome.Activated, outcome);
        Assert.Equal(ContractStatus.Active, c.Status);
    }

    [Fact]
    [Trait("Requirement", "LC-07")]
    public void TryActivate_ActivatesApprovedContract_OnlyOnceStartDateIsReached()
    {
        var c = Approved(Details(start: Today.AddDays(10)));

        Assert.False(c.TryActivate(Today.AddDays(9), Now));
        Assert.Equal(ContractStatus.Approved, c.Status);
        Assert.True(c.TryActivate(Today.AddDays(10), Now));
        Assert.Equal(ContractStatus.Active, c.Status);
    }

    [Theory]
    [Trait("Requirement", "LC-08")]
    [Trait("Requirement", "LC-09")]
    [InlineData(true)]
    [InlineData(false)]
    public void Terminate_FromApprovedOrActive_RecordsReason(bool active)
    {
        var c = active ? Active(Today.AddDays(-30), Today.AddDays(300)) : Approved();
        c.Terminate(Approver1, "Supplier went out of business.", Now);

        Assert.Equal(ContractStatus.Terminated, c.Status);
        Assert.Equal("Supplier went out of business.", c.TerminationReason);
        Assert.Equal(Now, c.TerminatedAt);
    }

    [Theory]
    [Trait("Requirement", "LC-08")]
    [InlineData(9, false)]
    [InlineData(10, true)]
    [InlineData(1000, true)]
    [InlineData(1001, false)]
    public void Terminate_ReasonLengthBoundaries(int length, bool valid)
    {
        var c = Approved();
        if (valid)
        {
            c.Terminate(Approver1, new string('r', length), Now);
            Assert.Equal(ContractStatus.Terminated, c.Status);
        }
        else
        {
            Assert.Throws<ValidationException>(() => c.Terminate(Approver1, new string('r', length), Now));
            Assert.Equal(ContractStatus.Approved, c.Status);
        }
    }

    [Fact]
    [Trait("Requirement", "LC-10")]
    public void EndOfTerm_WithoutRenewal_Expires()
    {
        var c = Active(Today.AddDays(-100), Today.AddDays(-1));
        Assert.Equal(EndOfTermOutcome.Expired, c.ProcessEndOfTerm(Today, Now));
        Assert.Equal(ContractStatus.Expired, c.Status);
    }

    [Fact]
    [Trait("Requirement", "LC-10")]
    public void EndOfTerm_OnTheEndDateItself_DoesNothing()
    {
        var c = Active(Today.AddDays(-100), Today);
        Assert.Equal(EndOfTermOutcome.None, c.ProcessEndOfTerm(Today, Now));
        Assert.Equal(ContractStatus.Active, c.Status);
    }

    [Fact]
    [Trait("Requirement", "LC-12")]
    public void Delete_DraftByOwner_SoftDeletes()
    {
        var c = Draft();
        c.Delete(Owner, Now);

        Assert.True(c.IsDeleted);
        Assert.Equal(Now, c.DeletedAt);
        Assert.Equal("CTR-2026-0001", c.ReferenceNumber);
    }

    [Fact]
    [Trait("Requirement", "LC-12")]
    public void Delete_ByNonOwner_IsRejected() =>
        AssertCode(ErrorCodes.SeparationOfDuties, () => Draft().Delete(Other, Now));

    [Fact]
    [Trait("Requirement", "LC-15")]
    public void Edit_InDraft_ByOwner_UpdatesFields()
    {
        var c = Draft();
        c.UpdateDetails(Owner, Details(title: "Updated title", value: 12_345.67m), Now);

        Assert.Equal("Updated title", c.Title);
        Assert.Equal(12_345.67m, c.Value);
    }

    [Theory]
    [Trait("Requirement", "LC-15")]
    [InlineData(ContractStatus.InReview)]
    [InlineData(ContractStatus.PendingApproval)]
    [InlineData(ContractStatus.Approved)]
    public void Edit_AfterSubmission_IsAnInvalidTransition(ContractStatus status)
    {
        var c = status switch
        {
            ContractStatus.InReview => InReview(),
            ContractStatus.PendingApproval => PendingApproval(),
            _ => Approved(),
        };

        AssertCode(ErrorCodes.InvalidTransition, () => c.UpdateDetails(Owner, Details(title: "Sneaky change"), Now));
    }

    public static TheoryData<string, string> InvalidTransitions => new()
    {
        // Each action attempted from every state it isn't allowed in (LC-13).
        { "Draft", "return" }, { "Draft", "forward" }, { "Draft", "approve" }, { "Draft", "reject" }, { "Draft", "terminate" }, { "Draft", "renew" },
        { "InReview", "submit" }, { "InReview", "approve" }, { "InReview", "reject" }, { "InReview", "terminate" }, { "InReview", "delete" },
        { "PendingApproval", "submit" }, { "PendingApproval", "return" }, { "PendingApproval", "forward" }, { "PendingApproval", "terminate" },
        { "Approved", "submit" }, { "Approved", "approve" }, { "Approved", "reject" }, { "Approved", "renew" }, { "Approved", "delete" },
        { "Active", "submit" }, { "Active", "forward" }, { "Active", "approve" }, { "Active", "delete" },
        { "Expired", "submit" }, { "Expired", "approve" }, { "Expired", "terminate" }, { "Expired", "renew" }, { "Expired", "delete" },
        { "Terminated", "submit" }, { "Terminated", "approve" }, { "Terminated", "terminate" }, { "Terminated", "renew" }, { "Terminated", "delete" },
    };

    [Theory]
    [Trait("Requirement", "LC-13")]
    [MemberData(nameof(InvalidTransitions))]
    public void InvalidTransition_IsRejected_AndLeavesStatusUnchanged(string status, string action)
    {
        var c = InState(Enum.Parse<ContractStatus>(status));
        var before = c.Status;

        Action act = action switch
        {
            "submit" => () => c.Submit(Owner, Today, Now),
            "return" => () => c.ReturnForChanges(Reviewer, "comment", Now),
            "forward" => () => c.Forward(Reviewer, null, Today, Now),
            "approve" => () => c.Approve(Approver2, null, Today, Now),
            "reject" => () => c.Reject(Approver2, "comment", Now),
            "terminate" => () => c.Terminate(Approver1, "A valid termination reason.", Now),
            "renew" => () => c.Renew(Approver1, c.EndDate.AddDays(30), c.EndDate.AddDays(-1), Now),
            "delete" => () => c.Delete(Owner, Now),
            _ => throw new ArgumentOutOfRangeException(nameof(action)),
        };

        AssertCode(ErrorCodes.InvalidTransition, act);
        Assert.Equal(before, c.Status);
    }

    private static Contract InState(ContractStatus status) => status switch
    {
        ContractStatus.Draft => Draft(),
        ContractStatus.InReview => InReview(),
        ContractStatus.PendingApproval => PendingApproval(),
        ContractStatus.Approved => Approved(),
        ContractStatus.Active => Active(Today.AddDays(-30), Today.AddDays(300), RenewalType.Manual),
        ContractStatus.Expired => Expired(),
        ContractStatus.Terminated => Terminated(),
        _ => throw new ArgumentOutOfRangeException(nameof(status)),
    };

    private static Contract Expired()
    {
        var c = Active(Today.AddDays(-100), Today.AddDays(-1), RenewalType.Manual);
        c.ProcessEndOfTerm(Today, Now);
        return c;
    }

    private static Contract Terminated()
    {
        var c = Approved();
        c.Terminate(Approver1, "Terminated for testing.", Now);
        return c;
    }
}
