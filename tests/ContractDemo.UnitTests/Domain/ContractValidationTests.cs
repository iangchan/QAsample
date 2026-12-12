using ContractDemo.UnitTests.TestSupport;
using static ContractDemo.UnitTests.TestSupport.TestData;

namespace ContractDemo.UnitTests.Domain;

/// <summary>Field rules from spec §4.1.</summary>
public sealed class ContractValidationTests
{
    private static ValidationException Invalid(ContractDetails details) =>
        Assert.Throws<ValidationException>(() => Contract.Create(Org, Owner, "CTR-2026-0001", details, Now));

    [Theory]
    [Trait("Requirement", "CT-02")]
    [InlineData(0.01)]
    [InlineData(49_999.99)]
    [InlineData(10_000_000.00)]
    public void Value_WithinRange_IsAccepted(double value)
    {
        var contract = Draft(Details(value: (decimal)value));
        Assert.Equal((decimal)value, contract.Value);
    }

    [Theory]
    [Trait("Requirement", "CT-02")]
    [InlineData(-0.01)]
    [InlineData(10_000_000.01)]
    public void Value_OutsideRange_IsRejected(double value)
    {
        var ex = Invalid(Details(value: (decimal)value));
        Assert.Contains(nameof(ContractDetails.Value), ex.Errors.Keys);
    }

    [Fact]
    [Trait("Requirement", "CT-02")]
    public void Value_WithThreeDecimalPlaces_IsRejected()
    {
        var ex = Invalid(Details(value: 100.005m));
        Assert.Contains(nameof(ContractDetails.Value), ex.Errors.Keys);
    }

    [Theory]
    [Trait("Requirement", "CT-02")]
    [InlineData(ContractType.Services)]
    [InlineData(ContractType.Supply)]
    [InlineData(ContractType.License)]
    [InlineData(ContractType.Lease)]
    public void ZeroValue_IsRejected_UnlessNda(ContractType type)
    {
        var ex = Invalid(Details(value: 0m, type: type));
        Assert.Contains(nameof(ContractDetails.Value), ex.Errors.Keys);
    }

    [Fact]
    [Trait("Requirement", "CT-02")]
    public void ZeroValue_IsAccepted_ForNda()
    {
        var contract = Draft(Details(value: 0m, type: ContractType.NDA));
        Assert.Equal(0m, contract.Value);
    }

    [Fact]
    [Trait("Requirement", "CT-03")]
    public void EndDate_SameAsStartDate_IsRejected()
    {
        var start = Today.AddDays(10);
        var ex = Invalid(Details(start: start, end: start));
        Assert.Contains(nameof(ContractDetails.EndDate), ex.Errors.Keys);
    }

    [Fact]
    [Trait("Requirement", "CT-03")]
    public void Term_OfExactlyTenYears_IsAccepted()
    {
        var start = Today.AddDays(10);
        var contract = Draft(Details(start: start, end: start.AddYears(10)));
        Assert.Equal(start.AddYears(10), contract.EndDate);
    }

    [Fact]
    [Trait("Requirement", "CT-03")]
    public void Term_LongerThanTenYears_IsRejected()
    {
        var start = Today.AddDays(10);
        var ex = Invalid(Details(start: start, end: start.AddYears(10).AddDays(1)));
        Assert.Contains(nameof(ContractDetails.EndDate), ex.Errors.Keys);
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(3, true)]
    [InlineData(200, true)]
    [InlineData(201, false)]
    public void Title_LengthBoundaries(int length, bool valid)
    {
        var details = Details(title: new string('T', length));
        if (valid)
        {
            Assert.Equal(length, Draft(details).Title.Length);
        }
        else
        {
            Assert.Contains(nameof(ContractDetails.Title), Invalid(details).Errors.Keys);
        }
    }

    [Theory]
    [InlineData(1, false)]
    [InlineData(2, true)]
    [InlineData(200, true)]
    [InlineData(201, false)]
    public void Counterparty_LengthBoundaries(int length, bool valid)
    {
        var details = Details(counterparty: new string('C', length));
        if (valid)
        {
            Assert.Equal(length, Draft(details).CounterpartyName.Length);
        }
        else
        {
            Assert.Contains(nameof(ContractDetails.CounterpartyName), Invalid(details).Errors.Keys);
        }
    }

    [Theory]
    [InlineData(5000, true)]
    [InlineData(5001, false)]
    public void Description_LengthBoundaries(int length, bool valid)
    {
        var details = Details(description: new string('D', length));
        if (valid)
        {
            Assert.Equal(length, Draft(details).Description!.Length);
        }
        else
        {
            Assert.Contains(nameof(ContractDetails.Description), Invalid(details).Errors.Keys);
        }
    }

    [Theory]
    [InlineData(-1, false)]
    [InlineData(0, true)]
    [InlineData(180, true)]
    [InlineData(181, false)]
    public void RenewalNoticeDays_Boundaries(int days, bool valid)
    {
        var details = Details(notice: days);
        if (valid)
        {
            Assert.Equal(days, Draft(details).RenewalNoticeDays);
        }
        else
        {
            Assert.Contains(nameof(ContractDetails.RenewalNoticeDays), Invalid(details).Errors.Keys);
        }
    }

    [Fact]
    [Trait("Requirement", "CT-06")]
    public void Validation_ReportsEveryFailingField_AtOnce()
    {
        var start = Today.AddDays(10);
        var ex = Invalid(new ContractDetails("ab", null, "x", ContractType.Services, -5m, start, start, RenewalType.None, 999));

        Assert.Equal(
            new[] { "CounterpartyName", "EndDate", "RenewalNoticeDays", "Title", "Value" },
            ex.Errors.Keys.Order(StringComparer.Ordinal));
    }

    [Fact]
    public void TextFields_AreTrimmed()
    {
        var contract = Draft(Details(title: "  Cleaning  ", counterparty: "  Bluefin  ", description: "   "));

        Assert.Equal("Cleaning", contract.Title);
        Assert.Equal("Bluefin", contract.CounterpartyName);
        Assert.Null(contract.Description);
    }

    [Fact]
    [Trait("Requirement", "LC-01")]
    public void Create_StartsAsDraft_OwnedByCreator()
    {
        var contract = Draft();

        Assert.Equal(ContractStatus.Draft, contract.Status);
        Assert.Equal(Owner, contract.OwnerId);
        Assert.Equal("CTR-2026-0001", contract.ReferenceNumber);
        Assert.Equal(0, contract.ApprovalRound);
    }
}
