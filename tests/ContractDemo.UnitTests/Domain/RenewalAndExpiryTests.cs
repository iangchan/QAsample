using ContractDemo.UnitTests.TestSupport;
using static ContractDemo.UnitTests.TestSupport.TestData;

namespace ContractDemo.UnitTests.Domain;

/// <summary>Dates, renewals and expiry (spec §6.2).</summary>
public sealed class RenewalAndExpiryTests
{
    private static void AssertCode(string code, Action act) => Assert.Equal(code, Assert.Throws<DomainException>(act).Code);

    [Theory]
    [Trait("Requirement", "BR-08")]
    [InlineData(31, false)] // one day before the notice window opens
    [InlineData(30, true)]  // first day of the window: today == EndDate − RenewalNoticeDays
    [InlineData(1, true)]
    [InlineData(0, true)]   // the end date itself
    public void ExpiringSoon_Boundaries(int daysUntilEnd, bool expected)
    {
        var c = Active(Today.AddDays(-200), Today.AddDays(daysUntilEnd), notice: 30);
        Assert.Equal(expected, c.IsExpiringSoon(Today));
    }

    [Fact]
    [Trait("Requirement", "BR-08")]
    public void ExpiringSoon_WithZeroNoticeDays_IsOnlyTheEndDate()
    {
        var c = Active(Today.AddDays(-200), Today.AddDays(1), notice: 0);
        Assert.False(c.IsExpiringSoon(Today));
        Assert.True(c.IsExpiringSoon(Today.AddDays(1)));
    }

    [Fact]
    [Trait("Requirement", "BR-08")]
    public void ExpiringSoon_IsFalse_ForNonActiveContracts() =>
        Assert.False(Approved(Details(start: Today.AddDays(1), end: Today.AddDays(5))).IsExpiringSoon(Today));

    [Fact]
    [Trait("Requirement", "BR-09")]
    public void ExpiringNotification_IsMarkedOnlyOnce()
    {
        var c = Active(Today.AddDays(-200), Today.AddDays(10));

        Assert.True(c.TryMarkExpiringNotified(Today, Now));
        Assert.False(c.TryMarkExpiringNotified(Today.AddDays(1), Now));
    }

    [Fact]
    [Trait("Requirement", "BR-06")]
    public void AutoRenew_ExtendsByTheInitialTerm()
    {
        var start = Today.AddDays(-365);
        var c = Active(start, Today.AddDays(-1), RenewalType.Auto);

        Assert.Equal(EndOfTermOutcome.Renewed, c.ProcessEndOfTerm(Today, Now));
        Assert.Equal(ContractStatus.Active, c.Status);
        Assert.Equal(Today.AddDays(-1).AddDays(364), c.EndDate);
    }

    [Fact]
    [Trait("Requirement", "BR-06")]
    public void AutoRenew_DoesNotCompound_TheTermStaysTheInitialLength()
    {
        var start = Today.AddDays(-100);
        var c = Active(start, Today.AddDays(-1), RenewalType.Auto); // 99-day term
        var term = c.InitialEndDate!.Value.DayNumber - start.DayNumber;

        c.ProcessEndOfTerm(Today, Now);
        var firstRenewalEnd = c.EndDate;
        c.ProcessEndOfTerm(firstRenewalEnd.AddDays(1), Now);

        Assert.Equal(firstRenewalEnd.AddDays(term), c.EndDate);
    }

    [Fact]
    [Trait("Requirement", "BR-06")]
    public void AutoRenew_CatchesUp_WhenSeveralTermsWereMissed()
    {
        var start = Today.AddDays(-35);
        var c = Active(start, start.AddDays(10), RenewalType.Auto); // 10-day term, ended 25 days ago

        Assert.Equal(EndOfTermOutcome.Renewed, c.ProcessEndOfTerm(Today, Now));
        Assert.True(c.EndDate >= Today);
        Assert.Equal(start.AddDays(40), c.EndDate);
    }

    [Fact]
    [Trait("Requirement", "BR-06")]
    public void AutoRenew_StopsAtTheTenYearCap_AndExpiresInstead()
    {
        var start = Today.AddYears(-10).AddDays(-1);
        var c = Active(start, start.AddYears(10), RenewalType.Auto); // the full 10-year term has just ended

        Assert.Equal(EndOfTermOutcome.Expired, c.ProcessEndOfTerm(Today, Now));
        Assert.Equal(ContractStatus.Expired, c.Status);
    }

    [Fact]
    [Trait("Requirement", "BR-07")]
    public void ManualRenew_WhileExpiringSoon_ExtendsEndDate_AndResetsNotification()
    {
        var c = Active(Today.AddDays(-300), Today.AddDays(10), RenewalType.Manual);
        c.TryMarkExpiringNotified(Today, Now);

        c.Renew(Approver1, Today.AddDays(375), Today, Now);

        Assert.Equal(Today.AddDays(375), c.EndDate);
        Assert.Null(c.ExpiringNotifiedAt);
        Assert.Equal(ContractStatus.Active, c.Status);
    }

    [Fact]
    [Trait("Requirement", "BR-07")]
    public void ManualRenew_BeforeTheNoticeWindow_IsRejected()
    {
        var c = Active(Today.AddDays(-30), Today.AddDays(200), RenewalType.Manual);
        AssertCode(ErrorCodes.RenewalNotAllowed, () => c.Renew(Approver1, Today.AddDays(500), Today, Now));
    }

    [Fact]
    [Trait("Requirement", "BR-07")]
    public void ManualRenew_ToADateNotAfterCurrentEnd_IsAValidationError()
    {
        var c = Active(Today.AddDays(-300), Today.AddDays(10), RenewalType.Manual);
        Assert.Throws<ValidationException>(() => c.Renew(Approver1, Today.AddDays(10), Today, Now));
    }

    [Fact]
    [Trait("Requirement", "BR-07")]
    public void ManualRenew_BeyondTenYearsFromStart_IsAValidationError()
    {
        var start = Today.AddDays(-300);
        var c = Active(start, Today.AddDays(10), RenewalType.Manual);

        Assert.Throws<ValidationException>(() => c.Renew(Approver1, start.AddYears(10).AddDays(1), Today, Now));
        c.Renew(Approver1, start.AddYears(10), Today, Now);
        Assert.Equal(start.AddYears(10), c.EndDate);
    }

    [Theory]
    [Trait("Requirement", "BR-10")]
    [Trait("Requirement", "BR-07")]
    [InlineData(RenewalType.None)]
    [InlineData(RenewalType.Auto)]
    public void ManualRenew_IsOnlyForManualContracts(RenewalType renewal)
    {
        var c = Active(Today.AddDays(-300), Today.AddDays(10), renewal);
        AssertCode(ErrorCodes.RenewalNotAllowed, () => c.Renew(Approver1, Today.AddDays(375), Today, Now));
    }
}
