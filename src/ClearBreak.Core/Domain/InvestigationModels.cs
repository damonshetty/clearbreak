namespace ClearBreak.Core.Domain;

public sealed class MatchResult
{
    public bool IsExactMatch { get; init; }
    public string Reason { get; init; } = "";
    public IReadOnlyList<string> FailedKeys { get; init; } = [];
}

public sealed class ScoreResult
{
    public string PredictedCause { get; init; } = "";
    public double Confidence { get; init; }
    public RecommendedAction SuggestedAction { get; init; }
}

public sealed record Citation(string EvidenceId, string Excerpt);

public sealed record NarrativeResult
{
    public required RecommendedAction Action { get; init; }
    public required double Confidence { get; init; }
    public required string Reason { get; init; }
    public required IReadOnlyList<Citation> Citations { get; init; }
    public required bool Refused { get; init; }
    public string? RefusalReason { get; init; }

    public static NarrativeResult Refuse(string reason) => new()
    {
        Action = RecommendedAction.LeaveOpen,
        Confidence = 0,
        Reason = reason,
        Citations = [],
        Refused = true,
        RefusalReason = reason
    };
}

public sealed class InvestigatorOutcome
{
    public required NarrativeResult Narrative { get; init; }
    public required int CitationViolationsBeforeGuard { get; init; }
}

public sealed class RetrievalBundle
{
    public IReadOnlyList<LedgerRow> Ledger { get; init; } = [];
    public IReadOnlyList<CorporateAction> Diary { get; init; } = [];
    public IReadOnlyList<RunbookParagraph> Runbook { get; init; } = [];
    public IReadOnlySet<string> Ids { get; init; } = new HashSet<string>(StringComparer.Ordinal);

    public static RetrievalBundle Create(
        IReadOnlyList<LedgerRow> ledger,
        IReadOnlyList<CorporateAction> diary,
        IReadOnlyList<RunbookParagraph> runbook)
    {
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var row in ledger)
        {
            ids.Add(row.Id);
        }

        foreach (var entry in diary)
        {
            ids.Add(entry.Id);
        }

        foreach (var paragraph in runbook)
        {
            ids.Add(paragraph.Id);
        }

        return new RetrievalBundle
        {
            Ledger = ledger,
            Diary = diary,
            Runbook = runbook,
            Ids = ids
        };
    }
}

public sealed class StoredInvestigation
{
    public string BreakId { get; set; } = "";
    public string Provider { get; set; } = "";
    public string ModelVersion { get; set; } = "";
    public string PromptVersion { get; set; } = "";
    public string PromptSha256 { get; set; } = "";
    public RecommendedAction RecommendedAction { get; set; }
    public double Confidence { get; set; }
    public string Reason { get; set; } = "";
    public bool Refused { get; set; }
    public string? RefusalReason { get; set; }
    public string CitationsJson { get; set; } = "[]";
    public string RetrievedIds { get; set; } = "";
    public int CitationViolationsBeforeGuard { get; set; }
    public bool MatcherExact { get; set; }
    public string MatcherReason { get; set; } = "";
    public string ScorerCause { get; set; } = "";
    public double ScorerConfidence { get; set; }
    public RecommendedAction ScorerAction { get; set; }
    public double LatencyMs { get; set; }
    public DateTimeOffset InvestigatedAt { get; set; }
}
