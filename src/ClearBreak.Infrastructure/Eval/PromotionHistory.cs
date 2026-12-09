using System.Text.Json;
using ClearBreak.Infrastructure.Investigation;
using ClearBreak.Infrastructure.Versioning;

namespace ClearBreak.Infrastructure.Eval;

public static class PromotionHistory
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    public static PromotionHistoryView Read()
    {
        var config = VersionedAssets.ScorerConfig();
        var decisions = LoadDecisions().Select(decision => ToView(decision, LoadScores())).ToList();
        return new PromotionHistoryView
        {
            Rule = PromotionRule.Text,
            Versions =
            [
                new VersionPin
                {
                    Kind = "Prompt",
                    Name = VersionedAssets.PromptVersion,
                    Sha256 = VersionedAssets.PromptSha256(),
                    Note = "SHA-256 of the investigator prompt text."
                },
                new VersionPin
                {
                    Kind = "Scorer",
                    Name = config.ModelVersion,
                    Sha256 = VersionedAssets.Sha256(VersionedAssets.Read(VersionedAssets.ScorerResource)),
                    Note = "SHA-256 of eval/models/scorer.v1.json."
                },
                new VersionPin
                {
                    Kind = "Template",
                    Name = ExtractiveInvestigator.ImplementationVersion,
                    Sha256 = "",
                    Note = "Desk default. There is no separate model file to hash."
                },
                new VersionPin
                {
                    Kind = "Challenger",
                    Name = UngroundedScript.Version,
                    Sha256 = VersionedAssets.Sha256(UngroundedScript.Response),
                    Note = "SHA-256 of the fixed completion. This challenger is not promoted."
                },
                new VersionPin
                {
                    Kind = "Hosted investigator",
                    Name = ChatInvestigator.ImplementationVersion,
                    Sha256 = VersionedAssets.PromptSha256(),
                    Note = "Same prompt as the template. A hosted call still has to pass the guard, the cost cap, and a person's sign-off."
                }
            ],
            Decisions = decisions
        };
    }

    private static PromotionDecisionView ToView(PromotionDecisionRecord decision, IReadOnlyList<ProviderScore> scores)
    {
        var row = scores.FirstOrDefault(score => score.Key == decision.ScorecardKey);
        var ran = row is not null && row.Status == "ran";
        var beats = row?.BeatsTemplate == true;
        var outcome = decision.Baseline
            ? PromotionRule.Outcome(true, true, true, decision.SignedOff)
            : PromotionRule.Outcome(false, ran, beats, decision.SignedOff);
        return new PromotionDecisionView
        {
            Id = decision.Id,
            RecordedAt = decision.RecordedAt,
            Subject = decision.Subject,
            PromptVersion = decision.PromptVersion,
            Reviewer = decision.Reviewer,
            SignedOff = decision.SignedOff,
            Baseline = decision.Baseline,
            Note = decision.Note,
            Outcome = outcome,
            Score = row
        };
    }

    private static IReadOnlyList<PromotionDecisionRecord> LoadDecisions()
    {
        using var stream = typeof(PromotionHistory).Assembly.GetManifestResourceStream("promotion-history.json")
            ?? throw new InvalidOperationException("promotion-history.json was not embedded.");
        var document = JsonSerializer.Deserialize<PromotionFile>(stream, JsonOptions)
            ?? throw new InvalidOperationException("promotion-history.json could not be read.");
        return document.Decisions;
    }

    private static IReadOnlyList<ProviderScore> LoadScores()
    {
        var path = EvalPaths.FindEvalSummaryFile();
        if (path is null)
        {
            return [];
        }

        try
        {
            using var document = JsonDocument.Parse(File.ReadAllText(path));
            if (!document.RootElement.TryGetProperty("scorecard", out var scorecard) ||
                !scorecard.TryGetProperty("providers", out var providers))
            {
                return [];
            }

            return JsonSerializer.Deserialize<List<ProviderScore>>(providers.GetRawText(), JsonOptions) ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    private sealed class PromotionFile
    {
        public List<PromotionDecisionRecord> Decisions { get; set; } = [];
    }
}

public sealed class PromotionDecisionRecord
{
    public string Id { get; set; } = "";
    public string ScorecardKey { get; set; } = "";
    public DateTimeOffset RecordedAt { get; set; }
    public string Subject { get; set; } = "";
    public string PromptVersion { get; set; } = "";
    public string Reviewer { get; set; } = "";
    public bool SignedOff { get; set; }
    public bool Baseline { get; set; }
    public string Note { get; set; } = "";
}

public sealed class PromotionHistoryView
{
    public string Title { get; init; } = "Version and promotion history";
    public string Rule { get; init; } = "";
    public IReadOnlyList<VersionPin> Versions { get; init; } = [];
    public IReadOnlyList<PromotionDecisionView> Decisions { get; init; } = [];
}

public sealed class VersionPin
{
    public string Kind { get; init; } = "";
    public string Name { get; init; } = "";
    public string Sha256 { get; init; } = "";
    public string Note { get; init; } = "";
}

public sealed class PromotionDecisionView
{
    public string Id { get; init; } = "";
    public DateTimeOffset RecordedAt { get; init; }
    public string Subject { get; init; } = "";
    public string PromptVersion { get; init; } = "";
    public string Reviewer { get; init; } = "";
    public bool SignedOff { get; init; }
    public bool Baseline { get; init; }
    public string Note { get; init; } = "";
    public string Outcome { get; init; } = "not promoted";
    public ProviderScore? Score { get; init; }
}
