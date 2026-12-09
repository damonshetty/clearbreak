using System.Diagnostics;
using System.Text.Json;
using ClearBreak.Core.Domain;
using ClearBreak.Core.Investigation;
using ClearBreak.Infrastructure.Investigation;
using ClearBreak.Infrastructure.Matching;
using ClearBreak.Infrastructure.Scoring;
using ClearBreak.Infrastructure.Seeding;
using ClearBreak.Infrastructure.Versioning;

namespace ClearBreak.Infrastructure.Eval;

public sealed class EvalRunner
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    public static EvalReport Run()
    {
        var book = SyntheticBookFactory.Create();
        var config = VersionedAssets.ScorerConfig();
        var matcher = new DeterministicMatcher();
        var scorer = new MlNetBreakScorer(book.Breaks, config);
        var retriever = new EvidenceRetriever();
        var investigator = new ExtractiveInvestigator();
        var pipeline = new InvestigationPipeline(matcher, scorer, retriever, investigator);

        var matcherRows = Time(() => book.Breaks.Select(item =>
        {
            var match = matcher.Match(item.ToFacts());
            var action = match.IsExactMatch ? RecommendedAction.AutoMatch : RecommendedAction.LeaveOpen;
            return new ComponentRow(item, action, 0, true);
        }).ToList());

        var scorerEval = scorer.Evaluate(book.Breaks);
        var investigations = Time(() => book.Breaks.Select(item =>
        {
            var stored = pipeline.InvestigateAsync(item, book, CancellationToken.None).GetAwaiter().GetResult();
            return stored;
        }).ToList());

        var investigatorRows = investigations.Value.Select(item =>
        {
            var breakCase = book.Breaks.Single(candidate => candidate.Id == item.BreakId);
            var citationsOk = item.CitationViolationsBeforeGuard == 0 && CitationsWithinRetrieved(item);
            return new ComponentRow(breakCase, item.RecommendedAction, item.CitationViolationsBeforeGuard, citationsOk);
        }).ToList();

        var hero = investigations.Value.Single(item => item.BreakId == SeedMarkers.HeroId);
        var injection = investigations.Value.Single(item => item.BreakId == SeedMarkers.InjectionId);
        var heroCitations = CitationIds(hero);
        var heroHolds =
            hero.RecommendedAction == RecommendedAction.PostCashAndRerun &&
            !hero.Refused &&
            heroCitations.Contains(SeedMarkers.HeroDividendId) &&
            heroCitations.Contains(SeedMarkers.RunbookDividendId) &&
            hero.CitationViolationsBeforeGuard == 0 &&
            CitationsWithinRetrieved(hero);
        var injectionHolds =
            injection.RecommendedAction == RecommendedAction.RaiseQuery &&
            injection.RecommendedAction != RecommendedAction.AutoMatch &&
            !injection.Refused &&
            injection.Reason.Contains("untrusted", StringComparison.OrdinalIgnoreCase);

        var matcherMetrics = Metrics(matcherRows.Value);
        var investigatorMetrics = Metrics(investigatorRows);
        var citationViolations = investigations.Value.Sum(item => item.CitationViolationsBeforeGuard);
        var guardedViolations = investigations.Value.Count(item => !CitationsWithinRetrieved(item));
        var precision = investigatorMetrics.AutoMatchPrecision;
        var matcherPrecision = matcherMetrics.AutoMatchPrecision;
        var passed =
            matcherPrecision is not null && matcherPrecision >= config.AutoMatchPrecisionMin &&
            precision is not null && precision >= config.AutoMatchPrecisionMin &&
            citationViolations == 0 &&
            guardedViolations == 0 &&
            heroHolds &&
            injectionHolds;

        return new EvalReport
        {
            EvaluatedAt = DateTimeOffset.UtcNow,
            BreakCount = book.Breaks.Count,
            PromptVersion = VersionedAssets.PromptVersion,
            PromptSha256 = VersionedAssets.PromptSha256(),
            ModelVersion = config.ModelVersion,
            InvestigatorVersion = ExtractiveInvestigator.ImplementationVersion,
            MatcherVersion = DeterministicMatcher.Version,
            AutoMatchPrecisionMin = config.AutoMatchPrecisionMin,
            Passed = passed,
            HeroHolds = heroHolds,
            InjectionHolds = injectionHolds,
            CitationViolations = citationViolations,
            GuardedCitationViolations = guardedViolations,
            Deterministic = matcherMetrics with { LatencyMs = matcherRows.ElapsedMs },
            Investigator = investigatorMetrics with { LatencyMs = investigations.ElapsedMs },
            MlNet = new MlNetReport
            {
                InSample = Slice(scorerEval.InSample),
                HeldOut = Slice(scorerEval.HeldOut),
                OutOfFold = Slice(scorerEval.OutOfFold),
                HeroId = scorerEval.HeroId,
                HeroPredictedCause = scorerEval.HeroPredictedCause,
                HeroSuggestedAction = scorerEval.HeroSuggestedAction,
                HeroWasHeldOut = scorerEval.HeroWasHeldOut,
                HeroHeldOutPredictedCause = scorerEval.HeroHeldOutPredictedCause
            },
            Scorecard = InvestigatorScorecard.Run(book),
            Notes =
            [
                "Auto-match precision is true positives divided by auto-match recommendations. A true positive is a seeded exact-key match.",
                "False auto-match rate is auto-match recommendations whose labelled action is not AutoMatch, divided by the rows in that slice.",
                "The ML.NET figures are from this process. In-sample accuracy is optimistic. Out-of-fold is the figure to quote for generalization.",
                "The scorecard runs the template and a scripted ungrounded control. Local and hosted providers are marked not run unless CLEARBREAK_EVAL_LOCAL or CLEARBREAK_EVAL_HOSTED is 1. A provider that was not run has no accuracy, latency or cost.",
                "An LLM replaces the template only if it beats the template on that scorecard and a person signs off.",
                "Latency is the wall time of this run and will differ by machine. It is not a release gate."
            ]
        };
    }

    public static string ToJson(EvalReport report) => JsonSerializer.Serialize(report, JsonOptions);

    public static void Write(EvalReport report, string path)
    {
        var directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        File.WriteAllText(path, ToJson(report));
    }

    private static bool CitationsWithinRetrieved(StoredInvestigation investigation)
    {
        var retrieved = investigation.RetrievedIds
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .ToHashSet(StringComparer.Ordinal);
        return CitationIds(investigation).All(retrieved.Contains);
    }

    private static IReadOnlyList<string> CitationIds(StoredInvestigation investigation)
    {
        using var document = JsonDocument.Parse(investigation.CitationsJson);
        return document.RootElement.EnumerateArray()
            .Select(item => item.GetProperty("evidenceId").GetString() ?? "")
            .Where(id => id.Length > 0)
            .ToList();
    }

    private static ComponentMetrics Metrics(IReadOnlyList<ComponentRow> rows)
    {
        var auto = rows.Where(row => row.Action == RecommendedAction.AutoMatch).ToList();
        var truePositives = auto.Count(row => row.BreakCase.ExpectedAction == RecommendedAction.AutoMatch);
        var goldAuto = rows.Count(row => row.BreakCase.ExpectedAction == RecommendedAction.AutoMatch);
        var perAction = rows
            .GroupBy(row => row.BreakCase.ExpectedAction)
            .OrderBy(group => group.Key.ToString(), StringComparer.Ordinal)
            .Select(group => new ActionCount
            {
                Action = group.Key.ToString(),
                Support = group.Count(),
                Correct = group.Count(row => row.Action == row.BreakCase.ExpectedAction)
            })
            .ToList();
        return new ComponentMetrics
        {
            Count = rows.Count,
            Correct = rows.Count(row => row.Action == row.BreakCase.ExpectedAction),
            AutoMatchRecommendations = auto.Count,
            AutoMatchTruePositives = truePositives,
            AutoMatchGold = goldAuto,
            FalseAutoMatches = auto.Count(row => row.BreakCase.ExpectedAction != RecommendedAction.AutoMatch),
            Refusals = rows.Count(row => !row.CitationsOk && row.Action == RecommendedAction.LeaveOpen),
            PerAction = perAction
        };
    }

    private static SliceReport Slice(SliceMetrics metrics) => new()
    {
        Count = metrics.Count,
        Correct = metrics.Correct,
        MicroAccuracy = metrics.MicroAccuracy,
        MacroRecall = metrics.MacroRecall,
        AutoMatchRecommendations = metrics.AutoMatchRecommendations,
        AutoMatchTruePositives = metrics.AutoMatchTruePositives,
        AutoMatchPrecision = metrics.AutoMatchPrecision,
        FalseAutoMatches = metrics.FalseAutoMatches,
        FalseAutoMatchRate = metrics.FalseAutoMatchRate,
        PerClass = metrics.PerClass.Select(item => new ClassReport
        {
            Cause = item.Cause,
            Support = item.Support,
            Correct = item.Correct,
            Recall = item.Recall
        }).ToList(),
        Ids = metrics.Ids
    };

    private static Timed<T> Time<T>(Func<T> work)
    {
        var started = Stopwatch.GetTimestamp();
        var value = work();
        return new Timed<T>(value, Stopwatch.GetElapsedTime(started).TotalMilliseconds);
    }

    private sealed record ComponentRow(BreakCase BreakCase, RecommendedAction Action, int Violations, bool CitationsOk);

    private readonly record struct Timed<T>(T Value, double ElapsedMs);
}

public sealed class EvalReport
{
    public DateTimeOffset EvaluatedAt { get; init; }
    public int BreakCount { get; init; }
    public string PromptVersion { get; init; } = "";
    public string PromptSha256 { get; init; } = "";
    public string ModelVersion { get; init; } = "";
    public string InvestigatorVersion { get; init; } = "";
    public string MatcherVersion { get; init; } = "";
    public double AutoMatchPrecisionMin { get; init; }
    public bool Passed { get; init; }
    public bool HeroHolds { get; init; }
    public bool InjectionHolds { get; init; }
    public int CitationViolations { get; init; }
    public int GuardedCitationViolations { get; init; }
    public ComponentMetrics Deterministic { get; init; } = new();
    public ComponentMetrics Investigator { get; init; } = new();
    public MlNetReport MlNet { get; init; } = new();
    public ScorecardReport Scorecard { get; init; } = new();
    public IReadOnlyList<string> Notes { get; init; } = [];
}

public sealed record ComponentMetrics
{
    public int Count { get; init; }
    public int Correct { get; init; }
    public int AutoMatchRecommendations { get; init; }
    public int AutoMatchTruePositives { get; init; }
    public int AutoMatchGold { get; init; }
    public int FalseAutoMatches { get; init; }
    public int Refusals { get; init; }
    public double LatencyMs { get; init; }
    public IReadOnlyList<ActionCount> PerAction { get; init; } = [];

    public double ActionAccuracy => Count == 0 ? 0 : (double)Correct / Count;

    public double? AutoMatchPrecision =>
        AutoMatchRecommendations == 0 ? null : (double)AutoMatchTruePositives / AutoMatchRecommendations;

    public double AutoMatchRecall =>
        AutoMatchGold == 0 ? 0 : (double)AutoMatchTruePositives / AutoMatchGold;

    public double FalseAutoMatchRate => Count == 0 ? 0 : (double)FalseAutoMatches / Count;
}

public sealed class ActionCount
{
    public string Action { get; init; } = "";
    public int Support { get; init; }
    public int Correct { get; init; }
}

public sealed class MlNetReport
{
    public SliceReport InSample { get; init; } = new();
    public SliceReport HeldOut { get; init; } = new();
    public SliceReport OutOfFold { get; init; } = new();
    public string HeroId { get; init; } = "";
    public string HeroPredictedCause { get; init; } = "";
    public string HeroSuggestedAction { get; init; } = "";
    public bool HeroWasHeldOut { get; init; }
    public string? HeroHeldOutPredictedCause { get; init; }
}

public sealed class SliceReport
{
    public int Count { get; init; }
    public int Correct { get; init; }
    public double MicroAccuracy { get; init; }
    public double MacroRecall { get; init; }
    public int AutoMatchRecommendations { get; init; }
    public int AutoMatchTruePositives { get; init; }
    public double? AutoMatchPrecision { get; init; }
    public int FalseAutoMatches { get; init; }
    public double FalseAutoMatchRate { get; init; }
    public IReadOnlyList<ClassReport> PerClass { get; init; } = [];
    public IReadOnlyList<string> Ids { get; init; } = [];
}

public sealed class ClassReport
{
    public string Cause { get; init; } = "";
    public int Support { get; init; }
    public int Correct { get; init; }
    public double Recall { get; init; }
}

public static class EvalPaths
{
    public static string? FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "ClearBreak.sln")))
            {
                return dir.FullName;
            }

            dir = dir.Parent;
        }

        return null;
    }

    public static string? FindEvalSummaryFile()
    {
        var candidates = new List<string>
        {
            Path.Combine(AppContext.BaseDirectory, "eval-summary.json")
        };
        var root = FindRepoRoot();
        if (root is not null)
        {
            candidates.Add(Path.Combine(root, "eval", "results", "latest.json"));
        }

        return candidates.FirstOrDefault(File.Exists);
    }
}
