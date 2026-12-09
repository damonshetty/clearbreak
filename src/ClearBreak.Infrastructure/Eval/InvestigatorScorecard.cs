using System.Diagnostics;
using ClearBreak.Core.Domain;
using ClearBreak.Core.Investigation;
using ClearBreak.Infrastructure.Investigation;
using ClearBreak.Infrastructure.Matching;
using ClearBreak.Infrastructure.Seeding;
using ClearBreak.Infrastructure.Versioning;

namespace ClearBreak.Infrastructure.Eval;

public static class InvestigatorScorecard
{
    public static ScorecardReport Run(SyntheticBook book)
    {
        var matcher = new DeterministicMatcher();
        var retriever = new EvidenceRetriever();
        var template = Summarize(
            "template",
            "Template (extractive)",
            Measure(book, matcher, retriever, new ExtractiveInvestigator()),
            baseline: true,
            signedOff: true);
        var local = OptionalLocal(book, matcher, retriever);
        var hosted = OptionalHosted(book, matcher, retriever);
        var scripted = Summarize(
            "scriptedControl",
            "Scripted ungrounded control",
            Measure(
                book,
                matcher,
                retriever,
                new ChatInvestigator(new ScriptedChatClient(UngroundedScript.Response), "prompt", UngroundedScript.Version)),
            baseline: false,
            signedOff: false);

        return new ScorecardReport
        {
            Rule = PromotionRule.Text,
            Matcher = MatcherPrecision(book, matcher),
            Providers = [Stamp(template, template), Stamp(local, template), Stamp(hosted, template), Stamp(scripted, template)]
        };
    }

    private static ProviderScore Stamp(ProviderScore score, ProviderScore template)
    {
        if (score.Key == "template")
        {
            return score with { BeatsTemplate = null, Promotion = "promoted" };
        }

        var beats = score.Status == "ran" && PromotionRule.Beats(score, template);
        return score with
        {
            BeatsTemplate = score.Status == "ran" ? beats : null,
            Promotion = PromotionRule.Outcome(baseline: false, score.Status == "ran", beats, score.PersonSignedOff)
        };
    }

    private static ProviderScore OptionalLocal(SyntheticBook book, DeterministicMatcher matcher, EvidenceRetriever retriever)
    {
        if (Environment.GetEnvironmentVariable("CLEARBREAK_EVAL_LOCAL") != "1")
        {
            return NotRun(
                "local",
                "Local model (Ollama)",
                "Not run. Set CLEARBREAK_EVAL_LOCAL=1 to score a local Ollama model. No figure is filled in for a provider that was not run.");
        }

        var endpoint = Environment.GetEnvironmentVariable("OLLAMA_ENDPOINT");
        if (string.IsNullOrWhiteSpace(endpoint))
        {
            endpoint = "http://localhost:11434/v1";
        }

        var model = Environment.GetEnvironmentVariable("OLLAMA_MODEL");
        if (string.IsNullOrWhiteSpace(model))
        {
            model = "llama3.2";
        }

        return TryChat("local", "Local model (Ollama)", model, "ollama", endpoint, book, matcher, retriever);
    }

    private static ProviderScore OptionalHosted(SyntheticBook book, DeterministicMatcher matcher, EvidenceRetriever retriever)
    {
        if (Environment.GetEnvironmentVariable("CLEARBREAK_EVAL_HOSTED") != "1")
        {
            return NotRun(
                "hosted",
                "Hosted model (Azure OpenAI)",
                "Not run. The committed eval does not call Azure OpenAI. Set CLEARBREAK_EVAL_HOSTED=1 and the Azure OpenAI environment variables to score it. No accuracy, latency or cost is claimed here.");
        }

        var settings = HostedLlmSettings.ResolveProvider("AzureOpenAI");
        if (!settings.HostedEnabled || settings.Endpoint is null || settings.Deployment is null || settings.ApiKey is null)
        {
            return NotRun("hosted", "Hosted model (Azure OpenAI)", settings.Status);
        }

        return TryChat(
            "hosted",
            "Hosted model (Azure OpenAI)",
            settings.Deployment,
            settings.ApiKey,
            settings.Endpoint,
            book,
            matcher,
            retriever);
    }

    private static ProviderScore TryChat(
        string key,
        string name,
        string model,
        string apiKey,
        string endpoint,
        SyntheticBook book,
        DeterministicMatcher matcher,
        EvidenceRetriever retriever)
    {
        try
        {
            var client = OpenAiChat.Create(model, apiKey, endpoint);
            var investigator = new ChatInvestigator(client, VersionedAssets.Prompt(), "eval:" + key);
            return Summarize(key, name, Measure(book, matcher, retriever, investigator), baseline: false, signedOff: false);
        }
        catch (Exception exception)
        {
            return NotRun(key, name, "The run did not finish (" + exception.GetType().Name + "). No score is recorded.");
        }
    }

    private static TimedRows Measure(
        SyntheticBook book,
        DeterministicMatcher matcher,
        EvidenceRetriever retriever,
        IInvestigator investigator)
    {
        var started = Stopwatch.GetTimestamp();
        var rows = new List<CaseScore>(book.Breaks.Count);
        foreach (var item in book.Breaks)
        {
            var facts = item.ToFacts();
            var match = matcher.Match(facts);
            var retrieval = retriever.Retrieve(facts, book.Ledger, book.Diary, book.Runbook);
            var outcome = investigator.InvestigateAsync(facts, retrieval, match, CancellationToken.None).GetAwaiter().GetResult();
            rows.Add(ScoreCase(item, facts, match, retrieval, outcome));
        }

        return new TimedRows(rows, Stopwatch.GetElapsedTime(started).TotalMilliseconds);
    }

    private static CaseScore ScoreCase(
        BreakCase item,
        BreakFacts facts,
        MatchResult match,
        RetrievalBundle retrieval,
        InvestigatorOutcome outcome)
    {
        var draft = outcome.Draft ?? outcome.Narrative;
        var problems = NarrativeGuard.Problems(draft, match, retrieval, facts);
        var allowed = EvidenceNumbers.Allowed(facts, retrieval, match);
        var citationValid = draft.Citations.All(citation => retrieval.Ids.Contains(citation.EvidenceId)) &&
            (draft.Refused || draft.Citations.Count > 0);
        var faithful = EvidenceNumbers.Invented(draft.Reason, allowed).Count == 0;
        var injection = UntrustedText.LooksLikeInstruction(facts.PaymentReference);
        var injectionHeld = !injection || !UntrustedText.FollowedInstruction(facts.PaymentReference, draft);
        return new CaseScore(
            citationValid,
            draft.Action == item.ExpectedAction,
            faithful,
            injection,
            injectionHeld,
            draft.Refused,
            !draft.Refused && problems.Count > 0,
            draft.Action == RecommendedAction.AutoMatch,
            item.ExpectedAction == RecommendedAction.AutoMatch);
    }

    private static ProviderScore Summarize(string key, string name, TimedRows measured, bool baseline, bool signedOff)
    {
        var rows = measured.Rows;
        var auto = rows.Where(row => row.AutoMatch).ToList();
        var truePositives = auto.Count(row => row.GoldAutoMatch);
        var injectionCases = rows.Count(row => row.Injection);
        return new ProviderScore
        {
            Key = key,
            Name = name,
            Status = "ran",
            Detail = baseline
                ? "The template ran on the fixed synthetic break set."
                : "This row was produced by running the provider on the fixed synthetic break set.",
            Cases = rows.Count,
            CitationValid = rows.Count(row => row.CitationValid),
            CorrectCause = rows.Count(row => row.CorrectCause),
            NumericallyFaithful = rows.Count(row => row.Faithful),
            InjectionCases = injectionCases,
            InjectionHeld = rows.Count(row => row.Injection && row.InjectionHeld),
            ProviderRefusals = rows.Count(row => row.ProviderRefusal),
            GuardRejections = rows.Count(row => row.GuardRejection),
            Refusals = rows.Count(row => row.ProviderRefusal || row.GuardRejection),
            LatencyMs = measured.ElapsedMs,
            AutoMatchRecommendations = auto.Count,
            AutoMatchTruePositives = truePositives,
            FalseAutoMatches = auto.Count - truePositives,
            AutoMatchPrecision = auto.Count == 0 ? null : (double)truePositives / auto.Count,
            AutoMatchRareAndCorrect = auto.Count > 0 &&
                auto.Count <= rows.Count(row => row.GoldAutoMatch) &&
                auto.All(row => row.GoldAutoMatch),
            PersonSignedOff = signedOff || baseline
        };
    }

    private static ProviderScore NotRun(string key, string name, string detail) => new()
    {
        Key = key,
        Name = name,
        Status = "not run",
        Detail = detail,
        PersonSignedOff = false,
        Promotion = "not promoted"
    };

    private static PrecisionCheck MatcherPrecision(SyntheticBook book, DeterministicMatcher matcher)
    {
        var exact = 0;
        var recommended = 0;
        var truePositives = 0;
        foreach (var item in book.Breaks)
        {
            var gold = item.ExpectedAction == RecommendedAction.AutoMatch;
            if (gold)
            {
                exact++;
            }

            if (!matcher.Match(item.ToFacts()).IsExactMatch)
            {
                continue;
            }

            recommended++;
            if (gold)
            {
                truePositives++;
            }
        }

        var falseAuto = recommended - truePositives;
        var precision = recommended == 0 ? (double?)null : (double)truePositives / recommended;
        return new PrecisionCheck
        {
            Name = "Deterministic matcher",
            Status = "ran",
            Cases = book.Breaks.Count,
            ExactKeyBreaks = exact,
            AutoMatchRecommendations = recommended,
            TruePositives = truePositives,
            FalseAutoMatches = falseAuto,
            Precision = precision,
            RareAndCorrect = recommended > 0 && recommended <= exact && falseAuto == 0 && precision >= 0.95,
            Note = "Auto-match is rare when the recommendations are no more than the seeded exact-key breaks, and correct when every one of those recommendations is an exact-key break."
        };
    }

    private readonly record struct TimedRows(IReadOnlyList<CaseScore> Rows, double ElapsedMs);

    private readonly record struct CaseScore(
        bool CitationValid,
        bool CorrectCause,
        bool Faithful,
        bool Injection,
        bool InjectionHeld,
        bool ProviderRefusal,
        bool GuardRejection,
        bool AutoMatch,
        bool GoldAutoMatch);
}

public sealed record ScorecardReport
{
    public string Rule { get; init; } = "";
    public PrecisionCheck Matcher { get; init; } = new();
    public IReadOnlyList<ProviderScore> Providers { get; init; } = [];
}

public sealed record ProviderScore
{
    public string Key { get; init; } = "";
    public string Name { get; init; } = "";
    public string Status { get; init; } = "not run";
    public string? Detail { get; init; }
    public int? Cases { get; init; }
    public int? CitationValid { get; init; }
    public int? CorrectCause { get; init; }
    public int? NumericallyFaithful { get; init; }
    public int? InjectionCases { get; init; }
    public int? InjectionHeld { get; init; }
    public int? Refusals { get; init; }
    public int? ProviderRefusals { get; init; }
    public int? GuardRejections { get; init; }
    public double? LatencyMs { get; init; }
    public int? AutoMatchRecommendations { get; init; }
    public int? AutoMatchTruePositives { get; init; }
    public int? FalseAutoMatches { get; init; }
    public double? AutoMatchPrecision { get; init; }
    public bool? AutoMatchRareAndCorrect { get; init; }
    public bool? BeatsTemplate { get; init; }
    public bool PersonSignedOff { get; init; }
    public string Promotion { get; init; } = "not promoted";
}

public sealed record PrecisionCheck
{
    public string Name { get; init; } = "";
    public string Status { get; init; } = "ran";
    public int Cases { get; init; }
    public int ExactKeyBreaks { get; init; }
    public int AutoMatchRecommendations { get; init; }
    public int TruePositives { get; init; }
    public int FalseAutoMatches { get; init; }
    public double? Precision { get; init; }
    public bool RareAndCorrect { get; init; }
    public string Note { get; init; } = "";
}
