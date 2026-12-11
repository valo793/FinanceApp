using FinanceApp.Domain.Entities;

namespace FinanceApp.Application.Abstractions;

/// <summary>Daily quotes. Unlike <see cref="IAssetPriceService"/>, a failure throws instead of looking like an empty history.</summary>
public interface IMarketQuoteSource
{
    Task<IReadOnlyList<MarketPrice>> GetDailyPricesAsync(string symbol, DateOnly from, DateOnly to, CancellationToken cancellationToken);
}

/// <summary>Official rates of CDI, Selic and IPCA.</summary>
public interface IIndexRateSource
{
    Task<IReadOnlyList<IndexRate>> GetRatesAsync(string indexCode, DateOnly from, DateOnly to, CancellationToken cancellationToken);
}
