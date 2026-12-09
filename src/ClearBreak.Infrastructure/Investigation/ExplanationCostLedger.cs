namespace ClearBreak.Infrastructure.Investigation;

public sealed class ExplanationCostLedger
{
    private readonly object _gate = new();
    private readonly List<CostEntry> _entries = [];
    private int _uncostedCalls;

    public decimal SpentOn(DateOnly day)
    {
        lock (_gate)
        {
            return _entries.Where(entry => entry.Day == day).Sum(entry => entry.Usd);
        }
    }

    public bool CapReached(DateOnly day, decimal cap)
    {
        lock (_gate)
        {
            return _uncostedCalls > 0 || SpentOnUnlocked(day) >= cap;
        }
    }

    public void Add(DateOnly day, decimal usd)
    {
        lock (_gate)
        {
            _entries.Add(new CostEntry(day, usd));
        }
    }

    public void AddUncosted()
    {
        lock (_gate)
        {
            _uncostedCalls++;
        }
    }

    private decimal SpentOnUnlocked(DateOnly day) =>
        _entries.Where(entry => entry.Day == day).Sum(entry => entry.Usd);

    private readonly record struct CostEntry(DateOnly Day, decimal Usd);
}
