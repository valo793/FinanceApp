using FinanceApp.Domain.Entities;
using FinanceApp.Infrastructure.Services;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

namespace FinanceApp.IntegrationTests;

/// <summary>The snapshot worker records only what it sees today, never an estimated past (FI00 findings FIN-11, SIM-03; TG-09).</summary>
public sealed class SnapshotRecorderTests
{
    private static readonly DateOnly Today = new(2026, 12, 16);

    [PostgresFact]
    public async Task A_run_after_days_away_records_today_only()
    {
        await using var database = await TestDatabase.CreateAsync();
        var (user, account, cdb, _) = await SeedAsync(database);
        await using (var db = database.CreateContext())
        {
            db.Add(new BalanceSnapshot(user, account, 900m, Today.AddDays(-10)));
            db.Add(new InvestmentSnapshot(user, cdb, 4_000m, Today.AddDays(-10)));
            await db.SaveChangesAsync();
        }

        await using (var db = database.CreateContext())
            (await Recorder(db).RecordTodayAsync(default)).Should().Be(1);

        await using var check = database.CreateContext();
        (await check.BalanceSnapshots.OrderBy(x => x.SnapshotDate).Select(x => new { x.SnapshotDate, x.Balance }).ToListAsync())
            .Should().Equal(new { SnapshotDate = Today.AddDays(-10), Balance = 900m }, new { SnapshotDate = Today, Balance = 1_000m });
        (await check.InvestmentSnapshots.OrderBy(x => x.SnapshotDate).Select(x => new { x.SnapshotDate, x.Value }).ToListAsync())
            .Should().Equal(new { SnapshotDate = Today.AddDays(-10), Value = 4_000m }, new { SnapshotDate = Today, Value = 5_500m });
    }

    [PostgresFact]
    public async Task A_first_run_writes_nothing_before_today_and_skips_the_watchlist()
    {
        await using var database = await TestDatabase.CreateAsync();
        var (_, account, cdb, _) = await SeedAsync(database);

        await using (var db = database.CreateContext())
            await Recorder(db).RecordTodayAsync(default);

        await using var check = database.CreateContext();
        (await check.BalanceSnapshots.AnyAsync(x => x.SnapshotDate < Today)).Should().BeFalse();
        (await check.InvestmentSnapshots.AnyAsync(x => x.SnapshotDate < Today)).Should().BeFalse();
        (await check.BalanceSnapshots.SingleAsync()).AccountId.Should().Be(account);
        (await check.InvestmentSnapshots.SingleAsync()).InvestmentId.Should().Be(cdb);
    }

    [PostgresFact]
    public async Task A_second_run_the_same_day_updates_the_day()
    {
        await using var database = await TestDatabase.CreateAsync();
        var (_, _, cdb, _) = await SeedAsync(database);
        await using (var db = database.CreateContext())
            await Recorder(db).RecordTodayAsync(default);

        await using (var db = database.CreateContext())
        {
            (await db.Accounts.SingleAsync()).RecalculateBalance(-250m);
            (await db.Investments.SingleAsync(x => x.Id == cdb)).UpdateCurrentPrice(1_200m);
            await db.SaveChangesAsync();
        }
        await using (var db = database.CreateContext())
            await Recorder(db).RecordTodayAsync(default);

        await using var check = database.CreateContext();
        (await check.BalanceSnapshots.SingleAsync()).Balance.Should().Be(750m);
        (await check.InvestmentSnapshots.SingleAsync()).Value.Should().Be(6_000m);
    }

    private static SnapshotRecorder Recorder(Infrastructure.Persistence.FinanceDbContext db) =>
        new(db, new FixedClock(new DateTimeOffset(Today.ToDateTime(new TimeOnly(15, 0)), TimeSpan.Zero)), NullLogger<SnapshotRecorder>.Instance);

    /// <summary>A person with an account of R$ 1.000, a CDB 100% CDI worth R$ 5.500 and an asset on the watchlist.</summary>
    private static async Task<(Guid User, Guid Account, Guid Cdb, Guid Watched)> SeedAsync(TestDatabase database)
    {
        await using var db = database.CreateContext();
        await db.Database.MigrateAsync();
        var user = new User("bia@example.test", "hash");
        db.Add(user);
        await db.SaveChangesAsync();
        var account = new Account(user.Id, "Conta", "checking", "BRL", 1_000m, true, true);
        var cdb = new Investment(user.Id, Guid.Empty, "CDB", null, "cdb", 5, 1_000m, 1_100m, "BRL", "low", indexerType: "cdi", indexerRate: 100m);
        var watched = new Investment(user.Id, Guid.Empty, "PETR4", "PETR4.SA", "stock", 0, 0, 38m, "BRL", "moderate", isWatchlist: true);
        db.AddRange(account, cdb, watched);
        await db.SaveChangesAsync();
        return (user.Id, account.Id, cdb.Id, watched.Id);
    }
}
