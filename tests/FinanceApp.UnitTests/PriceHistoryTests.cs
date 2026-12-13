using FinanceApp.Desktop.Controls.Charts;
using FluentAssertions;
using Xunit;

namespace FinanceApp.UnitTests;

public sealed class PriceHistoryTests
{
    private static (DateOnly, decimal) Quote(int month, int day, decimal close) => (new DateOnly(2026, month, day), close);

    [Fact]
    public void A_month_is_worth_its_last_quote_whatever_the_order()
    {
        var months = PriceHistory.Monthly([Quote(11, 30, 12), Quote(11, 3, 10), Quote(12, 1, 11)], []);

        months.Select(x => x.Close).Should().Equal(12m, 11m);
        months[0].Month.Should().Be(new DateOnly(2026, 11, 1));
    }

    [Fact]
    public void A_month_without_quotes_stays_as_a_gap()
    {
        PriceHistory.Monthly([Quote(9, 30, 10), Quote(11, 30, 12)], []).Select(x => x.Close).Should().Equal(10m, null, 12m);
    }

    [Fact]
    public void Trades_land_on_their_month_and_those_outside_the_quotes_are_left_out()
    {
        Trade early = new(new(2026, 8, 5), true, 1, 9), sale = new(new(2026, 11, 20), false, 1, 12), purchase = new(new(2026, 11, 2), true, 2, 10);

        var months = PriceHistory.Monthly([Quote(10, 30, 10), Quote(11, 30, 12)], [early, sale, purchase]);

        months[0].Trades.Should().BeEmpty();
        months[1].Trades.Should().Equal(purchase, sale);
    }

    [Fact]
    public void No_quotes_means_no_months() => PriceHistory.Monthly([], [new(new(2026, 11, 2), true, 2, 10)]).Should().BeEmpty();

    [Fact]
    public void Conversion_uses_the_rate_of_the_day_or_the_last_one_before_it()
    {
        // The 7th and the 8th are a weekend: no exchange rate.
        var converted = PriceHistory.Convert([Quote(11, 5, 100), Quote(11, 6, 100), Quote(11, 8, 110), Quote(11, 9, 110)], [Quote(11, 9, 6), Quote(11, 6, 5)]);

        converted.Should().Equal(Quote(11, 6, 500), Quote(11, 8, 550), Quote(11, 9, 660));
    }

    [Theory]
    [InlineData("BTC-BRL", "BTC-USD")]
    [InlineData(" eth-brl ", "ETH-USD")]
    [InlineData("BTC-USD", null)]
    [InlineData("PETR4", null)]
    [InlineData("-BRL", null)]
    [InlineData(null, null)]
    public void Only_crypto_in_reais_has_a_dollar_pair(string? ticker, string? pair) => PriceHistory.DollarPair(ticker).Should().Be(pair);
}
