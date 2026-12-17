using FinanceApp.Application.Abstractions;
using FinanceApp.Domain.Entities;
using FinanceApp.Domain.Enums;
using FinanceApp.Infrastructure.Services;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

namespace FinanceApp.IntegrationTests;

public sealed class MarketDataSyncTests
{
    private readonly FixedClock _clock = new(new DateTimeOffset(2026, 12, 11, 15, 0, 0, TimeSpan.Zero));
    private readonly FakeQuotes _quotes = new();
    private readonly FakeRates _rates = new();

    [PostgresFact]
    public async Task Syncing_twice_keeps_one_row_per_day_and_the_second_run_asks_only_for_recent_days()
    {
        await using var database = await MigratedAsync();
        await SyncAsync(database);
        var first = await CountsAsync(database);
        first.Prices.Should().BeGreaterThan(0);
        first.Rates.Should().BeGreaterThan(0);

        _quotes.Requests.Clear();
        _clock.UtcNow = _clock.UtcNow.AddHours(7);
        await SyncAsync(database);

        (await CountsAsync(database)).Should().Be(first);
        _quotes.Requests.Should().NotBeEmpty().And.OnlyContain(x => x.From >= new DateOnly(2026, 12, 1));
    }

    [PostgresFact]
    public async Task A_fresh_series_is_not_requested_again()
    {
        await using var database = await MigratedAsync();
        await SyncAsync(database);
        _clock.UtcNow = _clock.UtcNow.AddMinutes(15);

        (await SyncAsync(database)).Should().Be(0);
    }

    [PostgresFact]
    public async Task One_failing_series_is_recorded_and_does_not_stop_the_others()
    {
        await using var database = await MigratedAsync();
        _quotes.Failing.Add("PETR4.SA");
        _rates.Failing.Add(IndexCodes.Cdi);
        await SyncAsync(database);

        await using (var db = database.CreateContext())
        {
            (await db.MarketSyncStates.Where(x => x.LastError != null).Select(x => x.SeriesKey).ToListAsync())
                .Should().BeEquivalentTo("quote:PETR4.SA", "index:CDI");
            (await db.MarketPrices.Select(x => x.Symbol).Distinct().ToListAsync()).Should().Contain("^BVSP");
            (await db.IndexRates.Select(x => x.IndexCode).Distinct().ToListAsync()).Should().Contain(IndexCodes.Ipca);
        }

        _quotes.Failing.Clear();
        _rates.Failing.Clear();
        _clock.UtcNow = _clock.UtcNow.AddHours(2);
        (await SyncAsync(database)).Should().Be(2, "only the failed series are due after an hour");
        await using (var db = database.CreateContext())
            (await db.MarketSyncStates.CountAsync(x => x.LastError != null)).Should().Be(0);
    }

    [PostgresFact]
    public async Task A_split_that_rewrites_the_past_replaces_the_whole_history()
    {
        await using var database = await MigratedAsync();
        await SyncAsync(database);

        _quotes.Factor["PETR4.SA"] = 0.5m;
        _clock.UtcNow = _clock.UtcNow.AddHours(7);
        await SyncAsync(database);

        await using var db = database.CreateContext();
        (await db.MarketPrices.Where(x => x.Symbol == "PETR4.SA").Select(x => x.Close).Distinct().ToListAsync()).Should().Equal(50m);
        (await db.MarketPrices.Where(x => x.Symbol == "^BVSP").Select(x => x.Close).Distinct().ToListAsync()).Should().Equal(100m);
    }

    [PostgresFact]
    public async Task A_revised_ipca_month_older_than_the_overlap_is_updated()
    {
        await using var database = await MigratedAsync();
        await SyncAsync(database);

        var october = new DateOnly(2026, 10, 1);
        _rates.Revised[(IndexCodes.Ipca, october)] = 0.0099m;
        _clock.UtcNow = _clock.UtcNow.AddHours(7);
        await SyncAsync(database);

        await using var db = database.CreateContext();
        (await db.IndexRates.SingleAsync(x => x.IndexCode == IndexCodes.Ipca && x.RefDate == october)).Rate.Should().Be(0.0099m);
    }

    [PostgresFact]
    public async Task Splits_published_by_the_source_are_stored_once()
    {
        await using var database = await MigratedAsync();
        _quotes.Splits.Add(new MarketSplit("PETR4.SA", new DateOnly(2026, 12, 8), 2m));
        await SyncAsync(database);
        _clock.UtcNow = _clock.UtcNow.AddHours(7);
        await SyncAsync(database);

        await using var db = database.CreateContext();
        (await db.MarketSplits.Select(x => new { x.Symbol, x.ExDate, x.Factor }).ToListAsync())
            .Should().ContainSingle().Which.Should().Be(new { Symbol = "PETR4.SA", ExDate = new DateOnly(2026, 12, 8), Factor = 2m });
    }

    [PostgresFact]
    public async Task An_older_operation_extends_the_history_backwards_without_waiting()
    {
        await using var database = await MigratedAsync();
        await SyncAsync(database);
        await using (var db = database.CreateContext())
        {
            var investment = await db.Investments.SingleAsync();
            db.InvestmentEvents.Add(InvestmentEvent.Opening(investment.UserId, investment.Id, new DateOnly(2020, 3, 2), 10, 20));
            await db.SaveChangesAsync();
        }

        _clock.UtcNow = _clock.UtcNow.AddMinutes(15);
        await SyncAsync(database);

        await using (var db = database.CreateContext())
        {
            (await db.MarketPrices.Where(x => x.Symbol == "PETR4.SA").MinAsync(x => x.PriceDate)).Should().Be(new DateOnly(2020, 3, 2));
            (await db.IndexRates.Where(x => x.IndexCode == IndexCodes.Cdi).MinAsync(x => x.RefDate)).Should().BeOnOrBefore(new DateOnly(2020, 3, 2));
        }
    }

    [PostgresFact]
    public async Task Foreign_quotes_bring_their_exchange_rate()
    {
        await using var database = await MigratedAsync();
        await SyncAsync(database);
        await using var db = database.CreateContext();
        (await db.MarketPrices.AnyAsync(x => x.Symbol == "USDBRL=X")).Should().BeTrue();
    }

    private async Task<int> SyncAsync(TestDatabase database)
    {
        await using var db = database.CreateContext();
        return await new MarketDataSync(db, _quotes, _rates, _clock, NullLogger<MarketDataSync>.Instance).RunAsync(default);
    }

    private static async Task<(int Prices, int Rates)> CountsAsync(TestDatabase database)
    {
        await using var db = database.CreateContext();
        return (await db.MarketPrices.CountAsync(), await db.IndexRates.CountAsync());
    }

    private static async Task<TestDatabase> MigratedAsync()
    {
        var database = await TestDatabase.CreateAsync();
        await using var db = database.CreateContext();
        await db.Database.MigrateAsync();
        await db.Database.ExecuteSqlRawAsync("""
            INSERT INTO investments ("Id","UserId","WalletId","Name","Ticker","CurrencyCode","RiskLevel","IsActive","ProjectionEnabled","CreatedAt","UpdatedAt","LockVersion","AssetType","AveragePrice","CurrentPrice","Quantity","IsWatchlist")
            VALUES (gen_random_uuid(),'00000000-0000-0000-0000-000000000001',gen_random_uuid(),'Ação','petr4','BRL','low',true,true,now(),now(),1,'stock',10,12,0,false);
            """);
        return database;
    }

    private static IEnumerable<DateOnly> Days(DateOnly from, DateOnly to)
    {
        for (var day = from; day <= to; day = day.AddDays(1))
            yield return day;
    }

    private sealed class FakeQuotes : IMarketQuoteSource
    {
        public List<(string Symbol, DateOnly From)> Requests { get; } = [];
        public HashSet<string> Failing { get; } = [];
        public Dictionary<string, decimal> Factor { get; } = [];
        public List<MarketSplit> Splits { get; } = [];

        public Task<MarketSeries> GetDailySeriesAsync(string symbol, DateOnly from, DateOnly to, CancellationToken cancellationToken)
        {
            Requests.Add((symbol, from));
            if (Failing.Contains(symbol))
                throw new HttpRequestException("down");
            var price = 100m * Factor.GetValueOrDefault(symbol, 1m);
            var currency = symbol == "^GSPC" ? "USD" : "BRL";
            return Task.FromResult(new MarketSeries(
                Days(from, to).Select(day => new MarketPrice(symbol, day, price, price, price, price, 1, currency)).ToList(),
                Splits.Where(x => x.Symbol == symbol && x.ExDate >= from && x.ExDate <= to).Select(x => new MarketSplit(x.Symbol, x.ExDate, x.Factor)).ToList()));
        }
    }

    private sealed class FakeRates : IIndexRateSource
    {
        public HashSet<string> Failing { get; } = [];
        public Dictionary<(string Index, DateOnly Date), decimal> Revised { get; } = [];

        public Task<IReadOnlyList<IndexRate>> GetRatesAsync(string indexCode, DateOnly from, DateOnly to, CancellationToken cancellationToken)
        {
            if (Failing.Contains(indexCode))
                throw new HttpRequestException("down");
            return Task.FromResult<IReadOnlyList<IndexRate>>(
                Days(from, to).Where(x => indexCode != IndexCodes.Ipca || x.Day == 1).Select(x => new IndexRate(indexCode, x, Revised.GetValueOrDefault((indexCode, x), 0.0005m))).ToList());
        }
    }
}
