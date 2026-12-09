using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ClearBreak.Infrastructure.Scoring;

namespace ClearBreak.Infrastructure.Versioning;

public static class VersionedAssets
{
    public const string PromptVersion = "investigator.v1";
    public const string PromptResource = "investigator.v1.md";
    public const string ScorerResource = "scorer.v1.json";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true
    };

    public static string Prompt() => Read(PromptResource);

    public static string PromptSha256() => Sha256(Prompt());

    public static string Sha256(string text)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(text));
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    public static string PromptPin() => PromptVersion + "@" + PromptSha256()[..12];

    public static ScorerConfig ScorerConfig()
    {
        var config = JsonSerializer.Deserialize<ScorerConfig>(Read(ScorerResource), JsonOptions)
            ?? throw new InvalidOperationException("Scorer config could not be read.");
        if (config.AutoMatchPrecisionMin is < 0 or > 1)
        {
            throw new InvalidOperationException("autoMatchPrecisionMin must be between 0 and 1.");
        }

        return config;
    }

    public static string Read(string logicalName)
    {
        var assembly = typeof(VersionedAssets).Assembly;
        using var stream = assembly.GetManifestResourceStream(logicalName)
            ?? throw new InvalidOperationException($"Embedded asset '{logicalName}' was not found.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
