using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using FinanceApp.Application.Abstractions;
using FinanceApp.Contracts.Investments;
using FinanceApp.Domain.Entities;
using FinanceApp.Domain.Services;
using Microsoft.Extensions.Logging;

namespace FinanceApp.Infrastructure.Services;

public sealed class YahooFinancePriceService(HttpClient httpClient, ILogger<YahooFinancePriceService> logger) : IAssetPriceService, IMarketQuoteSource
{
    /// <summary>Requests in flight at once, so that a large portfolio does not get the address blocked.</summary>
    public const int MaxParallelRequests = 4;

    public async Task<Dictionary<string, decimal>> GetPricesAsync(IEnumerable<string> tickers, CancellationToken cancellationToken)
    {
        var result = new ConcurrentDictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);
        if (tickers == null) return new(result, StringComparer.OrdinalIgnoreCase);

        var originalTickers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var t in tickers)
        {
            if (string.IsNullOrWhiteSpace(t)) continue;
            var normalized = MarketSymbols.Normalize(t);
            originalTickers[normalized] = t.Trim();
        }

        var options = new ParallelOptions { MaxDegreeOfParallelism = MaxParallelRequests, CancellationToken = cancellationToken };
        await Parallel.ForEachAsync(originalTickers, options, async (ticker, token) =>
        {
            if (await GetSinglePriceAsync(ticker.Key, token) is { } price)
                result[ticker.Value] = price;
        });

        return new(result, StringComparer.OrdinalIgnoreCase);
    }

    private async Task<decimal?> GetSinglePriceAsync(string ticker, CancellationToken cancellationToken)
    {
        if (MarketSymbols.DollarPair(ticker) is { } pair)
        {
            var dollars = GetSinglePriceAsync(pair, cancellationToken);
            var rate = GetSinglePriceAsync(MarketSymbols.ExchangeRate("USD"), cancellationToken);
            return await dollars * await rate;
        }

        var url = $"https://query1.finance.yahoo.com/v8/finance/chart/{Uri.EscapeDataString(ticker)}?interval=1d&range=1d";
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            request.Headers.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/120.0.0.0 Safari/537.36");

            using var response = await httpClient.SendAsync(request, cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                logger.LogWarning("Quote of {Ticker} failed: {Status}", ticker, (int)response.StatusCode);
                return null;
            }

            var data = await response.Content.ReadFromJsonAsync<YahooChartResponse>(cancellationToken: cancellationToken);
            var meta = data?.Chart?.Result?.FirstOrDefault()?.Meta;
            if (meta != null)
            {
                return (decimal)meta.RegularMarketPrice;
            }
            logger.LogWarning("Quote of {Ticker} came without a price", ticker);
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning(exception, "Quote of {Ticker} failed", ticker);
        }
        return null;
    }

    public async Task<TickerValidationResultDto?> ValidateTickerAsync(string ticker, CancellationToken cancellationToken)
    {
        var normalized = MarketSymbols.Normalize(ticker);
        if (string.IsNullOrWhiteSpace(normalized)) return new TickerValidationResultDto { IsValid = false };

        if (MarketSymbols.DollarPair(normalized) is { } pair)
        {
            var dollars = await ValidateTickerAsync(pair, cancellationToken);
            if (dollars is not { IsValid: true, CurrentPrice: var price })
                return new TickerValidationResultDto { IsValid = false };
            if (await GetSinglePriceAsync(MarketSymbols.ExchangeRate("USD"), cancellationToken) is not { } rate)
                throw new MarketSourceUnavailableException("The dollar rate could not be read.");
            return new TickerValidationResultDto
            {
                IsValid = true,
                Name = dollars.Name?.Replace(" USD", string.Empty),
                CurrentPrice = price * rate,
                CurrencyCode = "BRL",
                AssetType = dollars.AssetType
            };
        }

        var url = $"https://query1.finance.yahoo.com/v8/finance/chart/{Uri.EscapeDataString(normalized)}?interval=1d&range=1d";

        YahooChartMeta? meta;
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            request.Headers.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/120.0.0.0 Safari/537.36");

            using var response = await httpClient.SendAsync(request, cancellationToken);
            // Yahoo answers 404 for a symbol it does not know; anything else means it could not be asked.
            if (response.StatusCode == HttpStatusCode.NotFound)
                return new TickerValidationResultDto { IsValid = false };
            if (!response.IsSuccessStatusCode)
            {
                logger.LogWarning("Validation of {Ticker} failed: {Status}", normalized, (int)response.StatusCode);
                throw new MarketSourceUnavailableException($"The quote source answered {(int)response.StatusCode}.");
            }

            var data = await response.Content.ReadFromJsonAsync<YahooChartResponse>(cancellationToken: cancellationToken);
            meta = data?.Chart?.Result?.FirstOrDefault()?.Meta;
        }
        catch (Exception exception) when (exception is HttpRequestException or System.Text.Json.JsonException
                                          || exception is TaskCanceledException && !cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning(exception, "Validation of {Ticker} failed", normalized);
            throw new MarketSourceUnavailableException("The quote source could not be reached.", exception);
        }

        if (meta is null)
            return new TickerValidationResultDto { IsValid = false };

        return new TickerValidationResultDto
        {
            IsValid = true,
            Name = meta.LongName ?? meta.ShortName ?? meta.Symbol,
            CurrentPrice = (decimal)meta.RegularMarketPrice,
            CurrencyCode = meta.Currency ?? "BRL",
            AssetType = AssetTypeOf(meta.InstrumentType, meta.LongName, meta.ShortName)
        };
    }

    /// <summary>
    /// The type of a quoted asset. Yahoo calls every B3 listing EQUITY, ETFs and real estate funds included, so on the
    /// B3 the name tells them apart; the suffix 11 does not, as units such as TAEE11 end in 11 too.
    /// </summary>
    public static string AssetTypeOf(string? instrumentType, string? longName, string? shortName)
    {
        switch (instrumentType?.ToUpperInvariant())
        {
            case "CRYPTOCURRENCY":
                return "crypto";
            case "ETF" or "MUTUALFUND":
                return "fund";
        }

        var name = Fold($"{longName} {shortName}");
        if (name.Contains("IMOBILIARI") || Fold(shortName ?? string.Empty).StartsWith("FII ", StringComparison.Ordinal))
            return "fii";
        if (name.Contains("INDICE") || name.Contains(" ETF"))
            return "fund";
        return "stock";
    }

    private static string Fold(string text)
    {
        var builder = new StringBuilder(text.Length);
        foreach (var c in text.Normalize(NormalizationForm.FormD))
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)
                builder.Append(char.ToUpperInvariant(c));
        return builder.ToString();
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
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning(exception, "History of {Ticker} failed", symbol);
            return [];
        }
    }

    public async Task<IReadOnlyList<MarketPrice>> GetDailyPricesAsync(string symbol, DateOnly from, DateOnly to, CancellationToken cancellationToken) =>
        (await GetDailySeriesAsync(symbol, from, to, cancellationToken)).Prices;

    public async Task<MarketSeries> GetDailySeriesAsync(string symbol, DateOnly from, DateOnly to, CancellationToken cancellationToken)
    {
        if (MarketSymbols.DollarPair(symbol) is { } pair)
            return new(await GetConvertedPricesAsync(symbol, pair, from, to, cancellationToken), []);

        // One day of margin on each side: sessions are dated in the time zone of the exchange, not in UTC.
        var period1 = new DateTimeOffset(from.AddDays(-1), TimeOnly.MinValue, TimeSpan.Zero).ToUnixTimeSeconds();
        var period2 = new DateTimeOffset(to.AddDays(1), TimeOnly.MaxValue, TimeSpan.Zero).ToUnixTimeSeconds();
        using var request = new HttpRequestMessage(HttpMethod.Get,
            $"https://query1.finance.yahoo.com/v8/finance/chart/{Uri.EscapeDataString(symbol)}?period1={period1}&period2={period2}&interval=1d&events=split");
        request.Headers.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/120.0.0.0 Safari/537.36");

        using var response = await httpClient.SendAsync(request, cancellationToken);
        if (!response.IsSuccessStatusCode)
            logger.LogWarning("History of {Symbol} failed: {Status}", symbol, (int)response.StatusCode);
        response.EnsureSuccessStatusCode();
        var data = await response.Content.ReadFromJsonAsync<YahooChartResponse>(cancellationToken);
        var chart = data?.Chart?.Result?.FirstOrDefault();
        if (chart?.Timestamp is not { } timestamps || chart.Indicators?.Quote?.FirstOrDefault() is not { } quote)
            return new([], []);

        // The current offset is not enough: London quotes, such as exchange rates, would move a day in the summer.
        var exchange = TimeZoneInfo.FindSystemTimeZoneById(chart.Meta?.ExchangeTimezoneName ?? "UTC");
        DateOnly SessionOf(long timestamp) => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.FromUnixTimeSeconds(timestamp), exchange).DateTime);
        var currency = chart.Meta?.Currency ?? "BRL";
        var byDate = new SortedDictionary<DateOnly, MarketPrice>();
        for (var i = 0; i < timestamps.Count; i++)
        {
            if (ValueAt(quote.Open, i) is not { } open || ValueAt(quote.High, i) is not { } high ||
                ValueAt(quote.Low, i) is not { } low || ValueAt(quote.Close, i) is not { } close)
                continue;

            var date = SessionOf(timestamps[i]);
            if (date < from || date > to)
                continue;

            // While the market is open the current day can come twice; the last one is the live quote.
            byDate[date] = new MarketPrice(symbol, date, (decimal)open, (decimal)high, (decimal)low, (decimal)close, ValueAt(quote.Volume, i) ?? 0, currency);
        }

        var splits = (chart.Events?.Splits?.Values.AsEnumerable() ?? [])
            .Where(x => x.Numerator > 0 && x.Denominator > 0)
            .Select(x => new MarketSplit(symbol, SessionOf(x.Date), (decimal)x.Numerator / (decimal)x.Denominator))
            .Where(x => x.ExDate >= from && x.ExDate <= to && x.Factor != 1m)
            .ToList();
        return new([.. byDate.Values], splits);
    }

    /// <summary>Dollar quotes in BRL, each with the exchange rate of its day or the last one before it.</summary>
    private async Task<IReadOnlyList<MarketPrice>> GetConvertedPricesAsync(string symbol, string pair, DateOnly from, DateOnly to, CancellationToken cancellationToken)
    {
        var dollars = await GetDailyPricesAsync(pair, from, to, cancellationToken);
        // Cryptocurrencies trade every day and the dollar does not: the margin covers weekends and holidays.
        var rates = await GetDailyPricesAsync(MarketSymbols.ExchangeRate("USD"), from.AddDays(-10), to, cancellationToken);
        var converted = new List<MarketPrice>(dollars.Count);
        var next = 0;
        foreach (var price in dollars)
        {
            while (next < rates.Count && rates[next].PriceDate <= price.PriceDate) next++;
            if (next == 0) continue;
            var rate = rates[next - 1].Close;
            converted.Add(new MarketPrice(symbol, price.PriceDate, price.Open * rate, price.High * rate, price.Low * rate, price.Close * rate, price.Volume, "BRL"));
        }
        return converted;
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

        [JsonPropertyName("events")]
        public YahooChartEvents? Events { get; set; }
    }

    private sealed class YahooChartEvents
    {
        [JsonPropertyName("splits")]
        public Dictionary<string, YahooChartSplit>? Splits { get; set; }
    }

    private sealed class YahooChartSplit
    {
        [JsonPropertyName("date")]
        public long Date { get; set; }

        [JsonPropertyName("numerator")]
        public double Numerator { get; set; }

        [JsonPropertyName("denominator")]
        public double Denominator { get; set; }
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
