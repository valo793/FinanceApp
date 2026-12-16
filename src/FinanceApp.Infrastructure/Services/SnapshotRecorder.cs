using FinanceApp.Application.Abstractions;
using FinanceApp.Domain.Entities;
using FinanceApp.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace FinanceApp.Infrastructure.Services;

/// <summary>
/// Records the balance of every active account and the value of every held investment for today (São Paulo date),
/// as the worker sees them; a later run the same day updates that day's row. Days that were missed stay missing:
/// the past is never estimated and written down as if it had been observed. The analytics engine rebuilds the
/// past from the ledger and market prices instead.
/// </summary>
public sealed class SnapshotRecorder(FinanceDbContext dbContext, IClock clock, ILogger<SnapshotRecorder> logger)
{
    /// <returns>How many users were recorded.</returns>
    public async Task<int> RecordTodayAsync(CancellationToken cancellationToken)
    {
        var today = clock.Today();
        var users = await dbContext.Users
            .Where(x => x.Status == "active")
            .Select(x => x.Id)
            .ToListAsync(cancellationToken);

        var recorded = 0;
        foreach (var userId in users)
        {
            try
            {
                await RecordAsync(userId, today, cancellationToken);
                recorded++;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // One user's failure does not stop the others.
                dbContext.ChangeTracker.Clear();
                logger.LogError(ex, "Snapshot of user {UserId} on {Date} failed.", userId, today);
            }
        }
        return recorded;
    }

    private async Task RecordAsync(Guid userId, DateOnly today, CancellationToken cancellationToken)
    {
        var accounts = await dbContext.Accounts
            .Where(x => x.UserId == userId && !x.IsDeleted && x.IsActive)
            .Select(x => new { x.Id, x.CurrentBalanceCached })
            .ToListAsync(cancellationToken);
        var balances = await dbContext.BalanceSnapshots
            .Where(x => x.UserId == userId && x.SnapshotDate == today)
            .ToDictionaryAsync(x => x.AccountId, cancellationToken);
        foreach (var account in accounts)
        {
            if (balances.TryGetValue(account.Id, out var row)) row.Record(account.CurrentBalanceCached);
            else dbContext.BalanceSnapshots.Add(new BalanceSnapshot(userId, account.Id, account.CurrentBalanceCached, today));
        }

        var investments = await dbContext.Investments
            .Where(x => x.UserId == userId && x.IsActive && !x.IsWatchlist)
            .ToListAsync(cancellationToken);
        var values = await dbContext.InvestmentSnapshots
            .Where(x => x.UserId == userId && x.SnapshotDate == today)
            .ToDictionaryAsync(x => x.InvestmentId, cancellationToken);
        foreach (var investment in investments)
        {
            if (values.TryGetValue(investment.Id, out var row)) row.Record(investment.CurrentValue);
            else dbContext.InvestmentSnapshots.Add(new InvestmentSnapshot(userId, investment.Id, investment.CurrentValue, today));
        }

        await dbContext.SaveChangesAsync(cancellationToken);
    }
}
