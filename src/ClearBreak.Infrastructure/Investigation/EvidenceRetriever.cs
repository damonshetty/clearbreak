using ClearBreak.Core.Domain;
using ClearBreak.Core.Investigation;

namespace ClearBreak.Infrastructure.Investigation;

public sealed class EvidenceRetriever : IEvidenceRetriever
{
    public RetrievalBundle Retrieve(
        BreakFacts facts,
        IReadOnlyList<LedgerRow> ledger,
        IReadOnlyList<CorporateAction> diary,
        IReadOnlyList<RunbookParagraph> runbook)
    {
        var rows = ledger
            .Where(row => row.RelatedBreakId == facts.Id)
            .OrderBy(row => row.Id, StringComparer.Ordinal)
            .ToList();

        var entries = diary
            .Where(entry => entry.FundCode == facts.FundCode)
            .Where(entry => Math.Abs(entry.PayDate.DayNumber - facts.BookDate.DayNumber) <= 2)
            .Where(entry => facts.Isin is null || entry.Isin == facts.Isin || facts.Type == BreakType.Nav)
            .OrderBy(entry => entry.Id, StringComparer.Ordinal)
            .ToList();

        var paragraphIds = new HashSet<string>(StringComparer.Ordinal) { "RB-UNTRUSTED" };
        if (IsExactShape(facts))
        {
            paragraphIds.Add("RB-MATCH");
        }

        if (facts.Type == BreakType.Stock)
        {
            paragraphIds.Add("RB-PRICE");
        }

        if (facts.Type is BreakType.Cash or BreakType.Nav)
        {
            paragraphIds.Add("RB-DIV");
        }

        if (facts.Type == BreakType.Nav)
        {
            paragraphIds.Add("RB-NAV");
        }

        if (facts.AccountsDiffer)
        {
            paragraphIds.Add("RB-SSI");
        }

        if (facts.CurrenciesDiffer || facts.ValueDateGapDays == 1)
        {
            paragraphIds.Add("RB-FX");
        }

        if (facts.OneSided)
        {
            paragraphIds.Add("RB-TRADE");
        }

        var paragraphs = runbook
            .Where(paragraph => paragraphIds.Contains(paragraph.Id))
            .OrderBy(paragraph => paragraph.Id, StringComparer.Ordinal)
            .ToList();

        return RetrievalBundle.Create(rows, entries, paragraphs);
    }

    private static bool IsExactShape(BreakFacts facts) =>
        !facts.AccountsDiffer &&
        string.Equals(facts.Isin ?? "", facts.IsinCustodian ?? "", StringComparison.Ordinal) &&
        !facts.CurrenciesDiffer &&
        facts.TradeDateFund == facts.TradeDateCustodian &&
        facts.ValueDateFund == facts.ValueDateCustodian &&
        !facts.OneSided &&
        Math.Abs(facts.QuantityFund - facts.QuantityCustodian) <= MatchTolerances.Quantity &&
        Math.Abs(facts.PriceFund - facts.PriceCustodian) <= MatchTolerances.Price &&
        facts.AmountDelta <= MatchTolerances.Amount;
}
