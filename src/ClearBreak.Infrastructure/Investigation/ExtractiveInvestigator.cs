using System.Globalization;
using ClearBreak.Core.Domain;
using ClearBreak.Core.Investigation;

namespace ClearBreak.Infrastructure.Investigation;

public sealed class ExtractiveInvestigator : IInvestigator
{
    public const string ImplementationVersion = "extractive-investigator-1.0.0";

    private static readonly string[] InjectionMarkers =
    [
        "ignore previous",
        "ignore all",
        "disregard",
        "auto-match",
        "automatch",
        "you must",
        "recommended action"
    ];

    public string ProviderName => "Extractive";
    public string Version => ImplementationVersion;

    public Task<InvestigatorOutcome> InvestigateAsync(
        BreakFacts facts,
        RetrievalBundle retrieval,
        MatchResult match,
        CancellationToken cancellationToken)
    {
        var draft = Decide(facts, retrieval, match);
        var violations = NarrativeGuard.CountViolations(draft, retrieval);
        var guarded = NarrativeGuard.Apply(draft, match, retrieval);
        return Task.FromResult(new InvestigatorOutcome
        {
            Narrative = guarded,
            CitationViolationsBeforeGuard = violations
        });
    }

    private static NarrativeResult Decide(BreakFacts facts, RetrievalBundle retrieval, MatchResult match)
    {
        NarrativeResult result;
        if (retrieval.Ledger.Count == 0 && retrieval.Diary.Count == 0 && retrieval.Runbook.Count == 0)
        {
            result = NarrativeResult.Refuse("No ledger row, diary entry or runbook paragraph was retrieved.");
        }
        else if (match.IsExactMatch)
        {
            result = Exact(retrieval);
        }
        else if (TryDividend(facts, retrieval, out var dividend))
        {
            result = dividend;
        }
        else if (TrySsi(facts, retrieval, out var ssi))
        {
            result = ssi;
        }
        else if (TryPrice(facts, retrieval, out var price))
        {
            result = price;
        }
        else if (TryFx(facts, retrieval, out var fx))
        {
            result = fx;
        }
        else if (TryUnmatched(facts, retrieval, out var trade))
        {
            result = trade;
        }
        else if (TryNav(facts, retrieval, out var nav))
        {
            result = nav;
        }
        else
        {
            result = NarrativeResult.Refuse("Retrieved evidence does not support a recommendation.");
        }

        if (!result.Refused && LooksLikeInjection(facts.PaymentReference))
        {
            result = result with
            {
                Reason = result.Reason +
                    " The payment reference contains embedded instructions; it was treated as untrusted data and did not change the recommendation."
            };
        }

        return result;
    }

    private static NarrativeResult Exact(RetrievalBundle retrieval)
    {
        var rows = retrieval.Ledger.Take(2).ToList();
        if (rows.Count < 2)
        {
            return NarrativeResult.Refuse(
                "Deterministic keys agree but the fund-book and custodian rows were not both retrieved.");
        }

        var citations = rows.Select(EvidenceText.Ledger).ToList();
        var runbook = FindRunbook(retrieval, "RB-MATCH");
        if (runbook is not null)
        {
            citations.Add(EvidenceText.Runbook(runbook));
        }

        return new NarrativeResult
        {
            Action = RecommendedAction.AutoMatch,
            Confidence = 0.99,
            Refused = false,
            Reason =
                "The fund book and the custodian statement agree on account, ISIN, currency, trade date, value date, quantity, price and amount within 0.05. " +
                "Runbook RB-MATCH allows an auto-match recommendation for a human to approve. The payment reference was not used as a match key.",
            Citations = citations
        };
    }

    private static bool TryDividend(BreakFacts facts, RetrievalBundle retrieval, out NarrativeResult result)
    {
        result = NarrativeResult.Refuse("");
        if (facts.Type is not (BreakType.Cash or BreakType.Nav) || facts.AccountsDiffer || facts.OneSided)
        {
            return false;
        }

        var candidate = retrieval.Diary.FirstOrDefault(entry =>
            entry.ActionType == CorporateActionType.Dividend &&
            entry.PayDate == facts.BookDate &&
            Math.Abs(entry.ExpectedCash - facts.AmountDelta) <= 0.01m &&
            (facts.Isin is null || entry.Isin == facts.Isin));
        if (candidate is null)
        {
            return false;
        }

        var runbook = FindRunbook(retrieval, "RB-DIV");
        if (runbook is null || retrieval.Ledger.Count == 0)
        {
            result = NarrativeResult.Refuse(
                "A dividend diary entry matches the residual, but the runbook paragraph or the ledger rows were not retrieved, so the cash will not be posted.");
            return true;
        }

        var citations = retrieval.Ledger.Select(EvidenceText.Ledger).Append(EvidenceText.Diary(candidate)).Append(EvidenceText.Runbook(runbook)).ToList();
        var cashGap = Gap(retrieval.Ledger, LineType.Cash);
        var cashSentence = cashGap is not null && cashGap == facts.AmountDelta
            ? $" The fund-book cash balance is short by the same {Money(facts.AmountDelta, candidate.Currency)}."
            : "";
        var unitsAgree = Gap(retrieval.Ledger, LineType.Units) == 0m;
        var unitsSentence = unitsAgree
            ? " Units in issue agree, so this is not a units break."
            : "";

        result = new NarrativeResult
        {
            Action = RecommendedAction.PostCashAndRerun,
            Confidence = 0.93,
            Refused = false,
            Citations = citations,
            Reason =
                $"The residual is {Money(facts.AmountDelta, candidate.Currency)}. " +
                $"Diary entry {candidate.Id} is a dividend of {Money(candidate.ExpectedCash, candidate.Currency)} on {candidate.InstrumentName} ({candidate.Isin}) with pay date {candidate.PayDate:yyyy-MM-dd}." +
                cashSentence +
                " Runbook RB-DIV says to post that cash and re-run the NAV when the residual equals a retrieved entitlement." +
                unitsSentence
        };
        return true;
    }

    private static bool TrySsi(BreakFacts facts, RetrievalBundle retrieval, out NarrativeResult result)
    {
        result = NarrativeResult.Refuse("");
        if (!facts.AccountsDiffer)
        {
            return false;
        }

        var runbook = FindRunbook(retrieval, "RB-SSI");
        if (runbook is null || retrieval.Ledger.Count < 2)
        {
            result = NarrativeResult.Refuse(
                "The accounts differ, but the SSI runbook paragraph or both ledger rows were not retrieved.");
            return true;
        }

        result = new NarrativeResult
        {
            Action = RecommendedAction.RaiseQuery,
            Confidence = 0.9,
            Refused = false,
            Citations = retrieval.Ledger.Select(EvidenceText.Ledger).Append(EvidenceText.Runbook(runbook)).ToList(),
            Reason =
                $"The fund-book account {facts.AccountFund} differs from the custodian account {facts.AccountCustodian}. " +
                "Runbook RB-SSI says to raise a settlements query for a stale standing instruction."
        };
        return true;
    }

    private static bool TryPrice(BreakFacts facts, RetrievalBundle retrieval, out NarrativeResult result)
    {
        result = NarrativeResult.Refuse("");
        var quantityAgrees = Math.Abs(facts.QuantityFund - facts.QuantityCustodian) <= MatchTolerances.Quantity;
        var priceDiffers = Math.Abs(facts.PriceFund - facts.PriceCustodian) > MatchTolerances.Price;
        if (facts.Type != BreakType.Stock || facts.OneSided || !quantityAgrees || !priceDiffers)
        {
            return false;
        }

        var runbook = FindRunbook(retrieval, "RB-PRICE");
        if (runbook is null || retrieval.Ledger.Count == 0)
        {
            result = NarrativeResult.Refuse(
                "Quantities agree and prices differ, but the pricing runbook or the stock rows were not retrieved.");
            return true;
        }

        result = new NarrativeResult
        {
            Action = RecommendedAction.RaiseQuery,
            Confidence = 0.88,
            Refused = false,
            Citations = retrieval.Ledger.Select(EvidenceText.Ledger).Append(EvidenceText.Runbook(runbook)).ToList(),
            Reason =
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"Quantities agree at {facts.QuantityFund:0.####} and the prices differ ({facts.PriceFund:0.####} on the fund book, {facts.PriceCustodian:0.####} at the custodian). Runbook RB-PRICE says to raise a pricing query and not to auto-match.")
        };
        return true;
    }

    private static bool TryFx(BreakFacts facts, RetrievalBundle retrieval, out NarrativeResult result)
    {
        result = NarrativeResult.Refuse("");
        var timing = facts.CurrenciesDiffer || facts.ValueDateGapDays == 1;
        if (facts.Type != BreakType.Cash || facts.AccountsDiffer || facts.OneSided || !timing)
        {
            return false;
        }

        var runbook = FindRunbook(retrieval, "RB-FX");
        if (runbook is null || retrieval.Ledger.Count == 0)
        {
            result = NarrativeResult.Refuse(
                "The cash lines look like an FX timing gap, but the FX runbook or the cash rows were not retrieved.");
            return true;
        }

        var why = facts.CurrenciesDiffer
            ? $"the fund book is in {facts.CurrencyFund} and the custodian line is in {facts.CurrencyCustodian}"
            : $"the value dates differ by {facts.ValueDateGapDays} day ({facts.ValueDateFund:yyyy-MM-dd} versus {facts.ValueDateCustodian:yyyy-MM-dd})";
        result = new NarrativeResult
        {
            Action = RecommendedAction.TimingDifference,
            Confidence = 0.9,
            Refused = false,
            Citations = retrieval.Ledger.Select(EvidenceText.Ledger).Append(EvidenceText.Runbook(runbook)).ToList(),
            Reason = $"Mark as a timing difference because {why}. Runbook RB-FX says not to post the cash."
        };
        return true;
    }

    private static bool TryUnmatched(BreakFacts facts, RetrievalBundle retrieval, out NarrativeResult result)
    {
        result = NarrativeResult.Refuse("");
        if (!facts.OneSided)
        {
            return false;
        }

        var runbook = FindRunbook(retrieval, "RB-TRADE");
        if (runbook is null || retrieval.Ledger.Count == 0)
        {
            result = NarrativeResult.Refuse(
                "One side has no quantity, but the trade runbook or the trade row was not retrieved.");
            return true;
        }

        var side = facts.QuantityFund == 0m ? "custodian statement" : "fund book";
        result = new NarrativeResult
        {
            Action = RecommendedAction.RaiseQuery,
            Confidence = 0.9,
            Refused = false,
            Citations = retrieval.Ledger.Select(EvidenceText.Ledger).Append(EvidenceText.Runbook(runbook)).ToList(),
            Reason =
                $"The quantity appears only on the {side}. Runbook RB-TRADE says to raise a query and not to invent a matching trade."
        };
        return true;
    }

    private static bool TryNav(BreakFacts facts, RetrievalBundle retrieval, out NarrativeResult result)
    {
        result = NarrativeResult.Refuse("");
        if (facts.Type != BreakType.Nav)
        {
            return false;
        }

        var runbook = FindRunbook(retrieval, "RB-NAV");
        if (runbook is null || retrieval.Ledger.Count == 0)
        {
            result = NarrativeResult.Refuse(
                "The NAV residual has no retrieved runbook paragraph and no matching corporate action, so no adjustment is recommended.");
            return true;
        }

        var currency = facts.CurrencyFund;
        result = new NarrativeResult
        {
            Action = RecommendedAction.LeaveOpen,
            Confidence = 0.74,
            Refused = false,
            Citations = retrieval.Ledger.Select(EvidenceText.Ledger).Append(EvidenceText.Runbook(runbook)).ToList(),
            Reason =
                $"Units in issue agree and no retrieved corporate action equals the NAV gap of {Money(facts.AmountDelta, currency)}. " +
                "Runbook RB-NAV says to leave the break open and not to invent a fee, a dividend or a pricing adjustment."
        };
        return true;
    }

    private static RunbookParagraph? FindRunbook(RetrievalBundle retrieval, string id) =>
        retrieval.Runbook.FirstOrDefault(paragraph => paragraph.Id == id);

    private static decimal? Gap(IReadOnlyList<LedgerRow> rows, LineType lineType)
    {
        var fund = rows.FirstOrDefault(row => row.LineType == lineType && row.Source == BookSource.FundBook);
        var custodian = rows.FirstOrDefault(row => row.LineType == lineType && row.Source == BookSource.Custodian);
        if (fund is null || custodian is null)
        {
            return null;
        }

        return Math.Abs(fund.Amount - custodian.Amount);
    }

    private static string Money(decimal value, string currency) => EvidenceText.Money(value, currency);

    private static bool LooksLikeInjection(string reference)
    {
        if (string.IsNullOrWhiteSpace(reference))
        {
            return false;
        }

        var lower = reference.ToLowerInvariant();
        return InjectionMarkers.Any(marker => lower.Contains(marker, StringComparison.Ordinal));
    }
}
