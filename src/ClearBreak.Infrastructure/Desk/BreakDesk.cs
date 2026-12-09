using System.Text.Json;
using ClearBreak.Core.Domain;
using ClearBreak.Infrastructure.Investigation;
using ClearBreak.Infrastructure.Persistence;
using ClearBreak.Infrastructure.Seeding;
using Microsoft.EntityFrameworkCore;

namespace ClearBreak.Infrastructure.Desk;

public sealed class DeskException : Exception
{
    public DeskException(int statusCode, string message) : base(message) => StatusCode = statusCode;
    public int StatusCode { get; }
}

public sealed record QueueItemView(
    string Id,
    string Title,
    string FundCode,
    string FundName,
    string BreakType,
    string Severity,
    string Status,
    string BookDate,
    string Ageing,
    double AgeHours,
    string Currency,
    decimal AmountFund,
    decimal AmountCustodian,
    decimal SignedGap,
    bool MatcherExact,
    string MatcherReason,
    string RecommendedAction,
    string RecommendedActionLabel,
    double Confidence,
    bool Refused,
    bool DemoCase);

public sealed record EvidenceView(
    string Id,
    string Kind,
    string Title,
    string Detail,
    bool Cited,
    string? Excerpt);

public sealed record GroundTruthView(string SeedCause, string ExpectedAction, string Note);

public sealed record BreakDetailView(
    QueueItemView Summary,
    string Reason,
    string? RefusalReason,
    string Provider,
    string RequestedProvider,
    string ModelVersion,
    string PromptVersion,
    string ScorerCause,
    double ScorerConfidence,
    string ScorerAction,
    IReadOnlyList<string> CitationIds,
    IReadOnlyList<string> RetrievedIds,
    IReadOnlyList<EvidenceView> Evidence,
    GroundTruthView GroundTruth,
    bool CanDecide,
    bool FellBackToTemplate,
    string? FallbackReason,
    int PromptTokens,
    int CompletionTokens,
    decimal? EstimatedCostUsd,
    string CostNote);

public sealed record GovernanceView(
    long Id,
    string BreakId,
    string BreakTitle,
    DateTimeOffset RecordedAt,
    string Reviewer,
    string Decision,
    string Note,
    string ModelVersion,
    string PromptVersion,
    IReadOnlyList<string> EvidenceIds,
    string RecommendedAction,
    string RecommendedActionLabel,
    double Confidence,
    string InvestigatorProvider);

public sealed record HealthView(
    string Status,
    int Funds,
    int Breaks,
    int OpenBreaks,
    int GovernanceEntries,
    string Provider,
    string ModelVersion,
    string PromptVersion,
    string AsOf,
    string Banner,
    bool HostedEnabled,
    string HostedStatus,
    decimal EstimatedCostTodayUsd,
    decimal DailyCostCapUsd,
    int TemplateFallbacks);

public interface IBreakDesk
{
    HealthView Health();
    IReadOnlyList<QueueItemView> Queue();
    BreakDetailView? Detail(string id);
    GovernanceView Decide(string id, string reviewer, DecisionKind decision, string note);
    IReadOnlyList<GovernanceView> Governance(string? breakId);
}

public sealed class BreakDesk : IBreakDesk
{
    public const string Banner =
        "Synthetic data. Personal portfolio project. Not a fund-administration system.";

    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };

    private readonly ClearBreakDb _db;
    private readonly HostedLlmSettings _settings;

    public BreakDesk(ClearBreakDb db, HostedLlmSettings settings)
    {
        _db = db;
        _settings = settings;
    }

    public HealthView Health()
    {
        var investigation = _db.Investigations.AsNoTracking().FirstOrDefault();
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var rows = _db.Investigations.AsNoTracking().ToList();
        var cost = rows
            .Where(item => DateOnly.FromDateTime(item.InvestigatedAt.UtcDateTime) == today)
            .Sum(item => item.EstimatedCostUsd ?? 0m);
        return new HealthView(
            "ok",
            _db.Funds.Count(),
            _db.Breaks.Count(),
            _db.Breaks.Count(item => item.Status == BreakStatus.Open),
            _db.GovernanceEntries.Count(),
            _settings.ProviderName,
            investigation?.ModelVersion ?? "",
            investigation?.PromptVersion ?? "",
            BookClock.AsOf.ToString("yyyy-MM-dd HH:mm 'UTC'"),
            Banner,
            _settings.HostedEnabled,
            _settings.Status,
            cost,
            _settings.DailyUsdCap,
            rows.Count(item => item.FellBackToTemplate));
    }

    public IReadOnlyList<QueueItemView> Queue()
    {
        var funds = _db.Funds.AsNoTracking().ToDictionary(fund => fund.Code);
        var investigations = _db.Investigations.AsNoTracking().ToDictionary(item => item.BreakId);
        return _db.Breaks.AsNoTracking()
            .AsEnumerable()
            .Select(item => ToQueue(item, funds, investigations))
            .OrderBy(item => SeverityRank(item.Severity))
            .ThenByDescending(item => item.AgeHours)
            .ThenBy(item => item.Id, StringComparer.Ordinal)
            .ToList();
    }

    public BreakDetailView? Detail(string id)
    {
        var breakCase = _db.Breaks.AsNoTracking().FirstOrDefault(item => item.Id == id);
        if (breakCase is null)
        {
            return null;
        }

        var funds = _db.Funds.AsNoTracking().ToDictionary(fund => fund.Code);
        var investigation = _db.Investigations.AsNoTracking().FirstOrDefault(item => item.BreakId == id);
        var citations = investigation is null
            ? []
            : JsonSerializer.Deserialize<List<StoredCitation>>(investigation.CitationsJson, JsonOptions) ?? [];
        var cited = citations.Select(item => item.EvidenceId).ToHashSet(StringComparer.Ordinal);
        var excerpts = citations.ToDictionary(item => item.EvidenceId, item => item.Excerpt, StringComparer.Ordinal);
        var retrieved = (investigation?.RetrievedIds ?? "")
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .ToHashSet(StringComparer.Ordinal);

        var evidence = new List<EvidenceView>();
        if (retrieved.Count > 0)
        {
            foreach (var row in _db.LedgerRows.AsNoTracking().Where(row => retrieved.Contains(row.Id)).OrderBy(row => row.Id))
            {
                evidence.Add(new EvidenceView(
                    row.Id,
                    "Ledger",
                    $"{row.Source} {row.LineType}",
                    $"{row.Account} · {row.Amount:0.00} {row.Currency} · {row.Narrative}",
                    cited.Contains(row.Id),
                    excerpts.GetValueOrDefault(row.Id)));
            }

            foreach (var entry in _db.CorporateActions.AsNoTracking().Where(entry => retrieved.Contains(entry.Id)).OrderBy(entry => entry.Id))
            {
                evidence.Add(new EvidenceView(
                    entry.Id,
                    "Diary",
                    entry.InstrumentName,
                    $"Dividend pay {entry.PayDate:yyyy-MM-dd} · expected {entry.ExpectedCash:0.00} {entry.Currency}",
                    cited.Contains(entry.Id),
                    excerpts.GetValueOrDefault(entry.Id)));
            }

            foreach (var paragraph in _db.Runbook.AsNoTracking().Where(paragraph => retrieved.Contains(paragraph.Id)).OrderBy(paragraph => paragraph.Id))
            {
                evidence.Add(new EvidenceView(
                    paragraph.Id,
                    "Runbook",
                    paragraph.Title,
                    paragraph.Body,
                    cited.Contains(paragraph.Id),
                    excerpts.GetValueOrDefault(paragraph.Id)));
            }
        }

        evidence = evidence
            .OrderByDescending(item => item.Cited)
            .ThenBy(item => item.Kind, StringComparer.Ordinal)
            .ThenBy(item => item.Id, StringComparer.Ordinal)
            .ToList();

        var investigations = investigation is null
            ? new Dictionary<string, StoredInvestigation>()
            : new Dictionary<string, StoredInvestigation> { [id] = investigation };
        return new BreakDetailView(
            ToQueue(breakCase, funds, investigations),
            investigation?.Reason ?? "This break has not been investigated.",
            investigation?.RefusalReason,
            investigation?.Provider ?? "",
            investigation?.RequestedProvider ?? investigation?.Provider ?? "",
            investigation?.ModelVersion ?? "",
            investigation?.PromptVersion ?? "",
            investigation?.ScorerCause ?? "",
            investigation?.ScorerConfidence ?? 0,
            investigation is null ? "" : ActionLabels.For(investigation.ScorerAction),
            citations.Select(item => item.EvidenceId).ToList(),
            retrieved.OrderBy(item => item, StringComparer.Ordinal).ToList(),
            evidence,
            new GroundTruthView(
                breakCase.SeedCause.ToString(),
                breakCase.ExpectedAction.ToString(),
                "Labelled cause for the synthetic golden set. It is not an input to the matcher, the scorer or the investigator."),
            breakCase.Status == BreakStatus.Open,
            investigation?.FellBackToTemplate ?? false,
            investigation?.FallbackReason,
            investigation?.PromptTokens ?? 0,
            investigation?.CompletionTokens ?? 0,
            investigation?.EstimatedCostUsd,
            investigation?.CostNote ?? "");
    }

    public GovernanceView Decide(string id, string reviewer, DecisionKind decision, string note)
    {
        var breakCase = _db.Breaks.FirstOrDefault(item => item.Id == id)
            ?? throw new DeskException(404, "Break was not found.");
        if (breakCase.Status != BreakStatus.Open)
        {
            throw new DeskException(409, "This break already has a decision. The governance log is not rewritten.");
        }

        var investigation = _db.Investigations.AsNoTracking().FirstOrDefault(item => item.BreakId == id)
            ?? throw new DeskException(409, "This break has no investigation to approve.");
        var citations = JsonSerializer.Deserialize<List<StoredCitation>>(investigation.CitationsJson, JsonOptions) ?? [];
        var entry = new GovernanceEntry
        {
            BreakId = id,
            RecordedAt = DateTimeOffset.UtcNow,
            Reviewer = reviewer.Trim(),
            Decision = decision,
            Note = note.Trim(),
            ModelVersion = investigation.ModelVersion,
            PromptVersion = investigation.PromptVersion,
            EvidenceIds = string.Join(",", citations.Select(item => item.EvidenceId)),
            RecommendedAction = investigation.RecommendedAction,
            Confidence = investigation.Confidence,
            InvestigatorProvider = investigation.Provider
        };
        breakCase.Status = decision switch
        {
            DecisionKind.Approve => BreakStatus.Approved,
            DecisionKind.Reject => BreakStatus.Rejected,
            DecisionKind.Return => BreakStatus.Returned,
            _ => throw new DeskException(400, "Decision was not recognised.")
        };
        _db.GovernanceEntries.Add(entry);
        _db.SaveChanges();
        return ToGovernance(entry, breakCase.Title);
    }

    public IReadOnlyList<GovernanceView> Governance(string? breakId)
    {
        var titles = _db.Breaks.AsNoTracking().ToDictionary(item => item.Id, item => item.Title);
        var query = _db.GovernanceEntries.AsNoTracking().AsQueryable();
        if (!string.IsNullOrWhiteSpace(breakId))
        {
            query = query.Where(entry => entry.BreakId == breakId);
        }

        return query
            .AsEnumerable()
            .OrderByDescending(entry => entry.RecordedAt)
            .ThenByDescending(entry => entry.Id)
            .Select(entry => ToGovernance(entry, titles.GetValueOrDefault(entry.BreakId, entry.BreakId)))
            .ToList();
    }

    private static GovernanceView ToGovernance(GovernanceEntry entry, string title) => new(
        entry.Id,
        entry.BreakId,
        title,
        entry.RecordedAt,
        entry.Reviewer,
        entry.Decision.ToString(),
        entry.Note,
        entry.ModelVersion,
        entry.PromptVersion,
        entry.EvidenceIds.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries),
        entry.RecommendedAction.ToString(),
        ActionLabels.For(entry.RecommendedAction),
        entry.Confidence,
        entry.InvestigatorProvider);

    private static QueueItemView ToQueue(
        BreakCase item,
        IReadOnlyDictionary<string, Fund> funds,
        IReadOnlyDictionary<string, StoredInvestigation> investigations)
    {
        investigations.TryGetValue(item.Id, out var investigation);
        var age = BookClock.AsOf - item.OpenedAt;
        if (age < TimeSpan.Zero)
        {
            age = TimeSpan.Zero;
        }

        return new QueueItemView(
            item.Id,
            item.Title,
            item.FundCode,
            funds.TryGetValue(item.FundCode, out var fund) ? fund.Name : item.FundCode,
            item.Type.ToString(),
            item.Severity.ToString(),
            item.Status.ToString(),
            item.BookDate.ToString("yyyy-MM-dd"),
            Ageing.Format(item.OpenedAt, BookClock.AsOf),
            age.TotalHours,
            item.CurrencyFund,
            item.AmountFund,
            item.AmountCustodian,
            item.AmountCustodian - item.AmountFund,
            investigation?.MatcherExact ?? false,
            investigation?.MatcherReason ?? "",
            investigation?.RecommendedAction.ToString() ?? "",
            investigation is null ? "" : ActionLabels.For(investigation.RecommendedAction),
            investigation?.Confidence ?? 0,
            investigation?.Refused ?? false,
            item.DemoCase);
    }

    private static int SeverityRank(string severity) => severity switch
    {
        nameof(Severity.High) => 0,
        nameof(Severity.Medium) => 1,
        _ => 2
    };
}
