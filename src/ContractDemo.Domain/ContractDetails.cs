namespace ContractDemo.Domain;

/// <summary>The user-editable fields of a contract, with the validation rules from spec §4.1.</summary>
public sealed record ContractDetails(
    string Title,
    string? Description,
    string CounterpartyName,
    ContractType ContractType,
    decimal Value,
    DateOnly StartDate,
    DateOnly EndDate,
    RenewalType RenewalType,
    int RenewalNoticeDays)
{
    public const int TitleMin = 3;
    public const int TitleMax = 200;
    public const int DescriptionMax = 5000;
    public const int CounterpartyMin = 2;
    public const int CounterpartyMax = 200;
    public const decimal ValueMax = 10_000_000m;
    public const int MaxTermYears = 10;
    public const int RenewalNoticeMax = 180;
    public const int DefaultRenewalNoticeDays = 30;

    /// <summary>Returns a copy with text fields trimmed (spec: Title is trimmed).</summary>
    public ContractDetails Normalized() => this with
    {
        Title = (Title ?? string.Empty).Trim(),
        Description = string.IsNullOrWhiteSpace(Description) ? null : Description.Trim(),
        CounterpartyName = (CounterpartyName ?? string.Empty).Trim(),
    };

    /// <summary>Validates every field and throws one <see cref="ValidationException"/> listing all failures (CT-06).</summary>
    public void Validate()
    {
        var errors = new ValidationErrors();

        if (Title.Length is < TitleMin or > TitleMax)
        {
            errors.Add(nameof(Title), $"Title must be {TitleMin}–{TitleMax} characters.");
        }

        if (Description is { Length: > DescriptionMax })
        {
            errors.Add(nameof(Description), $"Description must be at most {DescriptionMax} characters.");
        }

        if (CounterpartyName.Length is < CounterpartyMin or > CounterpartyMax)
        {
            errors.Add(nameof(CounterpartyName), $"Counterparty name must be {CounterpartyMin}–{CounterpartyMax} characters.");
        }

        if (!Enum.IsDefined(ContractType))
        {
            errors.Add(nameof(ContractType), "Unknown contract type.");
        }

        if (!Enum.IsDefined(RenewalType))
        {
            errors.Add(nameof(RenewalType), "Unknown renewal type.");
        }

        // CT-02: 0.00–10,000,000.00, two decimal places, > 0 unless NDA.
        if (Value is < 0 or > ValueMax)
        {
            errors.Add(nameof(Value), "Value must be between 0.00 and 10,000,000.00.");
        }
        else if (decimal.Round(Value, 2) != Value)
        {
            errors.Add(nameof(Value), "Value can have at most 2 decimal places.");
        }
        else if (Value == 0 && ContractType != ContractType.NDA)
        {
            errors.Add(nameof(Value), "Value must be greater than 0 unless the contract is an NDA.");
        }

        // CT-03: EndDate after StartDate, term at most 10 years.
        if (EndDate <= StartDate)
        {
            errors.Add(nameof(EndDate), "End date must be after the start date.");
        }
        else if (EndDate > StartDate.AddYears(MaxTermYears))
        {
            errors.Add(nameof(EndDate), $"The contract term can be at most {MaxTermYears} years.");
        }

        if (RenewalNoticeDays is < 0 or > RenewalNoticeMax)
        {
            errors.Add(nameof(RenewalNoticeDays), $"Renewal notice must be 0–{RenewalNoticeMax} days.");
        }

        errors.ThrowIfAny();
    }
}
