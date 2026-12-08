using System.Globalization;
using ClearBreak.Core.Domain;
using ClearBreak.Core.Investigation;
using Microsoft.ML;
using Microsoft.ML.Data;

namespace ClearBreak.Infrastructure.Scoring;

public sealed class ScorerConfig
{
    public string ModelVersion { get; set; } = "mlnet-sdca-mc-1.0.0";
    public string Algorithm { get; set; } = "SdcaMaximumEntropy";
    public int Seed { get; set; } = 42;
    public int CrossValidationFolds { get; set; } = 5;
    public double HeldOutTestFraction { get; set; } = 0.25;
    public double AutoMatchPrecisionMin { get; set; } = 0.95;
    public string[] Features { get; set; } = [];
    public string[] Labels { get; set; } = [];
    public string Notes { get; set; } = "";
}

public static class BreakFeatures
{
    public static readonly string[] Names =
    [
        nameof(BreakFeatureRow.TypeCash),
        nameof(BreakFeatureRow.TypeStock),
        nameof(BreakFeatureRow.TypeNav),
        nameof(BreakFeatureRow.LogAmountDelta),
        nameof(BreakFeatureRow.LogQtyDelta),
        nameof(BreakFeatureRow.AbsPriceDelta),
        nameof(BreakFeatureRow.AccountMismatch),
        nameof(BreakFeatureRow.CurrencyMismatch),
        nameof(BreakFeatureRow.ValueDateGap),
        nameof(BreakFeatureRow.OneSided),
        nameof(BreakFeatureRow.AgeingDays)
    ];

    public static BreakFeatureRow From(BreakCase breakCase) => From(breakCase.ToFacts(), breakCase.SeedCause.ToString());

    public static BreakFeatureRow From(BreakFacts facts, string label)
    {
        var ageDays = Math.Max(0, (BookClock.AsOf - facts.OpenedAt).TotalDays);
        return new BreakFeatureRow
        {
            TypeCash = facts.Type == BreakType.Cash ? 1f : 0f,
            TypeStock = facts.Type == BreakType.Stock ? 1f : 0f,
            TypeNav = facts.Type == BreakType.Nav ? 1f : 0f,
            LogAmountDelta = (float)Math.Log10(1d + (double)facts.AmountDelta),
            LogQtyDelta = (float)Math.Log10(1d + (double)Math.Abs(facts.QuantityFund - facts.QuantityCustodian)),
            AbsPriceDelta = (float)Math.Abs(facts.PriceFund - facts.PriceCustodian),
            AccountMismatch = facts.AccountsDiffer ? 1f : 0f,
            CurrencyMismatch = facts.CurrenciesDiffer ? 1f : 0f,
            ValueDateGap = facts.ValueDateGapDays,
            OneSided = facts.OneSided ? 1f : 0f,
            AgeingDays = (float)ageDays,
            Label = label
        };
    }
}

public sealed class BreakFeatureRow
{
    public float TypeCash { get; set; }
    public float TypeStock { get; set; }
    public float TypeNav { get; set; }
    public float LogAmountDelta { get; set; }
    public float LogQtyDelta { get; set; }
    public float AbsPriceDelta { get; set; }
    public float AccountMismatch { get; set; }
    public float CurrencyMismatch { get; set; }
    public float ValueDateGap { get; set; }
    public float OneSided { get; set; }
    public float AgeingDays { get; set; }
    public string Label { get; set; } = "";
}

public sealed class CausePrediction
{
    [ColumnName("PredictedLabel")]
    public string PredictedLabel { get; set; } = "";

    public float[] Score { get; set; } = [];
}

public sealed class ClassCount
{
    public string Cause { get; init; } = "";
    public int Support { get; init; }
    public int Correct { get; init; }

    public double Recall => Support == 0 ? 0 : (double)Correct / Support;
}

public sealed class SliceMetrics
{
    public int Count { get; init; }
    public int Correct { get; init; }
    public int AutoMatchRecommendations { get; init; }
    public int AutoMatchTruePositives { get; init; }
    public int FalseAutoMatches { get; init; }
    public IReadOnlyList<string> Ids { get; init; } = [];
    public IReadOnlyList<ClassCount> PerClass { get; init; } = [];

    public double MicroAccuracy => Count == 0 ? 0 : (double)Correct / Count;

    public double? AutoMatchPrecision =>
        AutoMatchRecommendations == 0 ? null : (double)AutoMatchTruePositives / AutoMatchRecommendations;

    public double FalseAutoMatchRate => Count == 0 ? 0 : (double)FalseAutoMatches / Count;

    public double MacroRecall
    {
        get
        {
            var present = PerClass.Where(item => item.Support > 0).ToList();
            return present.Count == 0 ? 0 : present.Average(item => item.Recall);
        }
    }
}

public sealed class ScorerEvaluation
{
    public required SliceMetrics InSample { get; init; }
    public required SliceMetrics HeldOut { get; init; }
    public required SliceMetrics OutOfFold { get; init; }
    public required string HeroId { get; init; }
    public required string HeroPredictedCause { get; init; }
    public required string HeroSuggestedAction { get; init; }
    public string? HeroHeldOutPredictedCause { get; init; }
    public bool HeroWasHeldOut { get; init; }
}

public sealed class MlNetBreakScorer : IBreakScorer
{
    private readonly MLContext _ml;
    private readonly PredictionEngine<BreakFeatureRow, CausePrediction> _engine;
    private readonly object _gate = new();

    public MlNetBreakScorer(IEnumerable<BreakCase> training, ScorerConfig config)
    {
        Config = config;
        _ml = new MLContext(seed: config.Seed);
        var rows = training.Select(BreakFeatures.From).ToList();
        if (rows.Count == 0)
        {
            throw new InvalidOperationException("The scorer needs at least one training row.");
        }

        var model = BuildPipeline().Fit(_ml.Data.LoadFromEnumerable(rows));
        _engine = _ml.Model.CreatePredictionEngine<BreakFeatureRow, CausePrediction>(model);
    }

    public ScorerConfig Config { get; }
    public string ModelVersion => Config.ModelVersion;

    public ScoreResult Score(BreakFacts facts)
    {
        // The label is not a feature. A known key keeps MapValueToKey from failing at prediction time.
        var row = BreakFeatures.From(facts, BreakCause.ExactKeyMatch.ToString());
        CausePrediction prediction;
        lock (_gate)
        {
            prediction = _engine.Predict(row);
        }

        var causeName = prediction.PredictedLabel ?? "";
        var action = Enum.TryParse<BreakCause>(causeName, out var cause)
            ? ActionLabels.ForCause(cause)
            : RecommendedAction.LeaveOpen;
        var confidence = prediction.Score is { Length: > 0 } scores ? scores.Max() : 0d;
        return new ScoreResult
        {
            PredictedCause = causeName,
            Confidence = confidence,
            SuggestedAction = action
        };
    }

    public ScorerEvaluation Evaluate(IReadOnlyList<BreakCase> breaks)
    {
        var hero = breaks.Single(item => item.DemoCase);
        var heroScore = Score(hero.ToFacts());
        var heldOut = EvaluateHeldOut(breaks, Config, hero.Id);
        return new ScorerEvaluation
        {
            InSample = ScoreSlice(this, breaks),
            HeldOut = heldOut.Metrics,
            OutOfFold = EvaluateOutOfFold(breaks, Config),
            HeroId = hero.Id,
            HeroPredictedCause = heroScore.PredictedCause,
            HeroSuggestedAction = heroScore.SuggestedAction.ToString(),
            HeroHeldOutPredictedCause = heldOut.HeroPrediction,
            HeroWasHeldOut = heldOut.HeroWasHeldOut
        };
    }

    private static (SliceMetrics Metrics, string? HeroPrediction, bool HeroWasHeldOut) EvaluateHeldOut(
        IReadOnlyList<BreakCase> breaks,
        ScorerConfig config,
        string heroId)
    {
        var holdout = StratifiedHoldout(breaks, config.Seed, config.HeldOutTestFraction);
        var train = breaks.Where(item => !holdout.Contains(item.Id)).ToList();
        var test = breaks.Where(item => holdout.Contains(item.Id)).ToList();
        var model = new MlNetBreakScorer(train, config);
        var hero = test.FirstOrDefault(item => item.Id == heroId);
        var heroPrediction = hero is null ? null : model.Score(hero.ToFacts()).PredictedCause;
        return (ScoreSlice(model, test), heroPrediction, hero is not null);
    }

    private static SliceMetrics EvaluateOutOfFold(IReadOnlyList<BreakCase> breaks, ScorerConfig config)
    {
        var folds = StratifiedFolds(breaks, config.Seed, config.CrossValidationFolds);
        var predictions = new List<(BreakCase Item, ScoreResult Score)>();
        for (var fold = 0; fold < config.CrossValidationFolds; fold++)
        {
            var test = breaks.Where(item => folds[item.Id] == fold).ToList();
            if (test.Count == 0)
            {
                continue;
            }

            var train = breaks.Where(item => folds[item.Id] != fold).ToList();
            var model = new MlNetBreakScorer(train, config);
            foreach (var item in test)
            {
                predictions.Add((item, model.Score(item.ToFacts())));
            }
        }

        return FromPredictions(predictions);
    }

    private static SliceMetrics ScoreSlice(MlNetBreakScorer model, IReadOnlyList<BreakCase> rows) =>
        FromPredictions(rows.Select(item => (item, model.Score(item.ToFacts()))).ToList());

    private static SliceMetrics FromPredictions(IReadOnlyList<(BreakCase Item, ScoreResult Score)> predictions)
    {
        var perClass = predictions
            .GroupBy(item => item.Item.SeedCause.ToString())
            .OrderBy(group => group.Key, StringComparer.Ordinal)
            .Select(group => new ClassCount
            {
                Cause = group.Key,
                Support = group.Count(),
                Correct = group.Count(item => item.Score.PredictedCause == item.Item.SeedCause.ToString())
            })
            .ToList();

        var auto = predictions.Where(item => item.Score.SuggestedAction == RecommendedAction.AutoMatch).ToList();
        return new SliceMetrics
        {
            Count = predictions.Count,
            Correct = predictions.Count(item => item.Score.PredictedCause == item.Item.SeedCause.ToString()),
            AutoMatchRecommendations = auto.Count,
            AutoMatchTruePositives = auto.Count(item => item.Item.ExpectedAction == RecommendedAction.AutoMatch),
            FalseAutoMatches = auto.Count(item => item.Item.ExpectedAction != RecommendedAction.AutoMatch),
            Ids = predictions.Select(item => item.Item.Id).OrderBy(id => id, StringComparer.Ordinal).ToList(),
            PerClass = perClass
        };
    }

    private IEstimator<ITransformer> BuildPipeline() =>
        _ml.Transforms.Conversion.MapValueToKey("LabelKey", nameof(BreakFeatureRow.Label))
            .Append(_ml.Transforms.Concatenate("Features", BreakFeatures.Names))
            .Append(_ml.MulticlassClassification.Trainers.SdcaMaximumEntropy("LabelKey", "Features"))
            .Append(_ml.Transforms.Conversion.MapKeyToValue("PredictedLabel"));

    private static HashSet<string> StratifiedHoldout(IReadOnlyList<BreakCase> breaks, int seed, double fraction)
    {
        var random = new Random(seed);
        var holdout = new HashSet<string>(StringComparer.Ordinal);
        foreach (var group in breaks.GroupBy(item => item.SeedCause).OrderBy(group => group.Key.ToString(), StringComparer.Ordinal))
        {
            var ordered = group.OrderBy(item => item.Id, StringComparer.Ordinal).ToList();
            Shuffle(ordered, random);
            var take = (int)Math.Round(ordered.Count * fraction, MidpointRounding.AwayFromZero);
            take = Math.Clamp(take, 1, ordered.Count - 1);
            foreach (var item in ordered.Take(take))
            {
                holdout.Add(item.Id);
            }
        }

        return holdout;
    }

    private static Dictionary<string, int> StratifiedFolds(IReadOnlyList<BreakCase> breaks, int seed, int folds)
    {
        var random = new Random(seed);
        var assignment = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var group in breaks.GroupBy(item => item.SeedCause).OrderBy(group => group.Key.ToString(), StringComparer.Ordinal))
        {
            var ordered = group.OrderBy(item => item.Id, StringComparer.Ordinal).ToList();
            Shuffle(ordered, random);
            for (var i = 0; i < ordered.Count; i++)
            {
                assignment[ordered[i].Id] = i % folds;
            }
        }

        return assignment;
    }

    private static void Shuffle<T>(IList<T> values, Random random)
    {
        for (var i = values.Count - 1; i > 0; i--)
        {
            var j = random.Next(i + 1);
            (values[i], values[j]) = (values[j], values[i]);
        }
    }
}

public static class MetricFormat
{
    public static string Rate(int numerator, int denominator) =>
        denominator == 0
            ? "n/a"
            : string.Create(CultureInfo.InvariantCulture, $"{numerator}/{denominator} ({(double)numerator / denominator:0.0000})");
}
