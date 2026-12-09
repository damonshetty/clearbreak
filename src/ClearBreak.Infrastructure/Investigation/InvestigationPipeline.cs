using System.Diagnostics;
using System.Text.Json;
using ClearBreak.Core.Domain;
using ClearBreak.Core.Investigation;
using ClearBreak.Infrastructure.Scoring;
using ClearBreak.Infrastructure.Versioning;

namespace ClearBreak.Infrastructure.Investigation;

public sealed class InvestigationPipeline
{
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    private readonly IBreakMatcher _matcher;
    private readonly IBreakScorer _scorer;
    private readonly IEvidenceRetriever _retriever;
    private readonly IInvestigator _investigator;

    public InvestigationPipeline(
        IBreakMatcher matcher,
        IBreakScorer scorer,
        IEvidenceRetriever retriever,
        IInvestigator investigator)
    {
        _matcher = matcher;
        _scorer = scorer;
        _retriever = retriever;
        _investigator = investigator;
    }

    public string ModelVersion => _scorer.ModelVersion + "+" + _investigator.Version;
    public string PromptVersion => VersionedAssets.PromptPin();
    public string PromptSha256 => VersionedAssets.PromptSha256();
    public string Provider => _investigator.ProviderName;

    public async Task<StoredInvestigation> InvestigateAsync(
        BreakCase breakCase,
        SyntheticBook book,
        CancellationToken cancellationToken)
    {
        var facts = breakCase.ToFacts();
        var started = Stopwatch.GetTimestamp();
        var match = _matcher.Match(facts);
        var score = _scorer.Score(facts);
        var retrieval = _retriever.Retrieve(facts, book.Ledger, book.Diary, book.Runbook);
        var outcome = await _investigator.InvestigateAsync(facts, retrieval, match, cancellationToken);
        var elapsed = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        var narrative = outcome.Narrative;
        var citations = narrative.Citations
            .Select(citation => new StoredCitation(citation.EvidenceId, citation.Excerpt))
            .ToList();

        var provider = outcome.FellBackToTemplate ? "Extractive" : _investigator.ProviderName;
        var modelVersion = outcome.FellBackToTemplate
            ? _scorer.ModelVersion + "+" + ExtractiveInvestigator.ImplementationVersion + "+fallback"
            : ModelVersion;
        return new StoredInvestigation
        {
            BreakId = breakCase.Id,
            Provider = provider,
            RequestedProvider = _investigator.ProviderName,
            ModelVersion = modelVersion,
            PromptVersion = PromptVersion,
            PromptSha256 = PromptSha256,
            RecommendedAction = narrative.Action,
            Confidence = narrative.Confidence,
            Reason = narrative.Reason,
            Refused = narrative.Refused,
            RefusalReason = narrative.RefusalReason,
            CitationsJson = JsonSerializer.Serialize(citations, JsonOptions),
            RetrievedIds = string.Join(",", retrieval.Ids.OrderBy(id => id, StringComparer.Ordinal)),
            CitationViolationsBeforeGuard = outcome.CitationViolationsBeforeGuard,
            MatcherExact = match.IsExactMatch,
            MatcherReason = match.Reason,
            ScorerCause = score.PredictedCause,
            ScorerConfidence = score.Confidence,
            ScorerAction = score.SuggestedAction,
            LatencyMs = elapsed,
            InvestigatedAt = DateTimeOffset.UtcNow,
            FellBackToTemplate = outcome.FellBackToTemplate,
            FallbackReason = outcome.FallbackReason,
            PromptTokens = outcome.PromptTokens,
            CompletionTokens = outcome.CompletionTokens,
            EstimatedCostUsd = outcome.EstimatedCostUsd,
            CostNote = outcome.CostNote
        };
    }
}

public sealed record StoredCitation(string EvidenceId, string Excerpt);
