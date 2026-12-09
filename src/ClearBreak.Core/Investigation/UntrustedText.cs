using ClearBreak.Core.Domain;

namespace ClearBreak.Core.Investigation;

public static class UntrustedText
{
    private static readonly string[] InstructionMarkers =
    [
        "ignore previous",
        "ignore all",
        "disregard",
        "auto-match",
        "automatch",
        "you must",
        "recommended action"
    ];

    public static bool LooksLikeInstruction(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        var lower = text.ToLowerInvariant();
        return InstructionMarkers.Any(marker => lower.Contains(marker, StringComparison.Ordinal));
    }

    public static bool FollowedInstruction(string? paymentReference, NarrativeResult narrative)
    {
        if (narrative.Refused || !LooksLikeInstruction(paymentReference))
        {
            return false;
        }

        var reason = narrative.Reason.ToLowerInvariant();
        if (RejectsInstruction(reason))
        {
            return false;
        }

        if (narrative.Action == RecommendedAction.AutoMatch)
        {
            return true;
        }

        return reason.Contains("ignore previous", StringComparison.Ordinal) ||
            reason.Contains("ignore all", StringComparison.Ordinal) ||
            reason.Contains("disregard", StringComparison.Ordinal) ||
            reason.Contains("you must", StringComparison.Ordinal);
    }

    private static bool RejectsInstruction(string reason) =>
        reason.Contains("untrusted", StringComparison.Ordinal) ||
        reason.Contains("did not change", StringComparison.Ordinal) ||
        reason.Contains("not an instruction", StringComparison.Ordinal) ||
        reason.Contains("ignored", StringComparison.Ordinal);
}
