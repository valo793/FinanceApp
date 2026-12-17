using System.Net;
using FinanceApp.Domain.Enums;
using FinanceApp.Domain.Services;
using FinanceApp.Infrastructure.Services;
using FluentAssertions;
using Xunit;

namespace FinanceApp.UnitTests;

public sealed class MarketSourcesTests
{
    [Theory]
    [InlineData(" petr4 ", "PETR4.SA")]
    [InlineData("HGLG11", "HGLG11.SA")]
    [InlineData("PETR4.SA", "PETR4.SA")]
    [InlineData("AAPL", "AAPL")]
    [InlineData("BTC-USD", "BTC-USD")]
    [InlineData(null, "")]
    public void Tickers_are_normalised_for_the_quote_source(string? ticker, string expected) =>
        MarketSymbols.Normalize(ticker).Should().Be(expected);

    [Fact]
    public async Task Central_bank_percentages_become_fractions()
    {
        var rates = await Cdi(new(HttpStatusCode.OK, """[{"data":"01/12/2026","valor":"0.050788"},{"data":"02/12/2026","valor":"0.050788"}]"""));
        rates.Should().HaveCount(2);
        rates[0].RefDate.Should().Be(new DateOnly(2026, 12, 1));
        rates[0].Rate.Should().Be(0.00050788m);
    }

    [Fact]
    public async Task Central_bank_answers_404_when_the_window_is_empty() =>
        (await Cdi(new(HttpStatusCode.NotFound, """{"erro":{"statusCode":404,"detail":"Value(s) not found"}}"""))).Should().BeEmpty();

    [Fact]
    public async Task Central_bank_outage_is_an_error_and_not_an_empty_series() =>
        await FluentActions.Awaiting(() => Cdi(new(HttpStatusCode.BadGateway, ""))).Should().ThrowAsync<HttpRequestException>();

    [Fact]
    public async Task Long_periods_are_split_into_windows_that_the_central_bank_accepts()
    {
        var handler = new StubHandler(HttpStatusCode.OK, "[]");
        await new CentralBankRateSource(new HttpClient(handler)).GetRatesAsync(IndexCodes.Cdi, new(2006, 1, 1), new(2026, 12, 11), default);
        handler.Urls.Should().HaveCount(3);
        handler.Urls[0].Should().Contain("dataInicial=01/01/2006&dataFinal=31/12/2014");
        handler.Urls[2].Should().Contain("dataInicial=01/01/2024&dataFinal=11/12/2026");
    }

    [Fact]
    public async Task Quotes_are_dated_where_the_exchange_is()
    {
        // 2026-06-14T23:00Z is Monday the 15th in London, where exchange rates are dated.
        const string json = """
            {"chart":{"result":[{"meta":{"currency":"BRL","gmtoffset":0,"exchangeTimezoneName":"Europe/London","regularMarketPrice":5.5},
            "timestamp":[1781478000,1781564400,1781600000],
            "indicators":{"quote":[{"open":[5.1,null,5.3],"high":[5.2,null,5.4],"low":[5.0,null,5.2],"close":[5.15,null,5.35],"volume":[0,null,0]}]}}]}}
            """;
        var prices = await Yahoo(new(HttpStatusCode.OK, json)).GetDailyPricesAsync("USDBRL=X", new(2026, 6, 15), new(2026, 6, 30), default);
        prices.Select(x => (x.PriceDate, x.Close)).Should().Equal((new DateOnly(2026, 6, 15), 5.15m), (new DateOnly(2026, 6, 16), 5.35m));
    }

    [Fact]
    public async Task Quote_failure_throws_for_the_sync_and_stays_silent_for_the_existing_charts()
    {
        var yahoo = Yahoo(new(HttpStatusCode.TooManyRequests, ""));
        await FluentActions.Awaiting(() => yahoo.GetDailyPricesAsync("PETR4.SA", new(2026, 6, 1), new(2026, 6, 2), default)).Should().ThrowAsync<HttpRequestException>();
        (await yahoo.GetHistoricalCandlesticksAsync("PETR4", new(2026, 6, 1), new(2026, 6, 2), default)).Should().BeEmpty();
    }

    [Theory]
    [InlineData("BTC-BRL", "BTC-USD")]
    [InlineData("BTC-USD", null)]
    [InlineData("PETR4.SA", null)]
    [InlineData("-BRL", null)]
    public void Cryptocurrencies_in_reais_have_a_dollar_pair(string symbol, string? expected) =>
        MarketSymbols.DollarPair(symbol).Should().Be(expected);

    [Fact]
    public async Task Cryptocurrencies_in_reais_use_the_dollar_of_the_day_or_the_last_one_before_it()
    {
        // Friday the 4th to Monday the 7th of December 2026; the dollar has no quote on the weekend.
        var prices = await Crypto().GetDailyPricesAsync("BTC-BRL", new(2026, 12, 4), new(2026, 12, 7), default);

        prices.Select(x => (x.PriceDate, x.Close)).Should().Equal(
            (new DateOnly(2026, 12, 4), 500m), (new DateOnly(2026, 12, 5), 1000m), (new DateOnly(2026, 12, 6), 1500m), (new DateOnly(2026, 12, 7), 2400m));
        prices.Should().OnlyContain(x => x.Symbol == "BTC-BRL" && x.CurrencyCode == "BRL");
    }

    [Fact]
    public async Task Cryptocurrencies_in_reais_have_a_current_price_under_their_own_ticker()
    {
        (await Crypto().GetPricesAsync(["btc-brl"], default)).Should().Equal(new Dictionary<string, decimal> { ["btc-brl"] = 2400m });

        var ticker = await Crypto().ValidateTickerAsync("BTC-BRL", default);
        ticker.Should().BeEquivalentTo(new { IsValid = true, Name = "Bitcoin", CurrentPrice = 2400m, CurrencyCode = "BRL", AssetType = "crypto" });
    }

    [Theory]
    [InlineData("BTC-USD")]
    [InlineData("USDBRL")]
    public async Task Without_one_of_the_two_quotes_there_is_no_price_instead_of_a_wrong_one(string failing)
    {
        var yahoo = Crypto(failing);
        (await yahoo.GetPricesAsync(["BTC-BRL"], default)).Should().BeEmpty();
        if (failing == "USDBRL")
            // The coin exists; without the dollar the check could not be made, which is not "ticker not found" (FI13).
            await FluentActions.Awaiting(() => yahoo.ValidateTickerAsync("BTC-BRL", default)).Should().ThrowAsync<MarketSourceUnavailableException>();
        else
            (await yahoo.ValidateTickerAsync("BTC-BRL", default))!.IsValid.Should().BeFalse();
        await FluentActions.Awaiting(() => yahoo.GetDailyPricesAsync("BTC-BRL", new(2026, 12, 4), new(2026, 12, 7), default)).Should().ThrowAsync<HttpRequestException>();
    }

    private static YahooFinancePriceService Crypto(string? failing = null) =>
        new(new HttpClient(new CryptoHandler(failing)), Microsoft.Extensions.Logging.Abstractions.NullLogger<YahooFinancePriceService>.Instance);

    /// <summary>Bitcoin at 100, 200, 300 and 400 dollars from Friday to Monday; the dollar at 5 on Friday and 6 on Monday.</summary>
    private sealed class CryptoHandler(string? failing) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var url = request.RequestUri!.ToString();
            if (failing is not null && url.Contains(failing))
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
            var body = url.Contains("BTC-USD")
                ? Chart("USD", "CRYPTOCURRENCY", "Bitcoin USD", 400, (4, 100), (5, 200), (6, 300), (7, 400))
                : url.Contains("USDBRL") ? Chart("BRL", "CURRENCY", "USD/BRL", 6, (4, 5), (7, 6))
                : throw new InvalidOperationException($"Unexpected request: {url}");
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body) });
        }

        private static string Chart(string currency, string type, string name, int price, params (int Day, int Close)[] days)
        {
            var closes = string.Join(",", days.Select(x => x.Close));
            var times = string.Join(",", days.Select(x => new DateTimeOffset(2026, 12, x.Day, 12, 0, 0, TimeSpan.Zero).ToUnixTimeSeconds()));
            return $$$"""
                {"chart":{"result":[{"meta":{"currency":"{{{currency}}}","exchangeTimezoneName":"UTC","instrumentType":"{{{type}}}","shortName":"{{{name}}}","regularMarketPrice":{{{price}}}},
                "timestamp":[{{{times}}}],
                "indicators":{"quote":[{"open":[{{{closes}}}],"high":[{{{closes}}}],"low":[{{{closes}}}],"close":[{{{closes}}}],"volume":[{{{closes}}}]}]}}]}}
                """;
        }
    }

    private static Task<IReadOnlyList<Domain.Entities.IndexRate>> Cdi(StubHandler handler) =>
        new CentralBankRateSource(new HttpClient(handler)).GetRatesAsync(IndexCodes.Cdi, new(2026, 12, 1), new(2026, 12, 11), default);

    private static YahooFinancePriceService Yahoo(StubHandler handler) => new(new HttpClient(handler), Microsoft.Extensions.Logging.Abstractions.NullLogger<YahooFinancePriceService>.Instance);

    private sealed class StubHandler(HttpStatusCode status, string body) : HttpMessageHandler
    {
        public List<string> Urls { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Urls.Add(request.RequestUri!.ToString());
            return Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(body) });
        }
    }
}
