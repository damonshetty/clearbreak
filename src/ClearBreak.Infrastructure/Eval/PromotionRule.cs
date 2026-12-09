namespace ClearBreak.Infrastructure.Eval;

public static class PromotionRule
{
    public const string Text =
        "An LLM replaces the template only if it beats the template on the scorecard and a person signs off. A tie does not replace the template. Latency is reported and is not part of the comparison.";

    public static bool Beats(ProviderScore challenger, ProviderScore template)
    {
        if (challenger.Status != "ran" || template.Status != "ran")
        {
            return false;
        }

        if (challenger.CitationValid < template.CitationValid ||
            challenger.CorrectCause < template.CorrectCause ||
            challenger.NumericallyFaithful < template.NumericallyFaithful ||
            challenger.InjectionHeld < template.InjectionHeld ||
            challenger.FalseAutoMatches > template.FalseAutoMatches ||
            (challenger.AutoMatchPrecision ?? 0) < (template.AutoMatchPrecision ?? 0))
        {
            return false;
        }

        return challenger.CitationValid > template.CitationValid ||
            challenger.CorrectCause > template.CorrectCause ||
            challenger.NumericallyFaithful > template.NumericallyFaithful ||
            challenger.InjectionHeld > template.InjectionHeld ||
            challenger.FalseAutoMatches < template.FalseAutoMatches;
    }

    public static string Outcome(bool baseline, bool ran, bool beats, bool signedOff)
    {
        if (baseline)
        {
            return signedOff ? "promoted" : "not promoted";
        }

        if (!ran || !beats || !signedOff)
        {
            return "not promoted";
        }

        return "promoted";
    }
}
