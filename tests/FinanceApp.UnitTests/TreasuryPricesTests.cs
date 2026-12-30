using System.Net;
using System.Text;
using FinanceApp.Domain.Services;
using FinanceApp.Infrastructure.Services;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace FinanceApp.UnitTests;

public sealed class TreasuryPricesTests
{
    private const string File = """
        Tipo Titulo;Data Vencimento;Data Base;Taxa Compra Manha;Taxa Venda Manha;PU Compra Manha;PU Venda Manha;PU Base Manha
        Tesouro Selic;01/03/2029;29/12/2026;0,06;0,07;20590,03;20575,04;20575,04
        Tesouro Selic;01/03/2029;28/12/2026;0,06;0,07;20579,82;20564,84;20564,84
        Tesouro IPCA+;15/05/2045;29/12/2026;7,20;7,32;1200,00;1190,00;1190,00
        Tesouro IPCA+ com Juros Semestrais;15/05/2045;29/12/2026;7,29;7,41;4250,10;4200,49;4200,49
        Tesouro Prefixado;01/01/2029;29/12/2026;13,49;13,61;778,11;0,00;0,00
        Tesouro Novo;01/01/2040;29/12/2026;1,00;1,00;1,00;1,00;1,00
        """;

    [Theory]
    [InlineData("Tesouro Selic", 2029, "TD-SELIC-2029")]
    [InlineData("Tesouro Renda+ Aposentadoria Extra", 2064, "TD-RENDA-2064")]
    [InlineData("Tesouro Prefixado", 2010, null)]
    [InlineData("Tesouro Novo", 2040, null)]
    public void Bonds_have_one_symbol_each(string kind, int year, string? symbol) =>
        TreasuryBonds.SymbolOf(kind, new DateOnly(year, 1, 1)).Should().Be(symbol);

    [Fact]
    public void The_symbol_survives_the_normalisation_of_tickers() =>
        MarketSymbols.Normalize(" td-selic-2029 ").Should().Be("TD-SELIC-2029");

    [Fact]
    public async Task Prices_are_the_ones_the_treasury_pays_in_date_order()
    {
        var series = await Router(new Handler()).GetDailySeriesAsync("TD-SELIC-2029", new(2026, 12, 1), new(2026, 12, 31), default);
        series.Prices.Select(x => (x.PriceDate.Day, x.Close, x.CurrencyCode)).Should().Equal((28, 20564.84m, "BRL"), (29, 20575.04m, "BRL"));
        series.Splits.Should().BeEmpty();
    }

    [Fact]
    public async Task Bonds_of_one_year_are_not_mixed()
    {
        var prices = await Router(new Handler()).GetPricesAsync(["TD-IPCA-2045", "TD-IPCAJ-2045"], default);
        prices.Should().BeEquivalentTo(new Dictionary<string, decimal> { ["TD-IPCA-2045"] = 1190m, ["TD-IPCAJ-2045"] = 4200.49m });
    }

    [Fact]
    public async Task A_day_without_a_price_is_left_out() =>
        (await Router(new Handler()).GetDailySeriesAsync("TD-PRE-2029", new(2026, 12, 1), new(2026, 12, 31), default)).Prices.Should().BeEmpty();

    [Fact]
    public async Task One_download_serves_every_bond()
    {
        var handler = new Handler();
        var router = Router(handler);
        await router.GetDailySeriesAsync("TD-SELIC-2029", new(2026, 12, 1), new(2026, 12, 31), default);
        await router.GetDailySeriesAsync("TD-IPCAJ-2045", new(2026, 12, 1), new(2026, 12, 31), default);
        handler.Urls.Should().Equal(TreasuryPriceSource.FileUrl);
    }

    [Fact]
    public async Task Validation_names_the_bond()
    {
        var known = await Router(new Handler()).ValidateTickerAsync("td-ipcaj-2045", default);
        known.Should().BeEquivalentTo(new { IsValid = true, Name = "Tesouro IPCA+ com Juros Semestrais (vencimento 2045)", CurrentPrice = 4200.49m, AssetType = "tesouro" });
        (await Router(new Handler()).ValidateTickerAsync("TD-SELIC-2099", default))!.IsValid.Should().BeFalse();
    }

    [Fact]
    public async Task An_outage_or_a_changed_file_is_an_error_for_the_sync_and_silent_for_the_charts()
    {
        foreach (var handler in new[] { new Handler { Status = HttpStatusCode.BadGateway }, new Handler { Body = "Outra;Coisa\n1;2" } })
        {
            var router = Router(handler);
            await FluentActions.Awaiting(() => router.GetDailySeriesAsync("TD-SELIC-2029", new(2026, 12, 1), new(2026, 12, 31), default)).Should().ThrowAsync<Exception>();
            (await router.GetHistoricalCandlesticksAsync("TD-SELIC-2029", new(2026, 12, 1), new(2026, 12, 31), default)).Should().BeEmpty();
            await FluentActions.Awaiting(() => router.ValidateTickerAsync("TD-SELIC-2029", default)).Should().ThrowAsync<MarketSourceUnavailableException>();
        }
    }

    private static MarketPriceRouter Router(Handler handler)
    {
        var client = new HttpClient(handler);
        return new(new YahooFinancePriceService(client, NullLogger<YahooFinancePriceService>.Instance),
            new TreasuryPriceSource(client, new TreasuryPriceCache(TimeProvider.System)), NullLogger<MarketPriceRouter>.Instance);
    }

    private sealed class Handler : HttpMessageHandler
    {
        public HttpStatusCode Status { get; init; } = HttpStatusCode.OK;
        public string Body { get; init; } = File;
        public List<string> Urls { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Urls.Add(request.RequestUri!.ToString());
            return Task.FromResult(new HttpResponseMessage(Status) { Content = new StringContent(Body, Encoding.Latin1) });
        }
    }
}
