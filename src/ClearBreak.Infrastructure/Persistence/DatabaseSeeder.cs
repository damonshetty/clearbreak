using ClearBreak.Infrastructure.Investigation;
using ClearBreak.Infrastructure.Seeding;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace ClearBreak.Infrastructure.Persistence;

public sealed class DatabaseSeeder
{
    private readonly ClearBreakDb _db;
    private readonly InvestigationPipeline _pipeline;

    public DatabaseSeeder(ClearBreakDb db, InvestigationPipeline pipeline)
    {
        _db = db;
        _pipeline = pipeline;
    }

    public async Task SeedAsync(CancellationToken cancellationToken)
    {
        await _db.Database.EnsureCreatedAsync(cancellationToken);
        var book = SyntheticBookFactory.Create();
        if (!await _db.Breaks.AnyAsync(cancellationToken))
        {
            _db.Funds.AddRange(book.Funds);
            _db.LedgerRows.AddRange(book.Ledger);
            _db.CorporateActions.AddRange(book.Diary);
            _db.Runbook.AddRange(book.Runbook);
            _db.Breaks.AddRange(book.Breaks);
            await _db.SaveChangesAsync(cancellationToken);
        }

        var investigated = await _db.Investigations.Select(item => item.BreakId).ToListAsync(cancellationToken);
        var pending = book.Breaks.Where(item => !investigated.Contains(item.Id)).ToList();
        foreach (var breakCase in pending)
        {
            _db.Investigations.Add(await _pipeline.InvestigateAsync(breakCase, book, cancellationToken));
        }

        if (pending.Count > 0)
        {
            await _db.SaveChangesAsync(cancellationToken);
        }
    }
}

public sealed class SeedHostedService : IHostedService
{
    private readonly IServiceScopeFactory _scopeFactory;

    public SeedHostedService(IServiceScopeFactory scopeFactory) => _scopeFactory = scopeFactory;

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        using var scope = _scopeFactory.CreateScope();
        var seeder = scope.ServiceProvider.GetRequiredService<DatabaseSeeder>();
        await seeder.SeedAsync(cancellationToken);
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
