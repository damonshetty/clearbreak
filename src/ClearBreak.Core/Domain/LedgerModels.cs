namespace ClearBreak.Core.Domain;

public sealed class Fund
{
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public string ShortName { get; set; } = "";
    public string BaseCurrency { get; set; } = "";
    public string Domicile { get; set; } = "";
}

public sealed class LedgerRow
{
    public string Id { get; set; } = "";
    public string FundCode { get; set; } = "";
    public DateOnly BookDate { get; set; }
    public BookSource Source { get; set; }
    public LineType LineType { get; set; }
    public string Account { get; set; } = "";
    public string? Isin { get; set; }
    public string? InstrumentName { get; set; }
    public string Currency { get; set; } = "";
    public DateOnly? TradeDate { get; set; }
    public DateOnly? ValueDate { get; set; }
    public decimal Quantity { get; set; }
    public decimal Price { get; set; }
    public decimal Amount { get; set; }
    public string Narrative { get; set; } = "";
    public string? RelatedBreakId { get; set; }
}

public sealed class CorporateAction
{
    public string Id { get; set; } = "";
    public string FundCode { get; set; } = "";
    public string Isin { get; set; } = "";
    public string InstrumentName { get; set; } = "";
    public CorporateActionType ActionType { get; set; }
    public DateOnly ExDate { get; set; }
    public DateOnly PayDate { get; set; }
    public decimal RatePerShare { get; set; }
    public decimal Shares { get; set; }
    public decimal ExpectedCash { get; set; }
    public string Currency { get; set; } = "";
    public string Narrative { get; set; } = "";
}

public sealed class RunbookParagraph
{
    public string Id { get; set; } = "";
    public string Title { get; set; } = "";
    public string Body { get; set; } = "";
}
