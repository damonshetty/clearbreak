namespace ClearBreak.Core.Domain;

public sealed class GovernanceEntry
{
    public long Id { get; set; }
    public string BreakId { get; set; } = "";
    public DateTimeOffset RecordedAt { get; set; }
    public string Reviewer { get; set; } = "";
    public DecisionKind Decision { get; set; }
    public string Note { get; set; } = "";
    public string ModelVersion { get; set; } = "";
    public string PromptVersion { get; set; } = "";
    public string EvidenceIds { get; set; } = "";
    public RecommendedAction RecommendedAction { get; set; }
    public double Confidence { get; set; }
    public string InvestigatorProvider { get; set; } = "";
}

public static class DecisionValidator
{
    private static readonly System.Text.RegularExpressions.Regex ReviewerPattern =
        new(@"^[A-Za-z][A-Za-z '\-]{1,79}$", System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    public static IReadOnlyDictionary<string, string[]> Validate(string? reviewer, string? decision, string? note)
    {
        var errors = new Dictionary<string, string[]>(StringComparer.Ordinal);

        var reviewerText = reviewer?.Trim() ?? "";
        if (reviewerText.Length < 2 || reviewerText.Length > 80 || !ReviewerPattern.IsMatch(reviewerText))
        {
            errors["reviewer"] =
            [
                "Reviewer must be 2 to 80 characters and use letters, spaces, apostrophes or hyphens."
            ];
        }

        if (!Enum.TryParse<DecisionKind>(decision, ignoreCase: true, out var parsed) || !Enum.IsDefined(parsed))
        {
            errors["decision"] = ["Decision must be Approve, Reject or Return."];
        }

        var noteText = note?.Trim() ?? "";
        if (noteText.Length < 3 || noteText.Length > 1000)
        {
            errors["note"] = ["A note between 3 and 1000 characters is required."];
        }
        else if (noteText.Any(static c => char.IsControl(c) && c is not '\n' and not '\r' and not '\t'))
        {
            errors["note"] = ["The note contains unsupported control characters."];
        }

        return errors;
    }
}

public static class Ageing
{
    public static string Format(DateTimeOffset openedAt, DateTimeOffset asOf)
    {
        var elapsed = asOf - openedAt;
        if (elapsed < TimeSpan.Zero)
        {
            elapsed = TimeSpan.Zero;
        }

        if (elapsed.TotalHours < 24)
        {
            return $"{(int)elapsed.TotalHours}h {elapsed.Minutes}m";
        }

        return $"{(int)elapsed.TotalDays}d {elapsed.Hours}h";
    }
}

public static class ActionLabels
{
    public static string For(RecommendedAction action) => action switch
    {
        RecommendedAction.AutoMatch => "Auto-match",
        RecommendedAction.TimingDifference => "Mark as timing difference",
        RecommendedAction.RaiseQuery => "Raise a query",
        RecommendedAction.LeaveOpen => "Leave open",
        RecommendedAction.PostCashAndRerun => "Post the cash and re-run",
        _ => action.ToString()
    };

    public static RecommendedAction ForCause(BreakCause cause) => cause switch
    {
        BreakCause.ExactKeyMatch => RecommendedAction.AutoMatch,
        BreakCause.PriceMismatch => RecommendedAction.RaiseQuery,
        BreakCause.MissedDividendCash => RecommendedAction.PostCashAndRerun,
        BreakCause.FxTiming => RecommendedAction.TimingDifference,
        BreakCause.StaleSsi => RecommendedAction.RaiseQuery,
        BreakCause.UnmatchedTrade => RecommendedAction.RaiseQuery,
        BreakCause.UnitsVsNavResidual => RecommendedAction.LeaveOpen,
        _ => RecommendedAction.LeaveOpen
    };
}
