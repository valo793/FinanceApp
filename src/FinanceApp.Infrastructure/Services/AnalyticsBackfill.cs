using FinanceApp.Application.Abstractions;
using FinanceApp.Domain.Entities;
using FinanceApp.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace FinanceApp.Infrastructure.Services;

public sealed record BackfillChange(Guid InvestmentId, string Kind, DateOnly Date, decimal Quantity, decimal Amount);

/// <summary>
/// Creates the events and price marks that explain positions registered before the ledger existed.
/// It only adds rows and finds nothing to add on a second run.
/// </summary>
public sealed class AnalyticsBackfill(FinanceDbContext dbContext, ICustodyService custodyService, IClock clock)
{
    public async Task<IReadOnlyList<BackfillChange>> RunAsync(bool dryRun, CancellationToken cancellationToken)
    {
        var changes = new List<BackfillChange>();
        var investments = await dbContext.Investments
            .AsNoTracking()
            .Where(x => x.IsActive && !x.IsWatchlist)
            .OrderBy(x => x.CreatedAt)
            .ToListAsync(cancellationToken);
        var marked = await dbContext.InvestmentPriceMarks
            .Select(x => x.InvestmentId)
            .Distinct()
            .ToHashSetAsync(cancellationToken);
        var today = clock.Today();

        foreach (var investment in investments)
        {
            var missing = await custodyService.AddMissingPositionEventAsync(investment, cancellationToken);
            if (missing is not null)
            {
                changes.Add(new(investment.Id, missing.EventType, missing.EventDate, missing.QuantityDelta, missing.CostDelta));
            }

            // A price equal to the average was never updated by the user, so it says nothing about today.
            var hasOwnPrice = string.IsNullOrWhiteSpace(investment.Ticker)
                && investment.CurrentPrice > 0
                && investment.CurrentPrice != investment.AveragePrice;
            if (hasOwnPrice && !marked.Contains(investment.Id))
            {
                dbContext.InvestmentPriceMarks.Add(new InvestmentPriceMark(investment.UserId, investment.Id, today, investment.CurrentPrice));
                changes.Add(new(investment.Id, "price_mark", today, investment.Quantity, investment.CurrentPrice));
            }
        }

        if (!dryRun)
        {
            await dbContext.SaveChangesAsync(cancellationToken);
        }

        return changes;
    }
}
