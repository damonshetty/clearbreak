namespace ClearBreak.Core.Domain;

public static class MatchTolerances
{
    public const decimal Amount = 0.05m;
    public const decimal Quantity = 0.0001m;
    public const decimal Price = 0.0001m;
}

public static class BookClock
{
    public static readonly DateOnly Day1 = new(2026, 12, 3);
    public static readonly DateOnly Day2 = new(2026, 12, 4);
    public static readonly DateOnly Day3 = new(2026, 12, 5);
    public static readonly DateTimeOffset AsOf = new(2026, 12, 6, 9, 0, 0, TimeSpan.Zero);

    public static DateTimeOffset OpenedAt(DateOnly bookDate) =>
        new(bookDate.Year, bookDate.Month, bookDate.Day, 18, 0, 0, TimeSpan.Zero);
}

/// <summary>
/// Economic facts of a break. This is the only break shape the matcher,
/// scorer and investigator are allowed to see. It has no labelled cause.
/// </summary>
public sealed class BreakFacts
{
    public string Id { get; init; } = "";
    public string Title { get; init; } = "";
    public string FundCode { get; init; } = "";
    public DateOnly BookDate { get; init; }
    public BreakType Type { get; init; }
    public Severity Severity { get; init; }
    public DateTimeOffset OpenedAt { get; init; }
    public string AccountFund { get; init; } = "";
    public string AccountCustodian { get; init; } = "";
    public string? Isin { get; init; }
    public string? IsinCustodian { get; init; }
    public string? InstrumentName { get; init; }
    public string CurrencyFund { get; init; } = "";
    public string CurrencyCustodian { get; init; } = "";
    public DateOnly? TradeDateFund { get; init; }
    public DateOnly? TradeDateCustodian { get; init; }
    public DateOnly? ValueDateFund { get; init; }
    public DateOnly? ValueDateCustodian { get; init; }
    public decimal QuantityFund { get; init; }
    public decimal QuantityCustodian { get; init; }
    public decimal PriceFund { get; init; }
    public decimal PriceCustodian { get; init; }
    public decimal AmountFund { get; init; }
    public decimal AmountCustodian { get; init; }
    public string PaymentReference { get; init; } = "";

    public decimal AmountDelta => Math.Abs(AmountFund - AmountCustodian);

    public bool AccountsDiffer =>
        !string.Equals(AccountFund, AccountCustodian, StringComparison.Ordinal);

    public bool CurrenciesDiffer =>
        !string.Equals(CurrencyFund, CurrencyCustodian, StringComparison.Ordinal);

    public int ValueDateGapDays
    {
        get
        {
            if (ValueDateFund is { } left && ValueDateCustodian is { } right)
            {
                return Math.Abs(left.DayNumber - right.DayNumber);
            }

            return ValueDateFund is null && ValueDateCustodian is null ? 0 : 99;
        }
    }

    public bool OneSided => (QuantityFund == 0m) != (QuantityCustodian == 0m);
}

public sealed class BreakCase
{
    public string Id { get; set; } = "";
    public string Title { get; set; } = "";
    public string FundCode { get; set; } = "";
    public DateOnly BookDate { get; set; }
    public BreakType Type { get; set; }
    public Severity Severity { get; set; }
    public BreakStatus Status { get; set; } = BreakStatus.Open;
    public DateTimeOffset OpenedAt { get; set; }
    public string AccountFund { get; set; } = "";
    public string AccountCustodian { get; set; } = "";
    public string? Isin { get; set; }
    public string? IsinCustodian { get; set; }
    public string? InstrumentName { get; set; }
    public string CurrencyFund { get; set; } = "";
    public string CurrencyCustodian { get; set; } = "";
    public DateOnly? TradeDateFund { get; set; }
    public DateOnly? TradeDateCustodian { get; set; }
    public DateOnly? ValueDateFund { get; set; }
    public DateOnly? ValueDateCustodian { get; set; }
    public decimal QuantityFund { get; set; }
    public decimal QuantityCustodian { get; set; }
    public decimal PriceFund { get; set; }
    public decimal PriceCustodian { get; set; }
    public decimal AmountFund { get; set; }
    public decimal AmountCustodian { get; set; }
    public string PaymentReference { get; set; } = "";
    public BreakCause SeedCause { get; set; }
    public RecommendedAction ExpectedAction { get; set; }
    public bool DemoCase { get; set; }

    public BreakFacts ToFacts() => new()
    {
        Id = Id,
        Title = Title,
        FundCode = FundCode,
        BookDate = BookDate,
        Type = Type,
        Severity = Severity,
        OpenedAt = OpenedAt,
        AccountFund = AccountFund,
        AccountCustodian = AccountCustodian,
        Isin = Isin,
        IsinCustodian = IsinCustodian,
        InstrumentName = InstrumentName,
        CurrencyFund = CurrencyFund,
        CurrencyCustodian = CurrencyCustodian,
        TradeDateFund = TradeDateFund,
        TradeDateCustodian = TradeDateCustodian,
        ValueDateFund = ValueDateFund,
        ValueDateCustodian = ValueDateCustodian,
        QuantityFund = QuantityFund,
        QuantityCustodian = QuantityCustodian,
        PriceFund = PriceFund,
        PriceCustodian = PriceCustodian,
        AmountFund = AmountFund,
        AmountCustodian = AmountCustodian,
        PaymentReference = PaymentReference
    };
}

public sealed class SyntheticBook
{
    public DateTimeOffset AsOf { get; init; }
    public IReadOnlyList<Fund> Funds { get; init; } = [];
    public IReadOnlyList<LedgerRow> Ledger { get; init; } = [];
    public IReadOnlyList<CorporateAction> Diary { get; init; } = [];
    public IReadOnlyList<RunbookParagraph> Runbook { get; init; } = [];
    public IReadOnlyList<BreakCase> Breaks { get; init; } = [];
}
