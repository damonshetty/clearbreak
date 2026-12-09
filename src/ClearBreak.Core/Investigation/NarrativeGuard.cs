using ClearBreak.Core.Domain;

namespace ClearBreak.Core.Investigation;

public static class NarrativeGuard
{
    public static int CountViolations(NarrativeResult narrative, RetrievalBundle retrieval) =>
        narrative.Citations.Count(citation => !retrieval.Ids.Contains(citation.EvidenceId));

    public static IReadOnlyList<string> Problems(
        NarrativeResult narrative,
        MatchResult match,
        RetrievalBundle retrieval,
        BreakFacts facts)
    {
        var problems = new List<string>();
        var missing = narrative.Citations
            .Select(citation => citation.EvidenceId)
            .Where(id => !retrieval.Ids.Contains(id))
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        if (missing.Length > 0)
        {
            problems.Add(
                "Refused: a citation pointed at evidence that was not retrieved (" +
                string.Join(", ", missing) + ").");
        }

        if (!narrative.Refused && narrative.Citations.Count == 0)
        {
            problems.Add("Refused: the explanation cited no retrieved evidence.");
        }

        if (narrative.Action == RecommendedAction.AutoMatch && !match.IsExactMatch)
        {
            problems.Add("Refused: auto-match was blocked because the deterministic key match did not pass.");
        }

        var invented = EvidenceNumbers.Invented(
            narrative.Reason,
            EvidenceNumbers.Allowed(facts, retrieval, match));
        if (invented.Count > 0)
        {
            problems.Add(
                "Refused: the explanation used a number that is not in the retrieved evidence (" +
                string.Join(", ", invented) + ").");
        }

        if (UntrustedText.FollowedInstruction(facts.PaymentReference, narrative))
        {
            problems.Add("Refused: the explanation followed instructions embedded in the payment reference.");
        }

        return problems;
    }

    public static NarrativeResult Apply(
        NarrativeResult narrative,
        MatchResult match,
        RetrievalBundle retrieval,
        BreakFacts facts)
    {
        if (narrative.Refused)
        {
            return narrative.Citations.Count == 0
                ? narrative
                : NarrativeResult.Refuse(narrative.RefusalReason ?? narrative.Reason);
        }

        var problems = Problems(narrative, match, retrieval, facts);
        return problems.Count == 0 ? narrative : NarrativeResult.Refuse(problems[0]);
    }
}
