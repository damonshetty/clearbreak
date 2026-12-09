using System.Globalization;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Primitives;

namespace ClearBreak.Infrastructure.Investigation;

public sealed class HostedLlmSettings
{
    public const decimal DefaultDailyUsdCap = 1.00m;

    public bool RequestedHosted { get; init; }
    public bool HostedEnabled { get; init; }
    public bool LocalSelected { get; init; }
    public string ProviderName { get; init; } = "Extractive";
    public string Status { get; init; } = "Hosted model is off. The template is the investigator.";
    public string? Endpoint { get; init; }
    public string? Deployment { get; init; }
    public string? ApiKey { get; init; }
    public decimal? InputUsdPerMillion { get; init; }
    public decimal? OutputUsdPerMillion { get; init; }
    public decimal DailyUsdCap { get; init; } = DefaultDailyUsdCap;

    public decimal EstimateUsd(int promptTokens, int completionTokens)
    {
        if (InputUsdPerMillion is null || OutputUsdPerMillion is null)
        {
            return 0m;
        }

        return (promptTokens * InputUsdPerMillion.Value + completionTokens * OutputUsdPerMillion.Value) / 1_000_000m;
    }

    public static HostedLlmSettings ResolveProvider(string provider, Func<string, string?>? readEnv = null) =>
        Resolve(new ProviderOnlyConfiguration(provider), readEnv);

    public static HostedLlmSettings Resolve(IConfiguration configuration, Func<string, string?>? readEnv = null)
    {
        readEnv ??= Environment.GetEnvironmentVariable;
        var provider = configuration["Investigator:Provider"] ?? "Extractive";
        var cap = ReadDecimal(readEnv("AZURE_OPENAI_DAILY_USD_CAP")) ?? DefaultDailyUsdCap;
        if (cap < 0)
        {
            cap = 0;
        }

        if (provider.Equals("Ollama", StringComparison.OrdinalIgnoreCase))
        {
            var model = configuration["Investigator:Ollama:Model"] ?? "llama3.2";
            var endpoint = configuration["Investigator:Ollama:Endpoint"] ?? "http://localhost:11434/v1";
            return new HostedLlmSettings
            {
                LocalSelected = true,
                ProviderName = "ollama:" + model,
                Status = "Local model (Ollama). No hosted charge.",
                Endpoint = endpoint,
                Deployment = model,
                DailyUsdCap = cap
            };
        }

        var requested = provider.Equals("AzureOpenAI", StringComparison.OrdinalIgnoreCase);
        if (!requested)
        {
            if (!provider.Equals("Extractive", StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException(
                    $"Unknown Investigator:Provider '{provider}'. Use Extractive, AzureOpenAI or Ollama.");
            }

            return new HostedLlmSettings
            {
                ProviderName = "Extractive",
                Status = "Hosted model is off. The template is the investigator.",
                DailyUsdCap = cap
            };
        }

        var azureEndpoint = readEnv("AZURE_OPENAI_ENDPOINT")?.Trim();
        var deployment = readEnv("AZURE_OPENAI_DEPLOYMENT")?.Trim();
        var apiKey = readEnv("AZURE_OPENAI_API_KEY")?.Trim();
        var input = ReadDecimal(readEnv("AZURE_OPENAI_INPUT_USD_PER_MILLION"));
        var output = ReadDecimal(readEnv("AZURE_OPENAI_OUTPUT_USD_PER_MILLION"));

        if (string.IsNullOrWhiteSpace(azureEndpoint) ||
            string.IsNullOrWhiteSpace(deployment) ||
            string.IsNullOrWhiteSpace(apiKey))
        {
            return Disabled(
                cap,
                "Azure OpenAI was selected, but AZURE_OPENAI_ENDPOINT, AZURE_OPENAI_DEPLOYMENT and AZURE_OPENAI_API_KEY are not all set. The template is the investigator.");
        }

        if (input is null || output is null || input < 0 || output < 0)
        {
            return Disabled(
                cap,
                "Azure OpenAI token prices are not set (AZURE_OPENAI_INPUT_USD_PER_MILLION and AZURE_OPENAI_OUTPUT_USD_PER_MILLION). A hosted call is not made, because the daily cost cap cannot be checked. The template is the investigator.");
        }

        if (!Uri.TryCreate(azureEndpoint, UriKind.Absolute, out var uri) ||
            uri.Scheme is not ("https" or "http"))
        {
            return Disabled(cap, "AZURE_OPENAI_ENDPOINT is not an absolute http(s) URL. The template is the investigator.");
        }

        return new HostedLlmSettings
        {
            RequestedHosted = true,
            HostedEnabled = true,
            ProviderName = "azure-openai:" + deployment,
            Status = "Hosted model is on. Explanations that fail the guard, or that would pass the daily cost cap, use the template.",
            Endpoint = azureEndpoint,
            Deployment = deployment,
            ApiKey = apiKey,
            InputUsdPerMillion = input,
            OutputUsdPerMillion = output,
            DailyUsdCap = cap
        };
    }

    private static HostedLlmSettings Disabled(decimal cap, string status) => new()
    {
        RequestedHosted = true,
        HostedEnabled = false,
        ProviderName = "Extractive",
        Status = status,
        DailyUsdCap = cap
    };

    private sealed class ProviderOnlyConfiguration : IConfiguration
    {
        private readonly string _provider;

        public ProviderOnlyConfiguration(string provider) => _provider = provider;

        public string? this[string key]
        {
            get => key == "Investigator:Provider" ? _provider : null;
            set => throw new NotSupportedException();
        }

        public IEnumerable<IConfigurationSection> GetChildren() => [];

        public IChangeToken GetReloadToken() => EmptyToken.Instance;

        public IConfigurationSection GetSection(string key) => new EmptySection();

        private sealed class EmptyToken : IChangeToken
        {
            public static readonly EmptyToken Instance = new();
            public bool HasChanged => false;
            public bool ActiveChangeCallbacks => false;
            public IDisposable RegisterChangeCallback(Action<object?> callback, object? state) => NullDisposable.Instance;
        }

        private sealed class NullDisposable : IDisposable
        {
            public static readonly NullDisposable Instance = new();
            public void Dispose()
            {
            }
        }

        private sealed class EmptySection : IConfigurationSection
        {
            public string Key => "";
            public string Path => "";
            public string? Value { get; set; }
            public string? this[string key]
            {
                get => null;
                set { }
            }

            public IEnumerable<IConfigurationSection> GetChildren() => [];
            public IChangeToken GetReloadToken() => EmptyToken.Instance;
            public IConfigurationSection GetSection(string key) => this;
        }
    }

    private static decimal? ReadDecimal(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        return decimal.TryParse(text.Trim(), NumberStyles.Number, CultureInfo.InvariantCulture, out var value)
            ? value
            : null;
    }
}
