using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using FinanceApp.Application.Abstractions;
using FinanceApp.Domain.Analytics;
using FinanceApp.Domain.Entities;
using FinanceApp.Domain.Enums;
using FinanceApp.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace FinanceApp.Infrastructure.Services;

/// <summary>
/// Reconstructs investment positions from transactions and investment events using
/// weighted average price (preço médio ponderado — Brazilian IR standard).
/// </summary>
public sealed class CustodyService(FinanceDbContext dbContext, IClock clock) : ICustodyService
{
    public async Task RecalculatePositionAsync(Guid userId, Guid investmentId, CancellationToken ct)
    {
        var investment = await dbContext.Investments
            .FirstOrDefaultAsync(x => x.UserId == userId && x.Id == investmentId, ct)
            ?? throw new KeyNotFoundException("Investimento não encontrado.");

        var position = PositionLedger.Replay(await LoadLedgerAsync(investment, ct));
        investment.UpdatePosition(position.Quantity, Math.Round(position.AveragePrice, 4));
        await dbContext.SaveChangesAsync(ct);
    }

    public async Task<InvestmentEvent?> AddMissingPositionEventAsync(Investment investment, CancellationToken ct)
    {
        if (investment.IsWatchlist)
            return null;

        var ledger = await LoadLedgerAsync(investment, ct);
        var position = PositionLedger.Replay(ledger);
        var sameAverage = investment.Quantity == 0 || Math.Round(position.AveragePrice, 4) == investment.AveragePrice;
        if (position.Quantity == investment.Quantity && sameAverage)
            return null;

        var quantityDelta = investment.Quantity - position.Quantity;
        var costDelta = investment.TotalInvested - position.Cost;
        var missing = ledger.Any(x => x.Kind != LedgerEntryKind.Yield)
            ? InvestmentEvent.Adjustment(investment.UserId, investment.Id, clock.Today(), quantityDelta, costDelta)
            : InvestmentEvent.Opening(
                investment.UserId,
                investment.Id,
                investment.PurchaseDate ?? DateOnly.FromDateTime(investment.CreatedAt.UtcDateTime),
                quantityDelta,
                costDelta);
        dbContext.InvestmentEvents.Add(missing);
        return missing;
    }

    private async Task<IReadOnlyList<LedgerEntry>> LoadLedgerAsync(Investment investment, CancellationToken ct)
    {
        var transactions = await dbContext.Transactions
            .Where(x => x.UserId == investment.UserId && x.InvestmentId == investment.Id && !x.IsDeleted)
            .ToListAsync(ct);
        var events = await dbContext.InvestmentEvents
            .Where(x => x.UserId == investment.UserId && x.InvestmentId == investment.Id)
            .ToListAsync(ct);
        return PositionLedger.Build(transactions, events);
    }

    public async Task RecalculateAllPositionsAsync(Guid userId, CancellationToken ct)
    {
        var investmentIds = await dbContext.Investments
            .Where(x => x.UserId == userId && x.IsActive)
            .Select(x => x.Id)
            .ToListAsync(ct);

        foreach (var id in investmentIds)
        {
            await RecalculatePositionAsync(userId, id, ct);
        }
    }

    public async Task<decimal> GetAccumulatedYieldAsync(Guid userId, Guid investmentId, CancellationToken ct)
    {
        return await dbContext.Transactions
            .Where(x => x.UserId == userId
                && x.InvestmentId == investmentId
                && !x.IsDeleted
                && x.Status == TransactionStatuses.Confirmed
                && x.TransactionType == TransactionTypes.InvestmentYield)
            .SumAsync(x => x.AmountActual ?? x.AmountExpected ?? 0m, ct);
    }

    public async Task<decimal?> GetHistoricalAnnualReturnAsync(Guid userId, Guid investmentId, CancellationToken ct)
    {
        var snapshots = await dbContext.InvestmentSnapshots
            .Where(x => x.UserId == userId && x.InvestmentId == investmentId)
            .OrderBy(x => x.SnapshotDate)
            .ToListAsync(ct);

        if (snapshots.Count < 2)
            return null;

        var first = snapshots.First();
        var last = snapshots.Last();
        var days = last.SnapshotDate.DayNumber - first.SnapshotDate.DayNumber;

        if (days < 30 || first.Value <= 0)
            return null;

        // Annualized return: (Vf / Vi)^(365/days) - 1
        var ratio = (double)(last.Value / first.Value);
        var annualReturn = Math.Pow(ratio, 365.0 / days) - 1.0;

        return (decimal)Math.Round(annualReturn, 6);
    }
}
