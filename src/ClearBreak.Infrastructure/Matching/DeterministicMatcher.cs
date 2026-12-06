using ClearBreak.Core.Domain;
using ClearBreak.Core.Investigation;

namespace ClearBreak.Infrastructure.Matching;

public sealed class DeterministicMatcher : IBreakMatcher
{
    public const string Version = "deterministic-exact-key-1.0.0";

    public MatchResult Match(BreakFacts facts)
    {
        var failed = new List<string>();
        if (string.IsNullOrWhiteSpace(facts.AccountFund) ||
            string.IsNullOrWhiteSpace(facts.AccountCustodian) ||
            facts.AccountsDiffer)
        {
            failed.Add("account");
        }

        if (!string.Equals(facts.Isin ?? "", facts.IsinCustodian ?? "", StringComparison.Ordinal))
        {
            failed.Add("isin");
        }

        if (facts.CurrenciesDiffer)
        {
            failed.Add("currency");
        }

        if (facts.TradeDateFund != facts.TradeDateCustodian)
        {
            failed.Add("tradeDate");
        }

        if (facts.ValueDateFund != facts.ValueDateCustodian)
        {
            failed.Add("valueDate");
        }

        if (Math.Abs(facts.QuantityFund - facts.QuantityCustodian) > MatchTolerances.Quantity)
        {
            failed.Add("quantity");
        }

        if (Math.Abs(facts.PriceFund - facts.PriceCustodian) > MatchTolerances.Price)
        {
            failed.Add("price");
        }

        if (facts.AmountDelta > MatchTolerances.Amount)
        {
            failed.Add("amount");
        }

        if (failed.Count == 0)
        {
            return new MatchResult
            {
                IsExactMatch = true,
                FailedKeys = [],
                Reason =
                    "Exact key match on account, ISIN, currency, trade date, value date, quantity, price and amount within 0.05."
            };
        }

        return new MatchResult
        {
            IsExactMatch = false,
            FailedKeys = failed,
            Reason = "Left open. Keys do not agree: " + string.Join(", ", failed) + "."
        };
    }
}
