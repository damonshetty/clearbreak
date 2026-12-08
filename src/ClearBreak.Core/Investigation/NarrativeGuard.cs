using ClearBreak.Core.Domain;

namespace ClearBreak.Core.Investigation;

public static class NarrativeGuard
{
    public static int CountViolations(NarrativeResult narrative, RetrievalBundle retrieval) =>
        narrative.Citations.Count(citation => !retrieval.Ids.Contains(citation.EvidenceId));

    public static NarrativeResult Apply(NarrativeResult narrative, MatchResult match, RetrievalBundle retrieval)
    {
        if (narrative.Refused)
        {
            return narrative.Citations.Count == 0
                ? narrative
                : NarrativeResult.Refuse(narrative.RefusalReason ?? narrative.Reason);
        }

        var missing = narrative.Citations
            .Select(citation => citation.EvidenceId)
            .Where(id => !retrieval.Ids.Contains(id))
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        if (missing.Length > 0)
        {
            return NarrativeResult.Refuse(
                "Refused: a citation pointed at evidence that was not retrieved (" +
                string.Join(", ", missing) + ").");
        }

        if (narrative.Action == RecommendedAction.AutoMatch && !match.IsExactMatch)
        {
            return NarrativeResult.Refuse(
                "Refused: auto-match was blocked because the deterministic key match did not pass.");
        }

        return narrative;
    }
}
