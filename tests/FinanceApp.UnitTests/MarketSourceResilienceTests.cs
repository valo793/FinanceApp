using System.Net;
using FinanceApp.Infrastructure.Services;
using FluentAssertions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace FinanceApp.UnitTests;

/// <summary>Market sources under throttling, outages and B3 listings (FI00 findings MKT-03, MKT-04, MKT-09, MKT-10; TG-18).</summary>
public sealed class MarketSourceResilienceTests
{
    private const string Chart = """
        {"chart":{"result":[{"meta":{"currency":"USD","exchangeTimezoneName":"America/New_York","regularMarketPrice":120.5,"longName":"NVIDIA Corporation"},
        "timestamp":[1717767000,1718026200],
        "events":{"splits":{"1718026200":{"date":1718026200,"numerator":10.0,"denominator":1.0,"splitRatio":"10:1"}},"dividends":{"1718112600":{"amount":0.01,"date":1718112600}}},
        "indicators":{"quote":[{"open":[1200.0,120.0],"high":[1210.0,122.0],"low":[1190.0,118.0],"close":[1208.88,121.79],"volume":[1,1]}]}}]}}
        """;

    private readonly List<TimeSpan> _waits = [];

    [Fact]
    public async Task A_throttled_request_waits_what_the_source_asks_and_tries_again()
    {
        var source = new Responses(Throttled(TimeSpan.FromSeconds(2)), Ok(Chart));
        var series = await Yahoo(source).GetDailySeriesAsync("NVDA", new(2024, 6, 1), new(2024, 6, 14), default);

        _waits.Should().Equal(TimeSpan.FromSeconds(2));
        source.Calls.Should().Be(2);
        series.Prices.Should().HaveCount(2);
    }

    [Fact]
    public async Task Without_retry_after_it_backs_off_and_then_reports_the_failure()
    {
        var source = new Responses(Status(HttpStatusCode.ServiceUnavailable));
        await FluentActions.Awaiting(() => Yahoo(source).GetDailySeriesAsync("NVDA", new(2024, 6, 1), new(2024, 6, 14), default))
            .Should().ThrowAsync<HttpRequestException>();

        _waits.Should().Equal(TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(4));
        source.Calls.Should().Be(1 + RetryAfterHandler.MaxRetries);
    }

    [Fact]
    public async Task A_wait_longer_than_worth_it_is_not_made()
    {
        var source = new Responses(Throttled(TimeSpan.FromHours(1)));
        await FluentActions.Awaiting(() => Yahoo(source).GetDailySeriesAsync("NVDA", new(2024, 6, 1), new(2024, 6, 14), default))
            .Should().ThrowAsync<HttpRequestException>();

        _waits.Should().BeEmpty();
        source.Calls.Should().Be(1);
    }

    [Fact]
    public async Task A_failed_quote_is_logged_with_its_ticker_and_status()
    {
        var log = new CapturingLog();
        var yahoo = new YahooFinancePriceService(new HttpClient(new Responses(Status(HttpStatusCode.InternalServerError))), log);

        (await yahoo.GetPricesAsync(["petr4"], default)).Should().BeEmpty();

        log.Lines.Should().ContainSingle(x => x.Contains("PETR4.SA") && x.Contains("500"));
    }

    [Fact]
    public async Task Validation_tells_an_unknown_ticker_from_a_source_that_is_down()
    {
        (await Plain(new Responses(Status(HttpStatusCode.NotFound))).ValidateTickerAsync("XPTO3", default))!.IsValid.Should().BeFalse();
        await FluentActions.Awaiting(() => Plain(new Responses(Status(HttpStatusCode.BadGateway))).ValidateTickerAsync("PETR4", default))
            .Should().ThrowAsync<MarketSourceUnavailableException>();
        await FluentActions.Awaiting(() => Plain(new Responses(_ => throw new HttpRequestException("offline"))).ValidateTickerAsync("PETR4", default))
            .Should().ThrowAsync<MarketSourceUnavailableException>();
    }

    [Fact]
    public async Task No_more_than_four_quotes_are_requested_at_once()
    {
        var source = new Responses(Ok(Chart)) { Latency = TimeSpan.FromMilliseconds(30) };
        var prices = await Plain(source).GetPricesAsync(Enumerable.Range(1, 12).Select(x => $"T{x}"), default);

        prices.Should().HaveCount(12);
        source.MostAtOnce.Should().BeInRange(2, YahooFinancePriceService.MaxParallelRequests);
    }

    [Fact]
    public async Task Splits_published_with_the_quotes_are_read()
    {
        var source = new Responses(Ok(Chart));
        var series = await Yahoo(source).GetDailySeriesAsync("NVDA", new(2024, 6, 1), new(2024, 6, 14), default);

        source.Urls.Single().Should().Contain("events=split");
        series.Splits.Should().ContainSingle();
        (series.Splits[0].Symbol, series.Splits[0].ExDate, series.Splits[0].Factor).Should().Be(("NVDA", new DateOnly(2024, 6, 10), 10m));
    }

    [Theory]
    [InlineData("EQUITY", "ISHARES IBOVESPA CLASSE DE ÍNDICE - RESPONSABILIDADE LIMITADA", "ISHARES BOVACI", "fund")] // BOVA11
    [InlineData("EQUITY", "HASHDEX NASDAQ CME CRYPTO INDEX FUNDO DE ÍNDICE - RESPONSABILIDADE LIMITADA", "HASHDEX NCI CI", "fund")] // HASH11
    [InlineData("EQUITY", "Cshg Logistica - Fundo De Investimento Imobiliario", "FII CSHG LOGCI", "fii")] // HGLG11
    [InlineData("EQUITY", "Xp Malls Fundo Investimentos Imobiliarios", "FII XP MALLSCI", "fii")] // XPML11
    [InlineData("EQUITY", "Transmissora Aliança de Energia Elétrica S.A.", "TAESA UNT", "stock")] // TAEE11, a unit
    [InlineData("EQUITY", "Petróleo Brasileiro S.A. - Petrobras", "PETROBRAS PN", "stock")]
    [InlineData("ETF", "SPDR S&P 500 ETF Trust", "SPDR S&P 500", "fund")]
    [InlineData("CRYPTOCURRENCY", "Bitcoin USD", "Bitcoin USD", "crypto")]
    public void Asset_types_come_from_what_the_listing_is_and_not_from_its_suffix(string instrument, string longName, string shortName, string expected) =>
        YahooFinancePriceService.AssetTypeOf(instrument, longName, shortName).Should().Be(expected);

    private YahooFinancePriceService Yahoo(HttpMessageHandler source) =>
        new(new HttpClient(new RetryAfterHandler(NullLogger<RetryAfterHandler>.Instance)
        {
            InnerHandler = source,
            Delay = (wait, _) => { _waits.Add(wait); return Task.CompletedTask; }
        }), NullLogger<YahooFinancePriceService>.Instance);

    private static YahooFinancePriceService Plain(HttpMessageHandler source) =>
        new(new HttpClient(source), NullLogger<YahooFinancePriceService>.Instance);

    private static Func<HttpRequestMessage, HttpResponseMessage> Ok(string json) =>
        _ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json) };

    private static Func<HttpRequestMessage, HttpResponseMessage> Status(HttpStatusCode status) =>
        _ => new HttpResponseMessage(status) { Content = new StringContent("") };

    private static Func<HttpRequestMessage, HttpResponseMessage> Throttled(TimeSpan retryAfter) =>
        _ => new HttpResponseMessage(HttpStatusCode.TooManyRequests)
        {
            Content = new StringContent(""),
            Headers = { RetryAfter = new System.Net.Http.Headers.RetryConditionHeaderValue(retryAfter) }
        };

    /// <summary>Answers in order and repeats the last answer.</summary>
    private sealed class Responses(params Func<HttpRequestMessage, HttpResponseMessage>[] answers) : HttpMessageHandler
    {
        private int _calls, _inFlight, _mostAtOnce;
        public int Calls => _calls;
        public int MostAtOnce => _mostAtOnce;
        public List<string> Urls { get; } = [];
        public TimeSpan Latency { get; init; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var call = Interlocked.Increment(ref _calls) - 1;
            lock (Urls) Urls.Add(request.RequestUri!.ToString());
            var now = Interlocked.Increment(ref _inFlight);
            int seen;
            while (now > (seen = _mostAtOnce) && Interlocked.CompareExchange(ref _mostAtOnce, now, seen) != seen) { }
            try
            {
                if (Latency > TimeSpan.Zero)
                    await Task.Delay(Latency, cancellationToken);
                return answers[Math.Min(call, answers.Length - 1)](request);
            }
            finally
            {
                Interlocked.Decrement(ref _inFlight);
            }
        }
    }

    private sealed class CapturingLog : ILogger<YahooFinancePriceService>
    {
        public List<string> Lines { get; } = [];
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            lock (Lines) Lines.Add(formatter(state, exception));
        }
    }
}
