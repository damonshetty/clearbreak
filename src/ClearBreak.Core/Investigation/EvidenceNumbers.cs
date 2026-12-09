using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using ClearBreak.Core.Domain;

namespace ClearBreak.Core.Investigation;

public static class EvidenceNumbers
{
    private static readonly Regex Number = new(@"\d+(?:\.\d+)?", RegexOptions.CultureInvariant | RegexOptions.Compiled);

    public static HashSet<string> Allowed(BreakFacts facts, RetrievalBundle retrieval, MatchResult match)
    {
        var bag = new StringBuilder();
        Add(bag, facts.Id);
        Add(bag, facts.Title);
        Add(bag, facts.FundCode);
        Add(bag, facts.AccountFund);
        Add(bag, facts.AccountCustodian);
        Add(bag, facts.Isin);
        Add(bag, facts.IsinCustodian);
        Add(bag, facts.InstrumentName);
        Add(bag, facts.CurrencyFund);
        Add(bag, facts.CurrencyCustodian);
        Add(bag, facts.PaymentReference);
        Add(bag, match.Reason);
        AddDate(bag, facts.BookDate);
        AddDate(bag, facts.TradeDateFund);
        AddDate(bag, facts.TradeDateCustodian);
        AddDate(bag, facts.ValueDateFund);
        AddDate(bag, facts.ValueDateCustodian);
        AddDecimal(bag, facts.QuantityFund);
        AddDecimal(bag, facts.QuantityCustodian);
        AddDecimal(bag, facts.PriceFund);
        AddDecimal(bag, facts.PriceCustodian);
        AddDecimal(bag, facts.AmountFund);
        AddDecimal(bag, facts.AmountCustodian);
        AddDecimal(bag, facts.AmountDelta);
        Add(bag, facts.ValueDateGapDays.ToString(CultureInfo.InvariantCulture));
        AddDecimal(bag, MatchTolerances.Amount);
        AddDecimal(bag, MatchTolerances.Quantity);
        AddDecimal(bag, MatchTolerances.Price);

        foreach (var row in retrieval.Ledger)
        {
            Add(bag, row.Id);
            Add(bag, row.Account);
            Add(bag, row.Isin);
            Add(bag, row.Currency);
            Add(bag, row.Narrative);
            AddDecimal(bag, row.Amount);
            AddDecimal(bag, row.Quantity);
            AddDecimal(bag, row.Price);
            AddDate(bag, row.TradeDate);
            AddDate(bag, row.ValueDate);
        }

        foreach (var entry in retrieval.Diary)
        {
            Add(bag, entry.Id);
            Add(bag, entry.Isin);
            Add(bag, entry.InstrumentName);
            Add(bag, entry.Currency);
            Add(bag, entry.Narrative);
            AddDecimal(bag, entry.ExpectedCash);
            AddDecimal(bag, entry.Shares);
            AddDecimal(bag, entry.RatePerShare);
            AddDate(bag, entry.ExDate);
            AddDate(bag, entry.PayDate);
        }

        foreach (var paragraph in retrieval.Runbook)
        {
            Add(bag, paragraph.Id);
            Add(bag, paragraph.Title);
            Add(bag, paragraph.Body);
        }

        var allowed = new HashSet<string>(StringComparer.Ordinal);
        foreach (var token in Tokens(bag.ToString()))
        {
            allowed.Add(token);
        }

        return allowed;
    }

    public static IReadOnlyList<string> Invented(string? text, IReadOnlySet<string> allowed)
    {
        if (string.IsNullOrEmpty(text))
        {
            return [];
        }

        var found = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (Match match in Number.Matches(text))
        {
            var token = Normalize(match.Value);
            if (token.Length == 0 || allowed.Contains(token) || !seen.Add(token))
            {
                continue;
            }

            found.Add(match.Value);
        }

        return found;
    }

    private static IEnumerable<string> Tokens(string text)
    {
        foreach (Match match in Number.Matches(text))
        {
            var token = Normalize(match.Value);
            if (token.Length > 0)
            {
                yield return token;
            }
        }
    }

    private static string Normalize(string token)
    {
        if (!decimal.TryParse(token, NumberStyles.Number, CultureInfo.InvariantCulture, out var value))
        {
            return token;
        }

        return value.ToString("0.#############################", CultureInfo.InvariantCulture);
    }

    private static void Add(StringBuilder bag, string? value)
    {
        if (!string.IsNullOrEmpty(value))
        {
            bag.Append(' ').Append(value);
        }
    }

    private static void AddDecimal(StringBuilder bag, decimal value)
    {
        Add(bag, value.ToString("0.#############################", CultureInfo.InvariantCulture));
        Add(bag, value.ToString("0.00", CultureInfo.InvariantCulture));
        Add(bag, value.ToString("0.####", CultureInfo.InvariantCulture));
    }

    private static void AddDate(StringBuilder bag, DateOnly date) =>
        Add(bag, date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));

    private static void AddDate(StringBuilder bag, DateOnly? date)
    {
        if (date is { } value)
        {
            AddDate(bag, value);
        }
    }
}
