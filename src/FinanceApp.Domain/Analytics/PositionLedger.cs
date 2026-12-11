using FinanceApp.Domain.Entities;
using FinanceApp.Domain.Enums;

namespace FinanceApp.Domain.Analytics;

public enum LedgerEntryKind { Opening, Adjustment, Split, Buy, Sell, Yield }

/// <param name="Quantity">Units traded, or the quantity delta of an opening or adjustment.</param>
/// <param name="Amount">Cost delta, gross trade value (quantity × price) or gross yield.</param>
/// <param name="Cash">Money that moved in the account, net of fees and taxes; 0 for events.</param>
/// <param name="Costs">Fees and taxes registered on the operation.</param>
public sealed record LedgerEntry(
    DateOnly Date,
    DateTimeOffset RecordedAt,
    LedgerEntryKind Kind,
    decimal Quantity,
    decimal Amount,
    decimal Cash = 0m,
    decimal Costs = 0m,
    decimal SplitFactor = 1m);

public readonly record struct Position(decimal Quantity, decimal Cost)
{
    public decimal AveragePrice => Quantity > 0 ? Cost / Quantity : 0m;
}

/// <summary>
/// Single source of truth for positions: confirmed transactions plus investment events, replayed
/// with the Brazilian weighted average price (a sale never changes the average).
/// </summary>
public static class PositionLedger
{
    public static IReadOnlyList<LedgerEntry> Build(IEnumerable<Transaction> transactions, IEnumerable<InvestmentEvent> events)
    {
        var entries = transactions
            .Where(x => !x.IsDeleted && x.Status == TransactionStatuses.Confirmed)
            .Select(FromTransaction)
            .OfType<LedgerEntry>()
            .ToList();

        // An asset registered today may receive older operations later. The opening has to precede them,
        // otherwise an old sale would be applied to an empty position.
        var firstOperation = entries.Count == 0 ? DateOnly.MaxValue : entries.Min(x => x.Date);
        entries.AddRange(events.Select(x => FromEvent(x, firstOperation)));

        return entries
            .OrderBy(x => x.Date)
            .ThenBy(x => x.Kind == LedgerEntryKind.Opening ? 0 : 1)
            .ThenBy(x => x.RecordedAt)
            .ToList();
    }

    public static Position Replay(IEnumerable<LedgerEntry> entries) =>
        entries.Aggregate(default(Position), Apply);

    public static Position Apply(Position position, LedgerEntry entry)
    {
        switch (entry.Kind)
        {
            case LedgerEntryKind.Opening:
            case LedgerEntryKind.Adjustment:
            case LedgerEntryKind.Buy:
                return new Position(position.Quantity + entry.Quantity, position.Cost + entry.Amount);
            case LedgerEntryKind.Split:
                return position with { Quantity = position.Quantity * entry.SplitFactor };
            case LedgerEntryKind.Sell:
                var remaining = position.Quantity - entry.Quantity;
                return remaining <= 0 ? default : new Position(remaining, remaining * position.AveragePrice);
            default:
                return position;
        }
    }

    private static LedgerEntry? FromTransaction(Transaction x)
    {
        var quantity = x.InvestmentQuantity ?? 0m;
        var trade = quantity * (x.UnitPrice ?? 0m);
        var costs = (x.FeesAmount ?? 0m) + (x.TaxesAmount ?? 0m);
        return x.TransactionType switch
        {
            TransactionTypes.InvestmentBuy => new(x.CompetenceDate, x.CreatedAt, LedgerEntryKind.Buy, quantity, trade, x.EffectiveAmount, costs),
            TransactionTypes.InvestmentSell => new(x.CompetenceDate, x.CreatedAt, LedgerEntryKind.Sell, quantity, trade, x.EffectiveAmount, costs),
            TransactionTypes.InvestmentYield => new(x.CompetenceDate, x.CreatedAt, LedgerEntryKind.Yield, 0m, x.EffectiveAmount + costs, x.EffectiveAmount, costs),
            _ => null
        };
    }

    private static LedgerEntry FromEvent(InvestmentEvent x, DateOnly firstOperation) => x.EventType switch
    {
        InvestmentEventTypes.Opening => new(x.EventDate < firstOperation ? x.EventDate : firstOperation, x.CreatedAt, LedgerEntryKind.Opening, x.QuantityDelta, x.CostDelta),
        InvestmentEventTypes.Adjustment => new(x.EventDate, x.CreatedAt, LedgerEntryKind.Adjustment, x.QuantityDelta, x.CostDelta),
        InvestmentEventTypes.Split => new(x.EventDate, x.CreatedAt, LedgerEntryKind.Split, 0m, 0m, SplitFactor: x.SplitFactor ?? 1m),
        _ => throw new InvalidOperationException($"Unknown investment event type '{x.EventType}'.")
    };
}
