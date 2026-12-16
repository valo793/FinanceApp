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
