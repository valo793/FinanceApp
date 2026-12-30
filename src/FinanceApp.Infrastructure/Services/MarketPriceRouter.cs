using FinanceApp.Application.Abstractions;
using FinanceApp.Contracts.Investments;
using FinanceApp.Domain.Services;
using Microsoft.Extensions.Logging;

namespace FinanceApp.Infrastructure.Services;

/// <summary>Asks the Treasury for its bonds and Yahoo for everything else.</summary>
public sealed class MarketPriceRouter(YahooFinancePriceService yahoo, TreasuryPriceSource treasury, ILogger<MarketPriceRouter> logger)
    : IAssetPriceService, IMarketQuoteSource
{
    public async Task<MarketSeries> GetDailySeriesAsync(string symbol, DateOnly from, DateOnly to, CancellationToken cancellationToken) =>
        TreasuryBonds.IsBond(symbol)
            ? new(await treasury.GetDailyPricesAsync(symbol, from, to, cancellationToken), [])
            : await yahoo.GetDailySeriesAsync(symbol, from, to, cancellationToken);

    public async Task<Dictionary<string, decimal>> GetPricesAsync(IEnumerable<string> tickers, CancellationToken cancellationToken)
    {
        var asked = (tickers ?? []).Where(x => !string.IsNullOrWhiteSpace(x)).ToLookup(x => TreasuryBonds.IsBond(x.Trim()));
        var prices = await yahoo.GetPricesAsync(asked[false], cancellationToken);
        foreach (var ticker in asked[true].Select(x => x.Trim()).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            try
            {
                if (await treasury.GetLastPriceAsync(ticker, cancellationToken) is { } price)
                    prices[ticker] = price;
            }
            catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
            {
                logger.LogWarning(exception, "Quote of {Ticker} failed", ticker);
            }
        }
        return prices;
    }

    public async Task<TickerValidationResultDto?> ValidateTickerAsync(string ticker, CancellationToken cancellationToken)
    {
        var symbol = MarketSymbols.Normalize(ticker);
        if (!TreasuryBonds.IsBond(symbol))
            return await yahoo.ValidateTickerAsync(ticker, cancellationToken);
        try
        {
            return await treasury.GetLastPriceAsync(symbol, cancellationToken) is { } price
                ? new TickerValidationResultDto { IsValid = true, Name = TreasuryBonds.NameOf(symbol), CurrentPrice = price, CurrencyCode = "BRL", AssetType = "tesouro" }
                : new TickerValidationResultDto { IsValid = false };
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            throw new MarketSourceUnavailableException($"The Treasury price file could not be read: {exception.Message}");
        }
    }

    public async Task<Dictionary<DateOnly, decimal>> GetHistoricalPricesAsync(string ticker, DateOnly from, DateOnly to, CancellationToken cancellationToken) =>
        TreasuryBonds.IsBond(MarketSymbols.Normalize(ticker))
            ? (await BondCandlesAsync(ticker, from, to, cancellationToken)).ToDictionary(x => x.Date, x => x.Close)
            : await yahoo.GetHistoricalPricesAsync(ticker, from, to, cancellationToken);

    public async Task<IReadOnlyCollection<CandlestickPointDto>> GetHistoricalCandlesticksAsync(string ticker, DateOnly from, DateOnly to, CancellationToken cancellationToken) =>
        TreasuryBonds.IsBond(MarketSymbols.Normalize(ticker))
            ? await BondCandlesAsync(ticker, from, to, cancellationToken)
            : await yahoo.GetHistoricalCandlesticksAsync(ticker, from, to, cancellationToken);

    /// <summary>Empty when the source fails, as the charts expect.</summary>
    private async Task<IReadOnlyList<CandlestickPointDto>> BondCandlesAsync(string ticker, DateOnly from, DateOnly to, CancellationToken cancellationToken)
    {
        try
        {
            return (await treasury.GetDailyPricesAsync(MarketSymbols.Normalize(ticker), from, to, cancellationToken))
                .Select(x => new CandlestickPointDto { Date = x.PriceDate, Open = x.Open, High = x.High, Low = x.Low, Close = x.Close, Volume = x.Volume })
                .ToList();
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning(exception, "History of {Ticker} failed", ticker);
            return [];
        }
    }
}
