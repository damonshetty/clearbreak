using ClearBreak.Core.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace ClearBreak.Infrastructure.Persistence;

public sealed class AppendOnlyGovernanceInterceptor : SaveChangesInterceptor
{
    public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
    {
        Guard(eventData.Context);
        return base.SavingChanges(eventData, result);
    }

    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData,
        InterceptionResult<int> result,
        CancellationToken cancellationToken = default)
    {
        Guard(eventData.Context);
        return base.SavingChangesAsync(eventData, result, cancellationToken);
    }

    private static void Guard(DbContext? context)
    {
        if (context is null)
        {
            return;
        }

        foreach (var entry in context.ChangeTracker.Entries<GovernanceEntry>())
        {
            if (entry.State is EntityState.Modified or EntityState.Deleted)
            {
                throw new InvalidOperationException("The governance log is append-only.");
            }
        }
    }
}

public sealed class ClearBreakDb : DbContext
{
    public ClearBreakDb(DbContextOptions<ClearBreakDb> options) : base(options)
    {
    }

    public DbSet<Fund> Funds => Set<Fund>();
    public DbSet<LedgerRow> LedgerRows => Set<LedgerRow>();
    public DbSet<CorporateAction> CorporateActions => Set<CorporateAction>();
    public DbSet<RunbookParagraph> Runbook => Set<RunbookParagraph>();
    public DbSet<BreakCase> Breaks => Set<BreakCase>();
    public DbSet<StoredInvestigation> Investigations => Set<StoredInvestigation>();
    public DbSet<GovernanceEntry> GovernanceEntries => Set<GovernanceEntry>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Fund>().HasKey(fund => fund.Code);
        modelBuilder.Entity<LedgerRow>().HasKey(row => row.Id);
        modelBuilder.Entity<CorporateAction>().HasKey(entry => entry.Id);
        modelBuilder.Entity<RunbookParagraph>().HasKey(paragraph => paragraph.Id);
        modelBuilder.Entity<BreakCase>().HasKey(item => item.Id);
        modelBuilder.Entity<StoredInvestigation>().HasKey(item => item.BreakId);
        modelBuilder.Entity<GovernanceEntry>().HasKey(entry => entry.Id);
        modelBuilder.Entity<GovernanceEntry>().Property(entry => entry.Id).ValueGeneratedOnAdd();

        modelBuilder.Entity<LedgerRow>().Property(row => row.Source).HasConversion<string>();
        modelBuilder.Entity<LedgerRow>().Property(row => row.LineType).HasConversion<string>();
        modelBuilder.Entity<CorporateAction>().Property(entry => entry.ActionType).HasConversion<string>();
        modelBuilder.Entity<BreakCase>().Property(item => item.Type).HasConversion<string>();
        modelBuilder.Entity<BreakCase>().Property(item => item.Severity).HasConversion<string>();
        modelBuilder.Entity<BreakCase>().Property(item => item.Status).HasConversion<string>();
        modelBuilder.Entity<BreakCase>().Property(item => item.SeedCause).HasConversion<string>();
        modelBuilder.Entity<BreakCase>().Property(item => item.ExpectedAction).HasConversion<string>();
        modelBuilder.Entity<StoredInvestigation>().Property(item => item.RecommendedAction).HasConversion<string>();
        modelBuilder.Entity<StoredInvestigation>().Property(item => item.ScorerAction).HasConversion<string>();
        modelBuilder.Entity<GovernanceEntry>().Property(entry => entry.Decision).HasConversion<string>();
        modelBuilder.Entity<GovernanceEntry>().Property(entry => entry.RecommendedAction).HasConversion<string>();
    }
}
