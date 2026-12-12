using ContractDemo.UnitTests.TestSupport;
using static ContractDemo.UnitTests.TestSupport.TestData;

namespace ContractDemo.UnitTests.Domain;

/// <summary>Separation of duties and approval thresholds (spec §6.1).</summary>
public sealed class ApprovalRulesTests
{
    private static void AssertCode(string code, Action act) => Assert.Equal(code, Assert.Throws<DomainException>(act).Code);

    [Theory]
    [Trait("Requirement", "BR-03")]
    [InlineData(49_999.99, 1)]
    [InlineData(50_000.00, 2)]
    [InlineData(50_000.01, 2)]
    [InlineData(0.01, 1)]
    public void RequiredApprovals_DependsOnTheThreshold(double value, int expected) =>
        Assert.Equal(expected, Draft(Details(value: (decimal)value)).RequiredApprovals);

    [Fact]
    [Trait("Requirement", "BR-03")]
    public void BelowThreshold_OneApprovalCompletesApproval()
    {
        var c = PendingApproval(Details(value: 49_999.99m));
        Assert.Equal(ApprovalOutcome.Approved, c.Approve(Approver1, null, Today, Now));
        Assert.Equal(ContractStatus.Approved, c.Status);
    }

    [Fact]
    [Trait("Requirement", "BR-03")]
    public void AtThreshold_FirstApprovalIsRecorded_SecondCompletesApproval()
    {
        var c = PendingApproval(Details(value: 50_000m));

        Assert.Equal(ApprovalOutcome.Recorded, c.Approve(Approver1, null, Today, Now));
        Assert.Equal(ContractStatus.PendingApproval, c.Status);
        Assert.Equal(ApprovalOutcome.Approved, c.Approve(Approver2, null, Today, Now));
        Assert.Equal(ContractStatus.Approved, c.Status);
    }

    [Fact]
    [Trait("Requirement", "BR-01")]
    public void Owner_CannotApprove_TheirOwnContract_EvenWithApproverRole() =>
        AssertCode(ErrorCodes.SeparationOfDuties, () => PendingApproval().Approve(Owner, null, Today, Now));

    [Fact]
    [Trait("Requirement", "BR-01")]
    public void Owner_CannotReview_TheirOwnContract()
    {
        AssertCode(ErrorCodes.SeparationOfDuties, () => InReview().Forward(Owner, null, Today, Now));
        AssertCode(ErrorCodes.SeparationOfDuties, () => InReview().ReturnForChanges(Owner, "comment", Now));
    }

    [Fact]
    [Trait("Requirement", "BR-01")]
    public void Owner_CannotRejectTerminateOrRenew_TheirOwnContract()
    {
        AssertCode(ErrorCodes.SeparationOfDuties, () => PendingApproval().Reject(Owner, "comment", Now));
        AssertCode(ErrorCodes.SeparationOfDuties, () => Approved().Terminate(Owner, "A valid termination reason.", Now));

        var active = Active(Today.AddDays(-300), Today.AddDays(10), RenewalType.Manual);
        AssertCode(ErrorCodes.SeparationOfDuties, () => active.Renew(Owner, Today.AddDays(400), Today, Now));
    }

    [Fact]
    [Trait("Requirement", "BR-02")]
    public void ForwardingReviewer_CannotApproveOrReject()
    {
        var c = PendingApproval(reviewer: Approver1);

        AssertCode(ErrorCodes.SeparationOfDuties, () => c.Approve(Approver1, null, Today, Now));
        AssertCode(ErrorCodes.SeparationOfDuties, () => c.Reject(Approver1, "comment", Now));
    }

    [Fact]
    [Trait("Requirement", "BR-04")]
    public void SameApprover_CannotApproveTwice()
    {
        var c = PendingApproval(Details(value: 75_000m));
        c.Approve(Approver1, null, Today, Now);

        AssertCode(ErrorCodes.AlreadyDecided, () => c.Approve(Approver1, null, Today, Now));
        Assert.Single(c.CurrentRoundApprovals);
    }

    [Fact]
    [Trait("Requirement", "BR-04")]
    public void Approver_WhoApproved_CannotThenReject_InTheSameRound()
    {
        var c = PendingApproval(Details(value: 75_000m));
        c.Approve(Approver1, null, Today, Now);

        AssertCode(ErrorCodes.AlreadyDecided, () => c.Reject(Approver1, "Changed my mind", Now));
    }

    [Fact]
    [Trait("Requirement", "BR-05")]
    [Trait("Requirement", "LC-05")]
    public void Rejection_AfterOneOfTwoApprovals_ReturnsToDraft_AndNextRoundStartsFresh()
    {
        var c = PendingApproval(Details(value: 75_000m));
        c.Approve(Approver1, null, Today, Now);
        c.Reject(Approver2, "Price is too high.", Now);

        Assert.Equal(ContractStatus.Draft, c.Status);
        Assert.Null(c.ReviewerId);

        // Back through review: the earlier approval no longer counts, and Approver1 may decide again.
        c.Submit(Owner, Today, Now);
        c.Forward(Reviewer, null, Today, Now);
        Assert.Equal(2, c.ApprovalRound);
        Assert.Empty(c.CurrentRoundApprovals);
        Assert.Equal(ApprovalOutcome.Recorded, c.Approve(Approver1, null, Today, Now));

        // History from round 1 is kept.
        Assert.Equal(3, c.Approvals.Count);
    }

    [Theory]
    [Trait("Requirement", "LC-05")]
    [InlineData("")]
    [InlineData("  ")]
    public void Reject_WithoutComment_IsAValidationError(string comment)
    {
        var c = PendingApproval();
        Assert.Throws<ValidationException>(() => c.Reject(Approver1, comment, Now));
        Assert.Equal(ContractStatus.PendingApproval, c.Status);
    }

    [Fact]
    [Trait("Requirement", "BR-11")]
    public void Forward_IsRejected_WhenEndDateHasPassed()
    {
        var c = InReview(Details(start: Today, end: Today.AddDays(5)));
        AssertCode(ErrorCodes.EndDatePassed, () => c.Forward(Reviewer, null, Today.AddDays(6), Now));
    }

    [Fact]
    [Trait("Requirement", "BR-11")]
    public void Approve_IsRejected_WhenEndDateHasPassed()
    {
        var c = PendingApproval(Details(start: Today, end: Today.AddDays(5)));
        AssertCode(ErrorCodes.EndDatePassed, () => c.Approve(Approver1, null, Today.AddDays(6), Now));
    }

    [Fact]
    [Trait("Requirement", "BR-11")]
    public void Approve_IsAllowed_OnTheEndDateItself()
    {
        var c = PendingApproval(Details(start: Today, end: Today.AddDays(5)));
        Assert.Equal(ApprovalOutcome.Activated, c.Approve(Approver1, null, Today.AddDays(5), Now));
    }
}
