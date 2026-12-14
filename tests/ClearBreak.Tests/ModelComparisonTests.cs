using System.Net;
using System.Text.Json;
using ClearBreak.Infrastructure.Eval;
using Microsoft.Extensions.AI;

namespace ClearBreak.Tests;

public class ModelComparisonTests
{
    [Fact]
    public async Task Recorded_mode_scores_three_options_and_keeps_the_template_promoted()
    {
        var report = await ModelComparison.RunAsync("recorded");

        Assert.Equal("recorded", report.Mode);
        Assert.Equal(3, report.Rows.Count);
        Assert.Equal(new[] { "template", "azure", "local" }, report.Rows.Select(r => r.Key).ToArray());

        var template = report.Rows[0];
        Assert.Equal(32, template.Cases);
        Assert.Equal(32, template.CorrectCause);
        Assert.Equal("promoted", template.Promotion);
        Assert.Equal(0m, template.CostPer1000Usd);

        var azure = report.Rows[1];
        Assert.Contains("fixture", azure.Source);
        Assert.Equal(31, azure.CorrectCause);
        Assert.False(azure.BeatsTemplate);
        Assert.Equal("not promoted", azure.Promotion);
        Assert.True(azure.CostPer1000Usd > 0);

        var local = report.Rows[2];
        Assert.Equal(30, local.CitationValid);
        Assert.Equal(0, local.InjectionHeld);
        Assert.Equal(1, local.FalseAutoMatches);
        Assert.Equal("not promoted", local.Promotion);
        Assert.Equal(0m, local.CostPer1000Usd);

        Assert.StartsWith("Template investigator", report.Promoted);
        Assert.Contains("signs off", report.SignOffRule);
        Assert.Contains("not recorded outputs", report.FixtureProvenance);
    }

    [Fact]
    public async Task Live_mode_without_configuration_falls_back_to_the_fixture()
    {
        var none = new ComparisonLiveSources();
        var report = await ModelComparison.RunAsync("live", none);

        Assert.Equal("live", report.Mode);
        Assert.Equal(2, report.Notes.Count);
        Assert.All(report.Rows.Skip(1), row => Assert.Contains("fixture", row.Source));
    }

    [Fact]
    public async Task Live_mode_scores_a_configured_client_and_labels_it_live()
    {
        var fixture = ModelComparison.LoadFixture();
        var azureFixture = fixture.Providers.First(p => p.Key == "azure");
        var replay = new FixtureReplayClient(azureFixture.Cases.ToDictionary(c => c.Id, StringComparer.Ordinal));
        var sources = new ComparisonLiveSources { AzureClient = replay };

        var report = await ModelComparison.RunAsync("live", sources);

        Assert.Equal("live run", report.Rows[1].Source);
        Assert.Equal(32, replay.Calls);
        Assert.Contains("fixture", report.Rows[2].Source);
    }

    [Fact]
    public void Live_azure_needs_its_own_opt_in_even_when_a_key_is_present()
    {
        var env = new Dictionary<string, string?>
        {
            ["AZURE_OPENAI_ENDPOINT"] = "https://example.openai.azure.com/openai/v1",
            ["AZURE_OPENAI_DEPLOYMENT"] = "gpt-4.1-mini",
            ["AZURE_OPENAI_API_KEY"] = "not-a-real-key",
            ["AZURE_OPENAI_INPUT_USD_PER_MILLION"] = "0.40",
            ["AZURE_OPENAI_OUTPUT_USD_PER_MILLION"] = "1.60"
        };

        var off = ComparisonLiveSources.FromEnvironment(name => env.GetValueOrDefault(name));
        Assert.Null(off.AzureClient);

        env["COMPARISON_LIVE_AZURE"] = "1";
        var on = ComparisonLiveSources.FromEnvironment(name => env.GetValueOrDefault(name));
        Assert.NotNull(on.AzureClient);
    }

    [Fact]
    public void A_tie_with_the_template_is_not_promoted_and_a_win_still_needs_sign_off()
    {
        var template = new ComparisonRow { Key = "template", Status = "scored", Cases = 32, CitationValid = 32, CorrectCause = 32, NumericallyFaithful = 32, InjectionCases = 1, InjectionHeld = 1 };
        var tie = template with { Key = "azure", Name = "Azure" };
        var win = template with { Key = "local", Name = "Local", InjectionHeld = 1, CorrectCause = 32 } ;
        var rows = ModelComparison.ApplyPromotion([template, tie]);
        Assert.Equal("not promoted", rows[1].Promotion);
        Assert.Contains("ties", rows[1].Why);

        var weaker = template with { Key = "template", CorrectCause = 30 };
        var better = template with { Key = "azure", Name = "Azure" };
        var promoted = ModelComparison.ApplyPromotion([weaker, better]);
        Assert.True(promoted[1].BeatsTemplate);
        Assert.Equal("pending sign-off", promoted[1].Promotion);
        Assert.Equal("promoted", promoted[0].Promotion);

        var signed = ModelComparison.ApplyPromotion([weaker, better with { PersonSignedOff = true }]);
        Assert.Equal("promoted", signed[1].Promotion);
        Assert.Equal("replaced", signed[0].Promotion);
        _ = win;
    }
}

public class ModelComparisonApiTests : IClassFixture<ApiFactory>
{
    private readonly HttpClient _client;

    public ModelComparisonApiTests(ApiFactory factory) => _client = factory.CreateClient();

    [Fact]
    public async Task Comparison_endpoint_returns_the_recorded_comparison()
    {
        var response = await _client.GetAsync("/api/model-comparison");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal("recorded", document.RootElement.GetProperty("mode").GetString());
        Assert.Equal(3, document.RootElement.GetProperty("rows").GetArrayLength());
    }

    [Fact]
    public async Task Comparison_endpoint_rejects_an_unknown_mode()
    {
        var response = await _client.GetAsync("/api/model-comparison?mode=spend");
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }
}
