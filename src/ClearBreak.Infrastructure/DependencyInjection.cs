using System.ClientModel;
using System.Text.RegularExpressions;
using ClearBreak.Core.Investigation;
using ClearBreak.Infrastructure.Desk;
using ClearBreak.Infrastructure.Investigation;
using ClearBreak.Infrastructure.Matching;
using ClearBreak.Infrastructure.Persistence;
using ClearBreak.Infrastructure.Scoring;
using ClearBreak.Infrastructure.Seeding;
using ClearBreak.Infrastructure.Versioning;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using OpenAI;
using OpenAI.Chat;

namespace ClearBreak.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddClearBreak(this IServiceCollection services, IConfiguration configuration)
    {
        var connectionString = configuration.GetConnectionString("ClearBreak") ?? "Data Source=clearbreak.db";
        EnsureDirectory(connectionString);
        var provider = configuration["Investigator:Provider"] ?? "Extractive";

        services.AddSingleton<AppendOnlyGovernanceInterceptor>();
        services.AddDbContext<ClearBreakDb>((sp, options) =>
        {
            options.UseSqlite(connectionString);
            options.AddInterceptors(sp.GetRequiredService<AppendOnlyGovernanceInterceptor>());
        });

        var config = VersionedAssets.ScorerConfig();
        services.AddSingleton(config);
        services.AddSingleton<IBreakMatcher, DeterministicMatcher>();
        services.AddSingleton<IEvidenceRetriever, EvidenceRetriever>();
        services.AddSingleton<IBreakScorer>(_ => new MlNetBreakScorer(SyntheticBookFactory.Create().Breaks, config));
        RegisterInvestigator(services, configuration, provider);
        services.AddSingleton<InvestigationPipeline>();
        services.AddScoped<DatabaseSeeder>();
        services.AddScoped<IBreakDesk, BreakDesk>();
        services.AddHostedService<SeedHostedService>();
        return services;
    }

    private static void RegisterInvestigator(IServiceCollection services, IConfiguration configuration, string provider)
    {
        if (provider.Equals("Extractive", StringComparison.OrdinalIgnoreCase))
        {
            services.AddSingleton<IInvestigator, ExtractiveInvestigator>();
            return;
        }

        if (provider.Equals("AzureOpenAI", StringComparison.OrdinalIgnoreCase))
        {
            var endpoint = configuration["Investigator:AzureOpenAI:Endpoint"];
            var deployment = configuration["Investigator:AzureOpenAI:Deployment"];
            var apiKey = Environment.GetEnvironmentVariable("AZURE_OPENAI_API_KEY");
            if (string.IsNullOrWhiteSpace(endpoint) || string.IsNullOrWhiteSpace(deployment) || string.IsNullOrWhiteSpace(apiKey))
            {
                throw new InvalidOperationException(
                    "Azure OpenAI is selected. Set Investigator:AzureOpenAI:Endpoint, Investigator:AzureOpenAI:Deployment, and the AZURE_OPENAI_API_KEY environment variable. Do not put the key in a config file.");
            }

            services.AddSingleton<IChatClient>(_ => CreateChatClient(deployment, apiKey, endpoint));
            services.AddSingleton<IInvestigator>(sp => new ChatInvestigator(
                sp.GetRequiredService<IChatClient>(),
                VersionedAssets.Prompt(),
                "azure-openai:" + deployment));
            return;
        }

        if (provider.Equals("Ollama", StringComparison.OrdinalIgnoreCase))
        {
            var endpoint = configuration["Investigator:Ollama:Endpoint"] ?? "http://localhost:11434/v1";
            var model = configuration["Investigator:Ollama:Model"] ?? "llama3.2";
            services.AddSingleton<IChatClient>(_ => CreateChatClient(model, "ollama", endpoint));
            services.AddSingleton<IInvestigator>(sp => new ChatInvestigator(
                sp.GetRequiredService<IChatClient>(),
                VersionedAssets.Prompt(),
                "ollama:" + model));
            return;
        }

        throw new InvalidOperationException(
            $"Unknown Investigator:Provider '{provider}'. Use Extractive, AzureOpenAI or Ollama.");
    }

    private static IChatClient CreateChatClient(string model, string apiKey, string endpoint)
    {
        var chat = new ChatClient(
            model,
            new ApiKeyCredential(apiKey),
            new OpenAIClientOptions { Endpoint = new Uri(endpoint) });
        return chat.AsIChatClient();
    }

    private static void EnsureDirectory(string connectionString)
    {
        var match = Regex.Match(connectionString, @"Data Source=([^;]+)", RegexOptions.IgnoreCase);
        if (!match.Success)
        {
            return;
        }

        var path = match.Groups[1].Value.Trim();
        if (path.Equals(":memory:", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        var directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }
    }
}
