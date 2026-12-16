using FinanceApp.Application.Abstractions;
using FinanceApp.Domain.Entities;
using FinanceApp.Domain.Services;
using FinanceApp.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace FinanceApp.Infrastructure.Services;

/// <summary>
/// Current price of assets with a ticker, in reais: the latest stored close (market_prices), converted with the
/// stored exchange rate exactly as the analytics do, so the Carteira and the analytics show the same value. An
/// asset without a recent close, or a foreign one without the exchange rate, keeps its registered price.
/// </summary>
public sealed class QuotedPrices(FinanceDbContext dbContext, PortfolioHistoryLoader histories, IClock clock)
{
    public async Task<IReadOnlyDictionary<Guid, decimal>> OfAsync(IReadOnlyCollection<Investment> investments, CancellationToken cancellationToken)
    {
        var quoted = investments.Where(x => MarketSymbols.Normalize(x.Ticker).Length > 0).ToList();
        if (quoted.Count == 0)
            return new Dictionary<Guid, decimal>();

        var today = clock.Today();
        var quotes = await histories.LoadQuotesAsync(quoted.Select(x => x.Ticker), today, cancellationToken);
        var prices = new Dictionary<Guid, decimal>();
        foreach (var investment in quoted)
        {
            if (quotes.TryGetValue(MarketSymbols.Normalize(investment.Ticker), out var quote)
                && PortfolioHistoryLoader.InReais(quote, quotes)?.ValueOn(today) is { } price)
                prices[investment.Id] = price;
        }
        return prices;
    }

    public async Task<decimal> OfAsync(Investment investment, CancellationToken cancellationToken) =>
        (await OfAsync([investment], cancellationToken)).TryGetValue(investment.Id, out var price) ? price : investment.CurrentPrice;

    /// <summary>Writes those prices into the investments' current price, for one user or for everyone.</summary>
    /// <returns>How many prices changed.</returns>
    public async Task<int> StoreAsync(Guid? userId, CancellationToken cancellationToken)
    {
        var investments = await dbContext.Investments
            .Where(x => x.IsActive && x.Ticker != null && x.Ticker != "" && (userId == null || x.UserId == userId))
            .ToListAsync(cancellationToken);
        var prices = await OfAsync(investments, cancellationToken);
        var changed = 0;
        foreach (var investment in investments)
        {
            if (prices.TryGetValue(investment.Id, out var price) && price != investment.CurrentPrice)
            {
                investment.UpdateCurrentPrice(price);
                changed++;
            }
        }
        await dbContext.SaveChangesAsync(cancellationToken);
        return changed;
    }
}
