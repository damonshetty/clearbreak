using ClearBreak.Core.Domain;

namespace ClearBreak.Core.Investigation;

public interface IBreakMatcher
{
    MatchResult Match(BreakFacts facts);
}

public interface IEvidenceRetriever
{
    RetrievalBundle Retrieve(
        BreakFacts facts,
        IReadOnlyList<LedgerRow> ledger,
        IReadOnlyList<CorporateAction> diary,
        IReadOnlyList<RunbookParagraph> runbook);
}

public interface IInvestigator
{
    string ProviderName { get; }
    string Version { get; }

    Task<InvestigatorOutcome> InvestigateAsync(
        BreakFacts facts,
        RetrievalBundle retrieval,
        MatchResult match,
        CancellationToken cancellationToken);
}

public interface IBreakScorer
{
    string ModelVersion { get; }
    ScoreResult Score(BreakFacts facts);
}
