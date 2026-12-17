using FinanceApp.Application.Abstractions;
using FinanceApp.Domain.Entities;
using FinanceApp.Domain.Enums;
using FinanceApp.Domain.Services;
using FinanceApp.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace FinanceApp.Infrastructure.Services;

/// <summary>
/// Keeps quotes and index rates in the database. Each series is fetched on its own, so one failure is
/// recorded in market_sync_states and does not stop the others. Running it again changes nothing.
/// </summary>
public sealed class MarketDataSync(
    FinanceDbContext dbContext,
    IMarketQuoteSource quotes,
    IIndexRateSource rates,
    IClock clock,
    ILogger<MarketDataSync> logger)
{
    private static readonly TimeSpan RefreshInterval = TimeSpan.FromHours(6);
    private static readonly TimeSpan RetryInterval = TimeSpan.FromHours(1);

    /// <summary>Enough for a 12-month window preceded by the 200 sessions of the long moving average.</summary>
    private const int MinimumHistoryYears = 2;

    private const int OverlapDays = 7;
    private const decimal RewrittenHistoryTolerance = 0.005m;

    /// <summary>Returns the number of series fetched in this run.</summary>
    public async Task<int> RunAsync(CancellationToken cancellationToken)
    {
        var today = clock.Today();
        var from = await HistoryStartAsync(today, cancellationToken);
        var fetched = 0;

        foreach (var index in new[] { IndexCodes.Cdi, IndexCodes.Selic, IndexCodes.Ipca })
            fetched += await SyncSeriesAsync($"index:{index}", from, state => SyncIndexAsync(index, state, from, today, cancellationToken), cancellationToken);

        foreach (var symbol in await SymbolsAsync(cancellationToken))
            fetched += await SyncSeriesAsync($"quote:{symbol}", from, state => SyncQuotesAsync(symbol, state, from, today, cancellationToken), cancellationToken);

        // Known only after the quotes are stored.
        var currencies = await dbContext.MarketPrices
            .Where(x => x.CurrencyCode != "BRL")
            .Select(x => x.CurrencyCode)
            .Distinct()
            .ToListAsync(cancellationToken);
        foreach (var symbol in currencies.Select(MarketSymbols.ExchangeRate))
            fetched += await SyncSeriesAsync($"quote:{symbol}", from, state => SyncQuotesAsync(symbol, state, from, today, cancellationToken), cancellationToken);

        return fetched;
    }

    private async Task<DateOnly> HistoryStartAsync(DateOnly today, CancellationToken cancellationToken)
    {
        var firstOperation = await dbContext.Transactions
            .Where(x => x.InvestmentId != null && !x.IsDeleted)
            .MinAsync(x => (DateOnly?)x.CompetenceDate, cancellationToken);
        var firstEvent = await dbContext.InvestmentEvents.MinAsync(x => (DateOnly?)x.EventDate, cancellationToken);
        return new[] { today.AddYears(-MinimumHistoryYears), firstOperation ?? today, firstEvent ?? today }.Min();
    }

    private async Task<IEnumerable<string>> SymbolsAsync(CancellationToken cancellationToken)
    {
        var tickers = await dbContext.Investments
            .Where(x => x.IsActive && x.Ticker != null && x.Ticker != "")
            .Select(x => x.Ticker)
            .Distinct()
            .ToListAsync(cancellationToken);
        return tickers
            .Select(MarketSymbols.Normalize)
            .Where(x => x.Length > 0)
            .Append(MarketSymbols.Ibovespa)
            .Append(MarketSymbols.Sp500)
            .Distinct();
    }

    private async Task<int> SyncSeriesAsync(string key, DateOnly from, Func<MarketSyncState, Task> sync, CancellationToken cancellationToken)
    {
        dbContext.ChangeTracker.Clear();
        var state = await GetStateAsync(key, cancellationToken);
        if (!IsDue(state, from))
            return 0;

        try
        {
            await sync(state);
            state.Succeeded(clock.UtcNow, from);
            await dbContext.SaveChangesAsync(cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning(exception, "Market series {Series} failed", key);
            dbContext.ChangeTracker.Clear();
            state = await GetStateAsync(key, cancellationToken);
            state.Failed(clock.UtcNow, exception.Message);
            await dbContext.SaveChangesAsync(cancellationToken);
        }

        return 1;
    }

    private async Task<MarketSyncState> GetStateAsync(string key, CancellationToken cancellationToken)
    {
        var state = await dbContext.MarketSyncStates.FindAsync([key], cancellationToken);
        if (state is null)
        {
            state = new MarketSyncState(key);
            dbContext.MarketSyncStates.Add(state);
        }
        return state;
    }

    private bool IsDue(MarketSyncState state, DateOnly from)
    {
        var interval = state.LastError is null ? RefreshInterval : RetryInterval;
        var waited = state.LastAttemptAt is not { } attempt || clock.UtcNow - attempt >= interval;
        return waited || (state.LastError is null && from < state.CoveredFrom);
    }

    private async Task SyncIndexAsync(string index, MarketSyncState state, DateOnly from, DateOnly today, CancellationToken cancellationToken)
    {
        var last = await dbContext.IndexRates.Where(x => x.IndexCode == index).MaxAsync(x => (DateOnly?)x.RefDate, cancellationToken);
        var start = new DateOnly(from.Year, from.Month, 1);
        // The IPCA is monthly, small and sometimes revised after the overlap: it is fetched whole every time.
        if (last is { } stored && state.CoveredFrom <= from && index != IndexCodes.Ipca)
            start = stored.AddDays(-OverlapDays);

        var fetched = await rates.GetRatesAsync(index, start, today, cancellationToken);
        var existing = await dbContext.IndexRates
            .Where(x => x.IndexCode == index && x.RefDate >= start)
            .ToDictionaryAsync(x => x.RefDate, cancellationToken);
        foreach (var rate in fetched)
        {
            if (existing.TryGetValue(rate.RefDate, out var current))
                current.Update(rate.Rate);
            else
                dbContext.IndexRates.Add(rate);
        }
    }

    private async Task SyncQuotesAsync(string symbol, MarketSyncState state, DateOnly from, DateOnly today, CancellationToken cancellationToken)
    {
        var last = await dbContext.MarketPrices.Where(x => x.Symbol == symbol).MaxAsync(x => (DateOnly?)x.PriceDate, cancellationToken);
        var start = last is { } stored && state.CoveredFrom <= from ? stored.AddDays(-OverlapDays) : from;

        var series = await quotes.GetDailySeriesAsync(symbol, start, today, cancellationToken);
        var fetched = series.Prices;
        var existing = await StoredSinceAsync(symbol, start, cancellationToken);
        if (start > from && fetched.Any(x => x.PriceDate < last && existing.TryGetValue(x.PriceDate, out var old) && WasRewritten(old, x)))
        {
            logger.LogInformation("History of {Symbol} was rewritten by the source, probably a split; fetching it again", symbol);
            series = await quotes.GetDailySeriesAsync(symbol, from, today, cancellationToken);
            fetched = series.Prices;
            existing = await StoredSinceAsync(symbol, from, cancellationToken);
        }

        if (series.Splits.Count > 0)
        {
            var known = await dbContext.MarketSplits.Where(x => x.Symbol == symbol).ToDictionaryAsync(x => x.ExDate, cancellationToken);
            foreach (var split in series.Splits)
            {
                if (known.TryGetValue(split.ExDate, out var current))
                    current.Update(split.Factor);
                else
                    dbContext.MarketSplits.Add(split);
                known[split.ExDate] = split;
            }
        }

        if (fetched.Count == 0 && last is null)
            throw new InvalidOperationException("The source returned no quotes.");

        foreach (var price in fetched)
        {
            if (existing.TryGetValue(price.PriceDate, out var current))
                current.Update(price.Open, price.High, price.Low, price.Close, price.Volume, price.CurrencyCode);
            else
                dbContext.MarketPrices.Add(price);
        }
    }

    private Task<Dictionary<DateOnly, MarketPrice>> StoredSinceAsync(string symbol, DateOnly start, CancellationToken cancellationToken) =>
        dbContext.MarketPrices
            .Where(x => x.Symbol == symbol && x.PriceDate >= start)
            .ToDictionaryAsync(x => x.PriceDate, cancellationToken);

    private static bool WasRewritten(MarketPrice stored, MarketPrice fetched) =>
        stored.Close > 0 && Math.Abs(fetched.Close / stored.Close - 1) > RewrittenHistoryTolerance;
}
