namespace FinanceApp.Domain.Entities;

/// <summary>
/// A split or reverse split published by the quote source, shared by all users. It is never applied by itself:
/// the person confirms it by registering the split on the asset.
/// </summary>
public sealed class MarketSplit
{
    public string Symbol { get; private set; } = string.Empty;
    public DateOnly ExDate { get; private set; }

    /// <summary>Shares after the event for each share before it: 10 for a 1:10 split, 0.1 for a 10:1 reverse split.</summary>
    public decimal Factor { get; private set; }

    private MarketSplit() { }

    public MarketSplit(string symbol, DateOnly exDate, decimal factor)
    {
        if (factor <= 0)
            throw new ArgumentOutOfRangeException(nameof(factor), "Split factor must be positive.");
        Symbol = symbol;
        ExDate = exDate;
        Factor = factor;
    }

    public void Update(decimal factor) => Factor = factor > 0 ? factor : Factor;
}
