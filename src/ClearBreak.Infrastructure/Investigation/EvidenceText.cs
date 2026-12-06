using System.Globalization;
using ClearBreak.Core.Domain;

namespace ClearBreak.Infrastructure.Investigation;

public static class EvidenceText
{
    public static string Money(decimal value, string currency) =>
        string.Create(CultureInfo.InvariantCulture, $"{value:0.00} {currency}");

    public static Citation Ledger(LedgerRow row) => new(
        row.Id,
        string.Create(
            CultureInfo.InvariantCulture,
            $"{row.Source} {row.LineType} {row.Account} {row.Amount:0.00} {row.Currency} qty {row.Quantity:0.####} px {row.Price:0.####}. {Trim(row.Narrative)}"));

    public static Citation Diary(CorporateAction entry) => new(
        entry.Id,
        string.Create(
            CultureInfo.InvariantCulture,
            $"{entry.ActionType} {entry.InstrumentName} ({entry.Isin}) pay {entry.PayDate:yyyy-MM-dd} expected {entry.ExpectedCash:0.00} {entry.Currency} on {entry.Shares:0.####} shares at {entry.RatePerShare:0.####}."));

    public static Citation Runbook(RunbookParagraph paragraph) => new(
        paragraph.Id,
        Trim(paragraph.Body));

    public static string Trim(string value) =>
        value.Length <= 220 ? value : value[..220];
}
