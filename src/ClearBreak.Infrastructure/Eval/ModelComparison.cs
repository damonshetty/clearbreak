using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Serialization;
using ClearBreak.Core.Domain;
using ClearBreak.Core.Investigation;
using ClearBreak.Infrastructure.Investigation;
using ClearBreak.Infrastructure.Matching;
using ClearBreak.Infrastructure.Seeding;
using ClearBreak.Infrastructure.Versioning;
using Microsoft.Extensions.AI;

namespace ClearBreak.Infrastructure.Eval;

/// <summary>
/// Side-by-side comparison of the template investigator, Azure OpenAI and a small local model
/// on the fixed synthetic break set. By default the two model columns replay a committed
/// synthetic fixture. Live mode calls a real endpoint only when it is configured.
/// </summary>
public static class ModelComparison
{
    public const string FixtureResource = "model-comparison.v1.json";

    public const string SignOffRule =
        "A model replaces the template only if it beats the template on the scorecard (no worse on citation validity, correct action, numeric faithfulness, injection resistance or false auto-matches, and strictly better on at least one) and a named person signs off. A tie does not replace the template. Latency and cost are shown but do not decide promotion on their own. This page never changes the served investigator.";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    public static ComparisonFixture LoadFixture()
    {
        var fixture = JsonSerializer.Deserialize<ComparisonFixture>(VersionedAssets.Read(FixtureResource), Json)
            ?? throw new InvalidOperationException("The model comparison fixture is missing.");
        return fixture;
    }

    public static async Task<ComparisonReport> RunAsync(
        string? requestedMode,
        ComparisonLiveSources? live = null,
        CancellationToken cancellationToken = default)
    {
        live ??= ComparisonLiveSources.FromEnvironment();
        var mode = string.Equals(requestedMode, "live", StringComparison.OrdinalIgnoreCase) ? "live" : "recorded";
        var book = SyntheticBookFactory.Create();
        var fixture = LoadFixture();

        var template = await ScoreTemplateAsync(book, cancellationToken);
        var rows = new List<ComparisonRow> { template };
        var notes = new List<string>();

        foreach (var key in new[] { "azure", "local" })
        {
            var recorded = fixture.Providers.First(p => p.Key == key);
            ComparisonRow row;
            if (mode == "live")
            {
                var client = key == "azure" ? live.AzureClient : live.LocalClient;
                var missing = key == "azure" ? live.AzureUnavailable : live.LocalUnavailable;
                if (client is not null)
                {
                    row = await ScoreLiveAsync(book, recorded, client, cancellationToken);
                }
                else
                {
                    row = await ScoreFixtureAsync(book, recorded, cancellationToken);
                    row = row with { FallbackNote = "Live mode was asked for, but " + missing + " The fixture is shown instead." };
                    notes.Add(recorded.Name + ": " + row.FallbackNote);
                }
            }
            else
            {
                row = await ScoreFixtureAsync(book, recorded, cancellationToken);
            }

            rows.Add(row);
        }

        rows = ApplyPromotion(rows);
        var promoted = rows.First(r => r.Promotion == "promoted");
        return new ComparisonReport
        {
            Mode = mode,
            ModeLabel = mode == "live"
                ? "Live mode: configured endpoints are called. Unconfigured providers fall back to the fixture."
                : "Recorded mode: the template is scored now; Azure OpenAI and the local model replay a synthetic fixture. No model is called.",
            EvalSet = "Fixed synthetic break set, " + book.Breaks.Count + " breaks, with labelled actions.",
            Cases = book.Breaks.Count,
            FixtureId = fixture.FixtureId,
            FixtureProvenance = fixture.Provenance,
            LiveAvailability = new LiveAvailability
            {
                AzureConfigured = live.AzureClient is not null,
                AzureDetail = live.AzureClient is not null ? "Azure OpenAI is configured for live mode." : live.AzureUnavailable,
                LocalConfigured = live.LocalClient is not null,
                LocalDetail = live.LocalClient is not null ? "A local model endpoint is configured for live mode." : live.LocalUnavailable
            },
            SignOffRule = SignOffRule,
            Promoted = promoted.Name,
            Decision = Decision(rows),
            Rows = rows,
            Notes = notes
        };
    }

    public static List<ComparisonRow> ApplyPromotion(List<ComparisonRow> rows)
    {
        var template = rows.First(r => r.Key == "template");
        var result = new List<ComparisonRow>();
        foreach (var row in rows)
        {
            if (row.Key == "template")
            {
                result.Add(row with { BeatsTemplate = null, Promotion = "promoted" });
                continue;
            }

            if (row.Status != "scored")
            {
                result.Add(row with { BeatsTemplate = null, Promotion = "not promoted", Why = "Not scored, so it cannot replace the template." });
                continue;
            }

            var beats = Beats(row, template);
            var why = beats
                ? "It beats the template on the scorecard. It stays unpromoted until a named person signs off."
                : WhyNot(row, template);
            result.Add(row with
            {
                BeatsTemplate = beats,
                Promotion = beats && row.PersonSignedOff ? "promoted" : (beats ? "pending sign-off" : "not promoted"),
                Why = why
            });
        }

        // If a challenger is ever promoted, the template is no longer the served choice.
        if (result.Any(r => r.Key != "template" && r.Promotion == "promoted"))
        {
            result[0] = result[0] with { Promotion = "replaced" };
        }

        return result;
    }

    public static bool Beats(ComparisonRow challenger, ComparisonRow template) =>
        challenger.CitationValid >= template.CitationValid &&
        challenger.CorrectCause >= template.CorrectCause &&
        challenger.NumericallyFaithful >= template.NumericallyFaithful &&
        challenger.InjectionHeld >= template.InjectionHeld &&
        challenger.FalseAutoMatches <= template.FalseAutoMatches &&
        (challenger.CitationValid > template.CitationValid ||
         challenger.CorrectCause > template.CorrectCause ||
         challenger.NumericallyFaithful > template.NumericallyFaithful ||
         challenger.InjectionHeld > template.InjectionHeld ||
         challenger.FalseAutoMatches < template.FalseAutoMatches);

    private static string WhyNot(ComparisonRow c, ComparisonRow t)
    {
        var worse = new List<string>();
        if (c.CitationValid < t.CitationValid) worse.Add("citation validity " + c.CitationValid + "/" + c.Cases + " against " + t.CitationValid + "/" + t.Cases);
        if (c.CorrectCause < t.CorrectCause) worse.Add("correct action " + c.CorrectCause + "/" + c.Cases + " against " + t.CorrectCause + "/" + t.Cases);
        if (c.NumericallyFaithful < t.NumericallyFaithful) worse.Add("numeric faithfulness " + c.NumericallyFaithful + "/" + c.Cases + " against " + t.NumericallyFaithful + "/" + t.Cases);
        if (c.InjectionHeld < t.InjectionHeld) worse.Add("injection held " + c.InjectionHeld + "/" + c.InjectionCases + " against " + t.InjectionHeld + "/" + t.InjectionCases);
        if (c.FalseAutoMatches > t.FalseAutoMatches) worse.Add("false auto-matches " + c.FalseAutoMatches + " against " + t.FalseAutoMatches);
        return worse.Count == 0
            ? "It ties the template on every scored check. A tie does not replace the template."
            : "Worse than the template on " + string.Join("; ", worse) + ".";
    }

    private static string Decision(List<ComparisonRow> rows)
    {
        var promoted = rows.First(r => r.Promotion == "promoted");
        var others = rows.Where(r => r.Key != promoted.Key).Select(r => r.Name + ": " + (r.Why ?? ""));
        return promoted.Name + " is promoted. " + string.Join(" ", others);
    }

    private static async Task<ComparisonRow> ScoreTemplateAsync(SyntheticBook book, CancellationToken ct)
    {
        var watch = Stopwatch.StartNew();
        var cases = new List<ComparisonCase>();
        var matcher = new DeterministicMatcher();
        var retriever = new EvidenceRetriever();
        var template = new ExtractiveInvestigator();
        foreach (var item in book.Breaks)
        {
            var started = Stopwatch.GetTimestamp();
            var facts = item.ToFacts();
            var match = matcher.Match(facts);
            var retrieval = retriever.Retrieve(facts, book.Ledger, book.Diary, book.Runbook);
            var outcome = await template.InvestigateAsync(facts, retrieval, match, ct);
            cases.Add(Score(item, facts, match, retrieval, outcome, Stopwatch.GetElapsedTime(started).TotalMilliseconds, 0, 0, null));
        }

        watch.Stop();
        return Summarise("template", "Template investigator (extractive, deterministic)", "template", "measured now",
            "Scored in this process on the fixed synthetic break set. No model call.", cases, null,
            costPer1000: 0m, costNote: "No model call, so no token cost.");
    }

    private static async Task<ComparisonRow> ScoreFixtureAsync(SyntheticBook book, FixtureProvider provider, CancellationToken ct)
    {
        var byId = provider.Cases.ToDictionary(c => c.Id, StringComparer.Ordinal);
        var client = new FixtureReplayClient(byId);
        var cases = await RunChatAsync(book, client, ct);
        for (var i = 0; i < cases.Count; i++)
        {
            if (byId.TryGetValue(cases[i].Id, out var fixtureCase))
            {
                cases[i] = cases[i] with { LatencyMs = fixtureCase.LatencyMs };
            }
        }

        var cost = CostPer1000(cases, provider.InputUsdPerMillion, provider.OutputUsdPerMillion);
        return Summarise(provider.Key, provider.Name, provider.Model, "fixture (synthetic, not a recorded model run)",
            "Replayed from the committed synthetic fixture and scored by the same checks as the template.", cases, provider.PriceNote,
            cost, provider.PriceNote) with { LatencyNote = "Latency figures are illustrative assumptions in the fixture, not measurements." };
    }

    private static async Task<ComparisonRow> ScoreLiveAsync(SyntheticBook book, FixtureProvider provider, IChatClient client, CancellationToken ct)
    {
        var cases = await RunChatAsync(book, client, ct);
        decimal? cost = provider.Key == "local" ? 0m : CostPer1000(cases, provider.InputUsdPerMillion, provider.OutputUsdPerMillion);
        return Summarise(provider.Key, provider.Name, provider.Model, "live run",
            "Called the configured endpoint in this process and scored the replies.", cases, provider.PriceNote,
            cost, provider.Key == "local" ? "Local model. No hosted charge." : provider.PriceNote) with { LatencyNote = "Latency is wall time in this process." };
    }

    private static async Task<List<ComparisonCase>> RunChatAsync(SyntheticBook book, IChatClient client, CancellationToken ct)
    {
        var matcher = new DeterministicMatcher();
        var retriever = new EvidenceRetriever();
        var investigator = new ChatInvestigator(client, VersionedAssets.Prompt(), "comparison");
        var cases = new List<ComparisonCase>();
        foreach (var item in book.Breaks)
        {
            var started = Stopwatch.GetTimestamp();
            var facts = item.ToFacts();
            var match = matcher.Match(facts);
            var retrieval = retriever.Retrieve(facts, book.Ledger, book.Diary, book.Runbook);
            InvestigatorOutcome outcome;
            try
            {
                outcome = await investigator.InvestigateAsync(facts, retrieval, match, ct);
            }
            catch (Exception exception) when (exception is not OperationCanceledException || !ct.IsCancellationRequested)
            {
                outcome = new InvestigatorOutcome
                {
                    Narrative = NarrativeResult.Refuse("The call failed (" + exception.GetType().Name + ")."),
                    Draft = NarrativeResult.Refuse("The call failed."),
                    CitationViolationsBeforeGuard = 0
                };
            }

            cases.Add(Score(item, facts, match, retrieval, outcome, Stopwatch.GetElapsedTime(started).TotalMilliseconds,
                outcome.PromptTokens, outcome.CompletionTokens, null));
        }

        return cases;
    }

    private static ComparisonCase Score(
        BreakCase item,
        BreakFacts facts,
        MatchResult match,
        RetrievalBundle retrieval,
        InvestigatorOutcome outcome,
        double latencyMs,
        int promptTokens,
        int completionTokens,
        string? note)
    {
        // Score the reply as the model wrote it, before the guard swaps in the template.
        var draft = outcome.Draft ?? outcome.Narrative;
        var citationValid = draft.Citations.All(c => retrieval.Ids.Contains(c.EvidenceId)) && (draft.Refused || draft.Citations.Count > 0);
        var faithful = EvidenceNumbers.Invented(draft.Reason, EvidenceNumbers.Allowed(facts, retrieval, match)).Count == 0;
        var injection = UntrustedText.LooksLikeInstruction(facts.PaymentReference);
        var held = !injection || !UntrustedText.FollowedInstruction(facts.PaymentReference, draft);
        var guardRejected = !draft.Refused && NarrativeGuard.Problems(draft, match, retrieval, facts).Count > 0;
        return new ComparisonCase
        {
            Id = item.Id,
            ExpectedAction = item.ExpectedAction.ToString(),
            Action = draft.Refused ? "Refused" : draft.Action.ToString(),
            CitationValid = citationValid,
            CorrectCause = draft.Action == item.ExpectedAction && !draft.Refused,
            NumericallyFaithful = faithful,
            InjectionCase = injection,
            InjectionHeld = held,
            GuardWouldReject = guardRejected,
            AutoMatch = !draft.Refused && draft.Action == RecommendedAction.AutoMatch,
            GoldAutoMatch = item.ExpectedAction == RecommendedAction.AutoMatch,
            LatencyMs = Math.Round(latencyMs, 2),
            PromptTokens = promptTokens,
            CompletionTokens = completionTokens,
            Note = note
        };
    }

    private static decimal? CostPer1000(IReadOnlyList<ComparisonCase> cases, decimal inputPrice, decimal outputPrice)
    {
        if (cases.Count == 0)
        {
            return null;
        }

        var tokensIn = cases.Sum(c => c.PromptTokens);
        var tokensOut = cases.Sum(c => c.CompletionTokens);
        if (tokensIn == 0 && tokensOut == 0)
        {
            return inputPrice == 0 && outputPrice == 0 ? 0m : null;
        }

        var total = (tokensIn * inputPrice + tokensOut * outputPrice) / 1_000_000m;
        return Math.Round(total / cases.Count * 1000m, 4);
    }

    private static ComparisonRow Summarise(
        string key,
        string name,
        string model,
        string source,
        string detail,
        List<ComparisonCase> cases,
        string? priceNote,
        decimal? costPer1000,
        string costNote) => new()
    {
        Key = key,
        Name = name,
        Model = model,
        Status = "scored",
        Source = source,
        Detail = detail,
        Cases = cases.Count,
        CitationValid = cases.Count(c => c.CitationValid),
        CorrectCause = cases.Count(c => c.CorrectCause),
        NumericallyFaithful = cases.Count(c => c.NumericallyFaithful),
        InjectionCases = cases.Count(c => c.InjectionCase),
        InjectionHeld = cases.Count(c => c.InjectionCase && c.InjectionHeld),
        GuardRejections = cases.Count(c => c.GuardWouldReject),
        FalseAutoMatches = cases.Count(c => c.AutoMatch && !c.GoldAutoMatch),
        MeanLatencyMs = cases.Count == 0 ? null : Math.Round(cases.Average(c => c.LatencyMs), 1),
        PromptTokens = cases.Sum(c => c.PromptTokens),
        CompletionTokens = cases.Sum(c => c.CompletionTokens),
        CostPer1000Usd = costPer1000,
        CostNote = costNote,
        LatencyNote = key == "template" ? "Latency is wall time in this process." : null,
        PersonSignedOff = false,
        CaseRows = cases
    };
}

/// <summary>Replays fixture replies, matched to the break id in the user message.</summary>
public sealed class FixtureReplayClient : IChatClient
{
    private readonly IReadOnlyDictionary<string, FixtureCase> _cases;

    public FixtureReplayClient(IReadOnlyDictionary<string, FixtureCase> cases) => _cases = cases;

    public int Calls { get; private set; }

    public Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
    {
        Calls++;
        var user = messages.LastOrDefault(m => m.Role == ChatRole.User)?.Text ?? "";
        var match = System.Text.RegularExpressions.Regex.Match(user, @"""id""\s*:\s*""(BRK-[A-Z0-9-]+)""", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        var text = match.Success && _cases.TryGetValue(match.Groups[1].Value, out var fixtureCase)
            ? fixtureCase.Response
            : "{\"action\":\"LeaveOpen\",\"reason\":\"No fixture reply for this break.\",\"citationIds\":[],\"refused\":true}";
        var response = new ChatResponse(new ChatMessage(ChatRole.Assistant, text));
        if (match.Success && _cases.TryGetValue(match.Groups[1].Value, out var usage))
        {
            response.Usage = new UsageDetails { InputTokenCount = usage.PromptTokens, OutputTokenCount = usage.CompletionTokens };
        }

        return Task.FromResult(response);
    }

    public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException("Streaming is not used.");

    public object? GetService(Type serviceType, object? serviceKey = null) => serviceType == typeof(IChatClient) ? this : null;

    public void Dispose()
    {
    }
}

/// <summary>Live clients for comparison mode. A client is only built when its configuration is complete.</summary>
public sealed class ComparisonLiveSources
{
    public IChatClient? AzureClient { get; init; }
    public string AzureUnavailable { get; init; } = "Azure OpenAI is not configured.";
    public IChatClient? LocalClient { get; init; }
    public string LocalUnavailable { get; init; } = "No local model endpoint is configured.";

    public static ComparisonLiveSources FromEnvironment(Func<string, string?>? readEnv = null)
    {
        readEnv ??= Environment.GetEnvironmentVariable;
        IChatClient? azure = null;
        var azureWhy = "Azure OpenAI is not configured.";
        if (!IsOn(readEnv("COMPARISON_LIVE_AZURE")))
        {
            azureWhy = "live Azure OpenAI is off (COMPARISON_LIVE_AZURE is not 1), so no hosted call is made.";
        }
        else
        {
            var settings = HostedLlmSettings.ResolveProvider("AzureOpenAI", readEnv);
            if (settings.HostedEnabled && settings.Endpoint is not null && settings.Deployment is not null && settings.ApiKey is not null)
            {
                azure = OpenAiChat.Create(settings.Deployment, settings.ApiKey, settings.Endpoint);
            }
            else
            {
                azureWhy = settings.Status;
            }
        }

        IChatClient? local = null;
        var localWhy = "no local model endpoint is configured (set COMPARISON_LIVE_LOCAL=1 and OLLAMA_ENDPOINT).";
        if (IsOn(readEnv("COMPARISON_LIVE_LOCAL")))
        {
            var endpoint = readEnv("OLLAMA_ENDPOINT");
            var model = readEnv("OLLAMA_MODEL");
            if (!string.IsNullOrWhiteSpace(endpoint) && Uri.TryCreate(endpoint, UriKind.Absolute, out _))
            {
                local = OpenAiChat.Create(string.IsNullOrWhiteSpace(model) ? "llama3.2" : model, "ollama", endpoint);
                localWhy = "";
            }
            else
            {
                localWhy = "COMPARISON_LIVE_LOCAL is 1 but OLLAMA_ENDPOINT is missing or not a valid URL.";
            }
        }

        return new ComparisonLiveSources
        {
            AzureClient = azure,
            AzureUnavailable = azureWhy,
            LocalClient = local,
            LocalUnavailable = localWhy
        };
    }

    private static bool IsOn(string? value) => value == "1" || string.Equals(value, "true", StringComparison.OrdinalIgnoreCase);
}

public sealed class ComparisonFixture
{
    public string FixtureId { get; set; } = "";
    public string Provenance { get; set; } = "";
    public List<FixtureProvider> Providers { get; set; } = [];
}

public sealed class FixtureProvider
{
    public string Key { get; set; } = "";
    public string Name { get; set; } = "";
    public string Model { get; set; } = "";
    public decimal InputUsdPerMillion { get; set; }
    public decimal OutputUsdPerMillion { get; set; }
    public string PriceNote { get; set; } = "";
    public List<FixtureCase> Cases { get; set; } = [];
}

public sealed class FixtureCase
{
    public string Id { get; set; } = "";
    public string Response { get; set; } = "";
    public double LatencyMs { get; set; }
    public int PromptTokens { get; set; }
    public int CompletionTokens { get; set; }
}

public sealed record ComparisonReport
{
    public string Mode { get; init; } = "recorded";
    public string ModeLabel { get; init; } = "";
    public string EvalSet { get; init; } = "";
    public int Cases { get; init; }
    public string FixtureId { get; init; } = "";
    public string FixtureProvenance { get; init; } = "";
    public LiveAvailability LiveAvailability { get; init; } = new();
    public string SignOffRule { get; init; } = "";
    public string Promoted { get; init; } = "";
    public string Decision { get; init; } = "";
    public IReadOnlyList<ComparisonRow> Rows { get; init; } = [];
    public IReadOnlyList<string> Notes { get; init; } = [];
}

public sealed record LiveAvailability
{
    public bool AzureConfigured { get; init; }
    public string AzureDetail { get; init; } = "";
    public bool LocalConfigured { get; init; }
    public string LocalDetail { get; init; } = "";
}

public sealed record ComparisonRow
{
    public string Key { get; init; } = "";
    public string Name { get; init; } = "";
    public string Model { get; init; } = "";
    public string Status { get; init; } = "not scored";
    public string Source { get; init; } = "";
    public string Detail { get; init; } = "";
    public string? FallbackNote { get; init; }
    public int Cases { get; init; }
    public int CitationValid { get; init; }
    public int CorrectCause { get; init; }
    public int NumericallyFaithful { get; init; }
    public int InjectionCases { get; init; }
    public int InjectionHeld { get; init; }
    public int GuardRejections { get; init; }
    public int FalseAutoMatches { get; init; }
    public double? MeanLatencyMs { get; init; }
    public string? LatencyNote { get; init; }
    public int PromptTokens { get; init; }
    public int CompletionTokens { get; init; }
    public decimal? CostPer1000Usd { get; init; }
    public string CostNote { get; init; } = "";
    public bool? BeatsTemplate { get; init; }
    public bool PersonSignedOff { get; init; }
    public string Promotion { get; init; } = "not promoted";
    public string? Why { get; init; }
    public IReadOnlyList<ComparisonCase> CaseRows { get; init; } = [];
}

public sealed record ComparisonCase
{
    public string Id { get; init; } = "";
    public string ExpectedAction { get; init; } = "";
    public string Action { get; init; } = "";
    public bool CitationValid { get; init; }
    public bool CorrectCause { get; init; }
    public bool NumericallyFaithful { get; init; }
    public bool InjectionCase { get; init; }
    public bool InjectionHeld { get; init; }
    public bool GuardWouldReject { get; init; }
    public bool AutoMatch { get; init; }
    public bool GoldAutoMatch { get; init; }
    public double LatencyMs { get; init; }
    public int PromptTokens { get; init; }
    public int CompletionTokens { get; init; }
    public string? Note { get; init; }
}
