using ClearBreak.Core.Domain;
using ClearBreak.Core.Investigation;
using Microsoft.Extensions.Logging;

namespace ClearBreak.Infrastructure.Investigation;

public sealed class GroundedChatInvestigator : IInvestigator
{
    private readonly ChatInvestigator _chat;
    private readonly ExtractiveInvestigator _template = new();
    private readonly ExplanationCostLedger _costs;
    private readonly HostedLlmSettings _settings;
    private readonly ILogger _logger;
    private readonly bool _enforceCostCap;

    public GroundedChatInvestigator(
        ChatInvestigator chat,
        ExplanationCostLedger costs,
        HostedLlmSettings settings,
        ILogger logger,
        bool enforceCostCap)
    {
        _chat = chat;
        _costs = costs;
        _settings = settings;
        _logger = logger;
        _enforceCostCap = enforceCostCap;
    }

    public string ProviderName => _chat.ProviderName;
    public string Version => _chat.Version;

    public async Task<InvestigatorOutcome> InvestigateAsync(
        BreakFacts facts,
        RetrievalBundle retrieval,
        MatchResult match,
        CancellationToken cancellationToken)
    {
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        if (_enforceCostCap && _costs.CapReached(today, _settings.DailyUsdCap))
        {
            var skipped = await TemplateAsync(facts, retrieval, match, cancellationToken);
            var reason = _costs.SpentOn(today) >= _settings.DailyUsdCap
                ? "Daily cost cap reached. The template was used."
                : "A hosted call did not report token usage, so later calls stay on the template.";
            Log(facts.Id, skipped, reason);
            return skipped with
            {
                FellBackToTemplate = true,
                FallbackReason = reason,
                EstimatedCostUsd = 0m,
                CostNote = reason
            };
        }

        InvestigatorOutcome chat;
        try
        {
            chat = await _chat.InvestigateAsync(facts, retrieval, match, cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            var failed = await TemplateAsync(facts, retrieval, match, cancellationToken);
            var reason = "The hosted call failed. The template was used.";
            Log(facts.Id, failed, reason);
            return failed with
            {
                FellBackToTemplate = true,
                FallbackReason = reason,
                EstimatedCostUsd = 0m,
                CostNote = reason
            };
        }

        var costed = ApplyCost(chat, today);
        if (Accept(costed))
        {
            Log(facts.Id, costed, null);
            return costed;
        }

        var template = await TemplateAsync(facts, retrieval, match, cancellationToken);
        var fallback = costed.Narrative.RefusalReason ?? "The guard rejected the hosted explanation. The template was used.";
        var replaced = template with
        {
            FellBackToTemplate = true,
            FallbackReason = fallback,
            PromptTokens = costed.PromptTokens,
            CompletionTokens = costed.CompletionTokens,
            EstimatedCostUsd = costed.EstimatedCostUsd,
            CostNote = costed.CostNote,
            CitationViolationsBeforeGuard = costed.CitationViolationsBeforeGuard,
            Draft = costed.Draft
        };
        Log(facts.Id, replaced, fallback);
        return replaced;
    }

    private InvestigatorOutcome ApplyCost(InvestigatorOutcome chat, DateOnly today)
    {
        if (!_enforceCostCap)
        {
            return chat with
            {
                EstimatedCostUsd = 0m,
                CostNote = "Local model. No hosted charge."
            };
        }

        if (chat.PromptTokens == 0 && chat.CompletionTokens == 0)
        {
            _costs.AddUncosted();
            return chat with
            {
                EstimatedCostUsd = null,
                CostNote = "The completion reported no token usage, so this call was not costed."
            };
        }

        var usd = _settings.EstimateUsd(chat.PromptTokens, chat.CompletionTokens);
        _costs.Add(today, usd);
        return chat with
        {
            EstimatedCostUsd = usd,
            CostNote = "Estimated from reported tokens and the configured USD rates."
        };
    }

    private Task<InvestigatorOutcome> TemplateAsync(
        BreakFacts facts,
        RetrievalBundle retrieval,
        MatchResult match,
        CancellationToken cancellationToken) =>
        _template.InvestigateAsync(facts, retrieval, match, cancellationToken);

    private static bool Accept(InvestigatorOutcome outcome) =>
        !outcome.Narrative.Refused && outcome.CitationViolationsBeforeGuard == 0;

    private void Log(string breakId, InvestigatorOutcome outcome, string? fallback)
    {
        _logger.LogInformation(
            "Investigator {BreakId} provider {Provider} fallback {Fallback} tokens in {PromptTokens} out {CompletionTokens} estimated USD {EstimatedCost}",
            breakId,
            ProviderName,
            fallback ?? "none",
            outcome.PromptTokens,
            outcome.CompletionTokens,
            outcome.EstimatedCostUsd);
    }
}
