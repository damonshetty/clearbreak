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
using Microsoft.Extensions.Logging;

namespace ClearBreak.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddClearBreak(this IServiceCollection services, IConfiguration configuration)
    {
        var connectionString = configuration.GetConnectionString("ClearBreak") ?? "Data Source=clearbreak.db";
        EnsureDirectory(connectionString);
        var settings = HostedLlmSettings.Resolve(configuration);

        services.AddSingleton(settings);
        services.AddSingleton<ExplanationCostLedger>();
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
        RegisterInvestigator(services, settings);
        services.AddSingleton<InvestigationPipeline>();
        services.AddScoped<DatabaseSeeder>();
        services.AddScoped<IBreakDesk, BreakDesk>();
        services.AddHostedService<SeedHostedService>();
        return services;
    }

    private static void RegisterInvestigator(IServiceCollection services, HostedLlmSettings settings)
    {
        if (settings.HostedEnabled)
        {
            services.AddSingleton<IChatClient>(_ => CreateChatClient(settings.Deployment!, settings.ApiKey!, settings.Endpoint!));
            services.AddSingleton<IInvestigator>(sp => BuildGrounded(sp, settings, enforceCostCap: true));
            return;
        }

        if (settings.LocalSelected)
        {
            services.AddSingleton<IChatClient>(_ => CreateChatClient(settings.Deployment!, "ollama", settings.Endpoint!));
            services.AddSingleton<IInvestigator>(sp => BuildGrounded(sp, settings, enforceCostCap: false));
            return;
        }

        services.AddSingleton<IInvestigator>(sp =>
        {
            if (settings.RequestedHosted)
            {
                sp.GetRequiredService<ILoggerFactory>()
                    .CreateLogger("ClearBreak.Investigator")
                    .LogWarning("{Status}", settings.Status);
            }

            return new ExtractiveInvestigator();
        });
    }

    private static GroundedChatInvestigator BuildGrounded(
        IServiceProvider services,
        HostedLlmSettings settings,
        bool enforceCostCap)
    {
        var chat = new ChatInvestigator(
            services.GetRequiredService<IChatClient>(),
            VersionedAssets.Prompt(),
            settings.ProviderName);
        return new GroundedChatInvestigator(
            chat,
            services.GetRequiredService<ExplanationCostLedger>(),
            settings,
            services.GetRequiredService<ILoggerFactory>().CreateLogger<GroundedChatInvestigator>(),
            enforceCostCap);
    }

    private static IChatClient CreateChatClient(string model, string apiKey, string endpoint) =>
        OpenAiChat.Create(model, apiKey, endpoint);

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
