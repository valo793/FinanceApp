using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using FinanceApp.Application.Abstractions;
using FinanceApp.Contracts.Investments;
using FinanceApp.Domain.Entities;
using FinanceApp.Domain.Services;

namespace FinanceApp.Infrastructure.Services;

public sealed class YahooFinancePriceService(HttpClient httpClient) : IAssetPriceService, IMarketQuoteSource
{
    public async Task<Dictionary<string, decimal>> GetPricesAsync(IEnumerable<string> tickers, CancellationToken cancellationToken)
    {
        var result = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);
        if (tickers == null) return result;

        var originalTickers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var t in tickers)
        {
            if (string.IsNullOrWhiteSpace(t)) continue;
            var normalized = MarketSymbols.Normalize(t);
            originalTickers[normalized] = t.Trim();
        }

        if (originalTickers.Count == 0) return result;

        // Fetch prices in parallel using the chart endpoint
        var tasks = originalTickers.Keys.Select(async normalizedTicker =>
        {
            var price = await GetSinglePriceAsync(normalizedTicker, cancellationToken);
            return (normalizedTicker, price);
        });

        var taskResults = await Task.WhenAll(tasks);
        foreach (var (normalizedTicker, price) in taskResults)
        {
            if (price.HasValue)
            {
                if (originalTickers.TryGetValue(normalizedTicker, out var originalTicker))
                {
                    result[originalTicker] = price.Value;
                }
                else
                {
                    result[normalizedTicker] = price.Value;
                }
            }
        }

        return result;
    }

    private async Task<decimal?> GetSinglePriceAsync(string ticker, CancellationToken cancellationToken)
    {
        var url = $"https://query1.finance.yahoo.com/v8/finance/chart/{Uri.EscapeDataString(ticker)}?interval=1d&range=1d";
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            request.Headers.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/120.0.0.0 Safari/537.36");

            var response = await httpClient.SendAsync(request, cancellationToken);
            if (!response.IsSuccessStatusCode) return null;

            var data = await response.Content.ReadFromJsonAsync<YahooChartResponse>(cancellationToken: cancellationToken);
            var meta = data?.Chart?.Result?.FirstOrDefault()?.Meta;
            if (meta != null)
            {
                return (decimal)meta.RegularMarketPrice;
            }
        }
        catch
        {
            // Fail silently
        }
        return null;
    }

    public async Task<TickerValidationResultDto?> ValidateTickerAsync(string ticker, CancellationToken cancellationToken)
    {
        var normalized = MarketSymbols.Normalize(ticker);
        if (string.IsNullOrWhiteSpace(normalized)) return new TickerValidationResultDto { IsValid = false };

        var url = $"https://query1.finance.yahoo.com/v8/finance/chart/{Uri.EscapeDataString(normalized)}?interval=1d&range=1d";

        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            request.Headers.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/120.0.0.0 Safari/537.36");

            var response = await httpClient.SendAsync(request, cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                return new TickerValidationResultDto { IsValid = false };
            }

            var data = await response.Content.ReadFromJsonAsync<YahooChartResponse>(cancellationToken: cancellationToken);
            var meta = data?.Chart?.Result?.FirstOrDefault()?.Meta;
            if (meta != null)
            {
                var mappedType = "stock";
                var quoteType = meta.InstrumentType?.ToUpperInvariant() ?? "EQUITY";
                if (quoteType == "MUTUALFUND" || quoteType == "ETF")
                {
                    mappedType = "fund";
                }
                else if (quoteType == "CRYPTOCURRENCY")
                {
                    mappedType = "crypto";
                }

                if (normalized.EndsWith("11.SA") || normalized.EndsWith("11"))
                {
                    mappedType = "fii";
                }

                return new TickerValidationResultDto
                {
                    IsValid = true,
                    Name = meta.LongName ?? meta.ShortName ?? meta.Symbol,
                    CurrentPrice = (decimal)meta.RegularMarketPrice,
                    CurrencyCode = meta.Currency ?? "BRL",
                    AssetType = mappedType
                };
            }
        }
        catch
        {
            // Fail silently
        }

        return new TickerValidationResultDto { IsValid = false };
    }

    public async Task<Dictionary<DateOnly, decimal>> GetHistoricalPricesAsync(string ticker, DateOnly from, DateOnly to, CancellationToken cancellationToken) =>
        (await GetDailyPricesOrEmptyAsync(ticker, from, to, cancellationToken)).ToDictionary(x => x.PriceDate, x => x.Close);

    public async Task<IReadOnlyCollection<CandlestickPointDto>> GetHistoricalCandlesticksAsync(string ticker, DateOnly from, DateOnly to, CancellationToken cancellationToken) =>
        (await GetDailyPricesOrEmptyAsync(ticker, from, to, cancellationToken))
            .Select(x => new CandlestickPointDto
            {
                Date = x.PriceDate,
                Open = x.Open,
                High = x.High,
                Low = x.Low,
                Close = x.Close,
                Volume = x.Volume
            })
            .ToList();

    private async Task<IReadOnlyList<MarketPrice>> GetDailyPricesOrEmptyAsync(string ticker, DateOnly from, DateOnly to, CancellationToken cancellationToken)
    {
        var symbol = MarketSymbols.Normalize(ticker);
        if (symbol.Length == 0)
            return [];
        try
        {
            return await GetDailyPricesAsync(symbol, from, to, cancellationToken);
        }
        catch (Exception) when (!cancellationToken.IsCancellationRequested)
        {
            return [];
        }
    }

    public async Task<IReadOnlyList<MarketPrice>> GetDailyPricesAsync(string symbol, DateOnly from, DateOnly to, CancellationToken cancellationToken)
    {
        // One day of margin on each side: sessions are dated in the time zone of the exchange, not in UTC.
        var period1 = new DateTimeOffset(from.AddDays(-1), TimeOnly.MinValue, TimeSpan.Zero).ToUnixTimeSeconds();
        var period2 = new DateTimeOffset(to.AddDays(1), TimeOnly.MaxValue, TimeSpan.Zero).ToUnixTimeSeconds();
        using var request = new HttpRequestMessage(HttpMethod.Get,
            $"https://query1.finance.yahoo.com/v8/finance/chart/{Uri.EscapeDataString(symbol)}?period1={period1}&period2={period2}&interval=1d");
        request.Headers.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/120.0.0.0 Safari/537.36");

        using var response = await httpClient.SendAsync(request, cancellationToken);
        response.EnsureSuccessStatusCode();
        var data = await response.Content.ReadFromJsonAsync<YahooChartResponse>(cancellationToken);
        var chart = data?.Chart?.Result?.FirstOrDefault();
        if (chart?.Timestamp is not { } timestamps || chart.Indicators?.Quote?.FirstOrDefault() is not { } quote)
            return [];

        // The current offset is not enough: London quotes, such as exchange rates, would move a day in the summer.
        var exchange = TimeZoneInfo.FindSystemTimeZoneById(chart.Meta?.ExchangeTimezoneName ?? "UTC");
        var currency = chart.Meta?.Currency ?? "BRL";
        var byDate = new SortedDictionary<DateOnly, MarketPrice>();
        for (var i = 0; i < timestamps.Count; i++)
        {
            if (ValueAt(quote.Open, i) is not { } open || ValueAt(quote.High, i) is not { } high ||
                ValueAt(quote.Low, i) is not { } low || ValueAt(quote.Close, i) is not { } close)
                continue;

            var date = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.FromUnixTimeSeconds(timestamps[i]), exchange).DateTime);
            if (date < from || date > to)
                continue;

            // While the market is open the current day can come twice; the last one is the live quote.
            byDate[date] = new MarketPrice(symbol, date, (decimal)open, (decimal)high, (decimal)low, (decimal)close, ValueAt(quote.Volume, i) ?? 0, currency);
        }

        return [.. byDate.Values];
    }

    private static T? ValueAt<T>(List<T?>? values, int index) where T : struct =>
        values is not null && index < values.Count ? values[index] : null;

    private sealed class YahooChartResponse
    {
        [JsonPropertyName("chart")]
        public YahooChartResultWrapper? Chart { get; set; }
    }

    private sealed class YahooChartResultWrapper
    {
        [JsonPropertyName("result")]
        public List<YahooChartResultItem>? Result { get; set; }
    }

    private sealed class YahooChartResultItem
    {
        [JsonPropertyName("meta")]
        public YahooChartMeta? Meta { get; set; }

        [JsonPropertyName("timestamp")]
        public List<long>? Timestamp { get; set; }

        [JsonPropertyName("indicators")]
        public YahooChartIndicators? Indicators { get; set; }
    }

    private sealed class YahooChartMeta
    {
        [JsonPropertyName("regularMarketPrice")]
        public double RegularMarketPrice { get; set; }

        [JsonPropertyName("currency")]
        public string? Currency { get; set; }

        [JsonPropertyName("exchangeTimezoneName")]
        public string? ExchangeTimezoneName { get; set; }

        [JsonPropertyName("symbol")]
        public string? Symbol { get; set; }

        [JsonPropertyName("instrumentType")]
        public string? InstrumentType { get; set; }

        [JsonPropertyName("longName")]
        public string? LongName { get; set; }

        [JsonPropertyName("shortName")]
        public string? ShortName { get; set; }
    }

    private sealed class YahooChartIndicators
    {
        [JsonPropertyName("quote")]
        public List<YahooChartQuote>? Quote { get; set; }
    }

    private sealed class YahooChartQuote
    {
        [JsonPropertyName("open")]
        public List<double?>? Open { get; set; }

        [JsonPropertyName("high")]
        public List<double?>? High { get; set; }

        [JsonPropertyName("low")]
        public List<double?>? Low { get; set; }

        [JsonPropertyName("close")]
        public List<double?>? Close { get; set; }

        [JsonPropertyName("volume")]
        public List<long?>? Volume { get; set; }
    }
}
