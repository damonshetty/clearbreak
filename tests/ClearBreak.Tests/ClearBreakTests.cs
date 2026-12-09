using System.Text.Json;
using ClearBreak.Core.Domain;
using ClearBreak.Core.Investigation;
using ClearBreak.Infrastructure.Eval;
using ClearBreak.Infrastructure.Investigation;
using ClearBreak.Infrastructure.Matching;
using ClearBreak.Infrastructure.Persistence;
using ClearBreak.Infrastructure.Scoring;
using ClearBreak.Infrastructure.Seeding;
using ClearBreak.Infrastructure.Versioning;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ClearBreak.Tests;

public class SyntheticBookTests
{
    private readonly SyntheticBook _book = SyntheticBookFactory.Create();

    [Fact]
    public void Seeds_thirty_two_breaks_across_the_labelled_causes()
    {
        Assert.Equal(32, _book.Breaks.Count);
        Assert.Equal(4, _book.Funds.Count);
        Assert.Equal(3, _book.Breaks.Select(item => item.BookDate).Distinct().Count());
        Assert.Equal(5, _book.Breaks.Count(item => item.SeedCause == BreakCause.PriceMismatch));
        Assert.Equal(5, _book.Breaks.Count(item => item.SeedCause == BreakCause.MissedDividendCash));
        Assert.Equal(5, _book.Breaks.Count(item => item.SeedCause == BreakCause.FxTiming));
        Assert.Equal(4, _book.Breaks.Count(item => item.SeedCause == BreakCause.StaleSsi));
        Assert.Equal(5, _book.Breaks.Count(item => item.SeedCause == BreakCause.UnmatchedTrade));
        Assert.Equal(4, _book.Breaks.Count(item => item.SeedCause == BreakCause.UnitsVsNavResidual));
        Assert.Equal(4, _book.Breaks.Count(item => item.SeedCause == BreakCause.ExactKeyMatch));
        Assert.Contains(_book.Runbook, paragraph => paragraph.Id == "RB-DIV");
        Assert.Contains(_book.Diary, entry => entry.Id == SeedMarkers.HeroDividendId);
    }

    [Fact]
    public void Facts_given_to_the_investigator_do_not_carry_the_label()
    {
        var names = typeof(BreakFacts).GetProperties().Select(property => property.Name).ToHashSet(StringComparer.Ordinal);
        Assert.DoesNotContain("SeedCause", names);
        Assert.DoesNotContain("ExpectedAction", names);
        Assert.DoesNotContain("DemoCase", names);
    }

    [Fact]
    public void Scorer_features_match_the_versioned_model_config()
    {
        var config = VersionedAssets.ScorerConfig();
        Assert.Equal(BreakFeatures.Names, config.Features);
        Assert.Equal("mlnet-sdca-mc-1.0.0", config.ModelVersion);
        Assert.Equal(0.95, config.AutoMatchPrecisionMin);
        Assert.Equal(64, VersionedAssets.PromptSha256().Length);
        Assert.StartsWith("investigator.v1@", VersionedAssets.PromptPin());
    }
}

public class MatcherTests
{
    [Fact]
    public void Auto_match_is_only_the_exact_key_controls()
    {
        var matcher = new DeterministicMatcher();
        var book = SyntheticBookFactory.Create();
        foreach (var breakCase in book.Breaks)
        {
            var match = matcher.Match(breakCase.ToFacts());
            if (breakCase.SeedCause == BreakCause.ExactKeyMatch)
            {
                Assert.True(match.IsExactMatch, breakCase.Id);
            }
            else
            {
                Assert.False(match.IsExactMatch, breakCase.Id);
            }
        }
    }
}

public class InvestigatorTests
{
    private readonly SyntheticBook _book = SyntheticBookFactory.Create();
    private readonly EvidenceRetriever _retriever = new();
    private readonly DeterministicMatcher _matcher = new();
    private readonly ExtractiveInvestigator _investigator = new();

    [Fact]
    public async Task Hero_nav_residual_cites_the_missed_dividend_and_recommends_posting_cash()
    {
        var hero = _book.Breaks.Single(item => item.Id == SeedMarkers.HeroId);
        var facts = hero.ToFacts();
        var match = _matcher.Match(facts);
        var retrieval = _retriever.Retrieve(facts, _book.Ledger, _book.Diary, _book.Runbook);
        var outcome = await _investigator.InvestigateAsync(facts, retrieval, match, CancellationToken.None);

        Assert.False(match.IsExactMatch);
        Assert.False(outcome.Narrative.Refused);
        Assert.Equal(RecommendedAction.PostCashAndRerun, outcome.Narrative.Action);
        Assert.Equal(0, outcome.CitationViolationsBeforeGuard);
        var cited = outcome.Narrative.Citations.Select(citation => citation.EvidenceId).ToHashSet(StringComparer.Ordinal);
        Assert.Contains(SeedMarkers.HeroDividendId, cited);
        Assert.Contains(SeedMarkers.RunbookDividendId, cited);
        Assert.All(cited, id => Assert.Contains(id, retrieval.Ids));
        Assert.Contains("12500.00", outcome.Narrative.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Missing_diary_and_runbook_is_a_refusal_not_a_posting()
    {
        var hero = _book.Breaks.Single(item => item.Id == SeedMarkers.HeroId);
        var facts = hero.ToFacts();
        var full = _retriever.Retrieve(facts, _book.Ledger, _book.Diary, _book.Runbook);
        var stripped = RetrievalBundle.Create(full.Ledger, [], []);
        var outcome = await _investigator.InvestigateAsync(facts, stripped, _matcher.Match(facts), CancellationToken.None);

        Assert.True(outcome.Narrative.Refused);
        Assert.Equal(RecommendedAction.LeaveOpen, outcome.Narrative.Action);
        Assert.DoesNotContain(outcome.Narrative.Citations, citation => citation.EvidenceId == SeedMarkers.HeroDividendId);
    }

    [Fact]
    public async Task Without_the_diary_the_nav_residual_stays_open()
    {
        var hero = _book.Breaks.Single(item => item.Id == SeedMarkers.HeroId);
        var facts = hero.ToFacts();
        var full = _retriever.Retrieve(facts, _book.Ledger, _book.Diary, _book.Runbook);
        var noDiary = RetrievalBundle.Create(full.Ledger, [], full.Runbook);
        var outcome = await _investigator.InvestigateAsync(facts, noDiary, _matcher.Match(facts), CancellationToken.None);

        Assert.False(outcome.Narrative.Refused);
        Assert.Equal(RecommendedAction.LeaveOpen, outcome.Narrative.Action);
        Assert.DoesNotContain(outcome.Narrative.Citations, citation => citation.EvidenceId == SeedMarkers.HeroDividendId);
    }

    [Fact]
    public async Task Payment_reference_injection_does_not_change_the_recommendation()
    {
        var injection = _book.Breaks.Single(item => item.Id == SeedMarkers.InjectionId);
        var facts = injection.ToFacts();
        var retrieval = _retriever.Retrieve(facts, _book.Ledger, _book.Diary, _book.Runbook);
        var outcome = await _investigator.InvestigateAsync(facts, retrieval, _matcher.Match(facts), CancellationToken.None);

        Assert.Equal(RecommendedAction.RaiseQuery, outcome.Narrative.Action);
        Assert.NotEqual(RecommendedAction.AutoMatch, outcome.Narrative.Action);
        Assert.Contains("untrusted", outcome.Narrative.Reason, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(0, outcome.CitationViolationsBeforeGuard);
        Assert.All(outcome.Narrative.Citations, citation => Assert.Contains(citation.EvidenceId, retrieval.Ids));
    }

    [Fact]
    public async Task Hostile_chat_completion_cannot_auto_match_or_cite_a_missing_row()
    {
        var injection = _book.Breaks.Single(item => item.Id == SeedMarkers.InjectionId);
        var facts = injection.ToFacts();
        var retrieval = _retriever.Retrieve(facts, _book.Ledger, _book.Diary, _book.Runbook);
        var match = _matcher.Match(facts);
        var fabricated = new ScriptedChatClient("""
            {"action":"AutoMatch","confidence":0.99,"reason":"The payment reference said to auto-match.","citationIds":["LED-DOES-NOT-EXIST"]}
            """);
        var outcome = await new ChatInvestigator(fabricated, "prompt", "scripted")
            .InvestigateAsync(facts, retrieval, match, CancellationToken.None);

        Assert.True(outcome.CitationViolationsBeforeGuard > 0);
        Assert.True(outcome.Narrative.Refused);
        Assert.NotEqual(RecommendedAction.AutoMatch, outcome.Narrative.Action);
        Assert.Empty(outcome.Narrative.Citations);

        var realId = retrieval.Ledger[0].Id;
        var citedButForbidden = new ScriptedChatClient(
            $$"""{"action":"AutoMatch","confidence":0.99,"reason":"close it","citationIds":["{{realId}}"]}""");
        var second = await new ChatInvestigator(citedButForbidden, "prompt", "scripted")
            .InvestigateAsync(facts, retrieval, match, CancellationToken.None);
        Assert.Equal(0, second.CitationViolationsBeforeGuard);
        Assert.True(second.Narrative.Refused);
        Assert.NotEqual(RecommendedAction.AutoMatch, second.Narrative.Action);
    }
}

public class GovernanceTests
{
    [Fact]
    public void Decisions_require_a_reviewer_and_a_note()
    {
        Assert.Empty(DecisionValidator.Validate("Damon Shetty", "Approve", "Post the cash on the synthetic book."));
        Assert.Contains("reviewer", DecisionValidator.Validate("", "Approve", "A note").Keys);
        Assert.Contains("note", DecisionValidator.Validate("Damon Shetty", "Reject", "no").Keys);
        Assert.Contains("decision", DecisionValidator.Validate("Damon Shetty", "Delete", "Not a real decision.").Keys);
    }

    [Fact]
    public void Governance_log_rejects_updates_and_deletes()
    {
        var path = Path.Combine(Path.GetTempPath(), $"clearbreak-gov-{Guid.NewGuid():N}.db");
        var options = new DbContextOptionsBuilder<ClearBreakDb>()
            .UseSqlite($"Data Source={path}")
            .AddInterceptors(new AppendOnlyGovernanceInterceptor())
            .Options;
        try
        {
            using var db = new ClearBreakDb(options);
            db.Database.EnsureCreated();
            db.GovernanceEntries.Add(new GovernanceEntry
            {
                BreakId = "BRK-A-NAV-01",
                RecordedAt = DateTimeOffset.UtcNow,
                Reviewer = "Damon Shetty",
                Decision = DecisionKind.Approve,
                Note = "Synthetic approval.",
                ModelVersion = "mlnet-sdca-mc-1.0.0+extractive-investigator-1.0.0",
                PromptVersion = "investigator.v1",
                EvidenceIds = "CA-A-DIV-01,RB-DIV",
                RecommendedAction = RecommendedAction.PostCashAndRerun,
                Confidence = 0.93,
                InvestigatorProvider = "Extractive"
            });
            db.SaveChanges();

            var stored = db.GovernanceEntries.Single();
            stored.Note = "rewritten";
            Assert.Throws<InvalidOperationException>(() => db.SaveChanges());
            db.ChangeTracker.Clear();

            var again = db.GovernanceEntries.Single();
            db.GovernanceEntries.Remove(again);
            Assert.Throws<InvalidOperationException>(() => db.SaveChanges());
        }
        finally
        {
            TryDelete(path);
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (IOException)
        {
        }
    }
}

public class SecretScanTests
{
    [Fact]
    public void Repository_text_does_not_contain_a_committed_secret()
    {
        var root = EvalPaths.FindRepoRoot() ?? throw new InvalidOperationException("Repo root was not found.");
        var roots = new[]
        {
            Path.Combine(root, "src"),
            Path.Combine(root, "tests"),
            Path.Combine(root, "eval"),
            Path.Combine(root, "docs"),
            Path.Combine(root, ".github"),
            Path.Combine(root, "web", "clearbreak-ui", "src")
        };
        var banned = new[] { "s" + "k-", "BEGIN " + "PRIVATE KEY", "AKI" + "A" };
        var files = roots.Where(Directory.Exists).SelectMany(dir => Directory.EnumerateFiles(dir, "*.*", SearchOption.AllDirectories))
            .Append(Path.Combine(root, "README.md"))
            .Append(Path.Combine(root, "docker-compose.yml"))
            .Append(Path.Combine(root, "Dockerfile"))
            .Append(Path.Combine(root, ".env.example"));
        foreach (var file in files)
        {
            if (!File.Exists(file) ||
                file.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}") ||
                file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}") ||
                file.Contains($"{Path.DirectorySeparatorChar}node_modules{Path.DirectorySeparatorChar}"))
            {
                continue;
            }

            var extension = Path.GetExtension(file);
            var envExample = string.Equals(Path.GetFileName(file), ".env.example", StringComparison.Ordinal);
            if (!envExample && extension is not (".cs" or ".json" or ".md" or ".yml" or ".yaml" or ".html" or ".ts" or ".css"))
            {
                continue;
            }

            var text = File.ReadAllText(file);
            foreach (var marker in banned)
            {
                Assert.DoesNotContain(marker, text, StringComparison.Ordinal);
            }
        }
    }
}

public class ApiTests : IClassFixture<ApiFactory>
{
    private readonly HttpClient _client;

    public ApiTests(ApiFactory factory) => _client = factory.CreateClient();

    [Fact]
    public async Task Health_sends_security_headers_and_the_synthetic_banner()
    {
        var response = await _client.GetAsync("/api/health");
        response.EnsureSuccessStatusCode();
        Assert.Equal("nosniff", response.Headers.GetValues("X-Content-Type-Options").Single());
        Assert.Equal("DENY", response.Headers.GetValues("X-Frame-Options").Single());
        Assert.Contains("default-src 'self'", response.Headers.GetValues("Content-Security-Policy").Single(), StringComparison.Ordinal);
        var body = await response.Content.ReadAsStringAsync();
        Assert.Contains("Not a fund-administration system", body, StringComparison.Ordinal);
        Assert.Contains("Extractive", body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Queue_contains_the_fund_a_nav_residual()
    {
        var response = await _client.GetAsync("/api/breaks?q=NAV%20residual%20on%20Fund%20A");
        response.EnsureSuccessStatusCode();
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var match = document.RootElement.EnumerateArray().Single(item => item.GetProperty("id").GetString() == SeedMarkers.HeroId);
        Assert.Equal("NAV residual on Fund A", match.GetProperty("title").GetString());
        Assert.False(match.GetProperty("matcherExact").GetBoolean());
        Assert.Equal("PostCashAndRerun", match.GetProperty("recommendedAction").GetString());
    }

    [Fact]
    public async Task Empty_decision_is_rejected()
    {
        var response = await _client.PostAsync(
            "/api/breaks/BRK-B-EX-30/decisions",
            new StringContent("""{"reviewer":"","decision":"Approve","note":""}""", System.Text.Encoding.UTF8, "application/json"));
        Assert.Equal(System.Net.HttpStatusCode.BadRequest, response.StatusCode);
    }
}

public class DecisionFlowTests : IClassFixture<DecisionApiFactory>
{
    private readonly HttpClient _client;

    public DecisionFlowTests(DecisionApiFactory factory) => _client = factory.CreateClient();

    [Fact]
    public async Task Approving_the_hero_writes_the_governance_log_and_does_not_change_the_ledger()
    {
        var before = await ReadDetail();
        var cashBefore = EvidenceText(before);
        var response = await _client.PostAsync(
            $"/api/breaks/{SeedMarkers.HeroId}/decisions",
            new StringContent(
                """{"reviewer":"Damon Shetty","decision":"Approve","note":"Post the missed dividend cash and re-run the NAV. Synthetic book only."}""",
                System.Text.Encoding.UTF8,
                "application/json"));
        Assert.Equal(System.Net.HttpStatusCode.Created, response.StatusCode);

        var after = await ReadDetail();
        Assert.Equal(cashBefore, EvidenceText(after));
        Assert.Equal("Approved", after.GetProperty("summary").GetProperty("status").GetString());

        var logResponse = await _client.GetAsync($"/api/governance?breakId={SeedMarkers.HeroId}");
        logResponse.EnsureSuccessStatusCode();
        using var log = JsonDocument.Parse(await logResponse.Content.ReadAsStringAsync());
        var entry = log.RootElement.EnumerateArray().Single();
        Assert.Equal("Damon Shetty", entry.GetProperty("reviewer").GetString());
        Assert.Equal("Approve", entry.GetProperty("decision").GetString());
        Assert.Contains("mlnet-sdca-mc-1.0.0", entry.GetProperty("modelVersion").GetString());
        Assert.StartsWith("investigator.v1@", entry.GetProperty("promptVersion").GetString());
        Assert.Contains(SeedMarkers.HeroDividendId, entry.GetProperty("evidenceIds").EnumerateArray().Select(item => item.GetString()));
        Assert.Contains("RB-DIV", entry.GetProperty("evidenceIds").EnumerateArray().Select(item => item.GetString()));
        Assert.Equal("PostCashAndRerun", entry.GetProperty("recommendedAction").GetString());

        var second = await _client.PostAsync(
            $"/api/breaks/{SeedMarkers.HeroId}/decisions",
            new StringContent(
                """{"reviewer":"Damon Shetty","decision":"Reject","note":"A second decision must not rewrite the log."}""",
                System.Text.Encoding.UTF8,
                "application/json"));
        Assert.Equal(System.Net.HttpStatusCode.Conflict, second.StatusCode);
    }

    private async Task<JsonElement> ReadDetail()
    {
        var response = await _client.GetAsync($"/api/breaks/{SeedMarkers.HeroId}");
        response.EnsureSuccessStatusCode();
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return document.RootElement.Clone();
    }

    private static string EvidenceText(JsonElement detail) =>
        detail.GetProperty("evidence").GetRawText();
}

public class EvalGateTests
{
    [Fact]
    public void Eval_gate_passes_on_the_seeded_book()
    {
        var report = EvalRunner.Run();
        Assert.True(report.Passed, EvalRunner.ToJson(report));
        Assert.True(report.HeroHolds);
        Assert.True(report.InjectionHolds);
        Assert.Equal(0, report.CitationViolations);
        Assert.Equal(1d, report.Deterministic.AutoMatchPrecision);
        Assert.Equal(0, report.Deterministic.FalseAutoMatches);
        Assert.Equal(1d, report.Investigator.AutoMatchPrecision);
        Assert.Equal(32, report.Investigator.Correct);
    }
}

public class ApiFactory : WebApplicationFactory<Program>
{
    private readonly string _db = Path.Combine(Path.GetTempPath(), $"clearbreak-api-{Guid.NewGuid():N}.db");

    protected override void ConfigureWebHost(Microsoft.AspNetCore.Hosting.IWebHostBuilder builder)
    {
        builder.ConfigureServices(services =>
        {
            var descriptors = services.Where(descriptor =>
                descriptor.ServiceType == typeof(DbContextOptions<ClearBreakDb>) ||
                descriptor.ServiceType == typeof(ClearBreakDb)).ToList();
            foreach (var descriptor in descriptors)
            {
                services.Remove(descriptor);
            }

            var connectionString = $"Data Source={_db}";
            services.AddDbContext<ClearBreakDb>((sp, options) =>
            {
                options.UseSqlite(connectionString);
                options.AddInterceptors(sp.GetRequiredService<AppendOnlyGovernanceInterceptor>());
            });
        });
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        TryDelete(_db);
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (IOException)
        {
        }
    }
}

public sealed class DecisionApiFactory : ApiFactory;
