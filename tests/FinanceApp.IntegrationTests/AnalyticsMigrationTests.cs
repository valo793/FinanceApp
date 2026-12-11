using FinanceApp.Infrastructure.Persistence;
using FinanceApp.Infrastructure.Services;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace FinanceApp.IntegrationTests;

public sealed class AnalyticsMigrationTests
{
    private const string BeforeAnalytics = "20260713022958_AddInvestmentIsPinned";

    [PostgresFact]
    public async Task Legacy_database_migrates_backfills_and_rolls_back_without_losing_positions()
    {
        await using var database = await TestDatabase.CreateAsync();
        await using (var legacy = database.CreateContext())
        {
            await legacy.GetService<IMigrator>().MigrateAsync(BeforeAnalytics);
            await legacy.Database.ExecuteSqlRawAsync(LegacyRows);
        }

        var before = await PositionsAsync(database);

        await using (var db = database.CreateContext())
        {
            await db.Database.MigrateAsync();
            (await Backfill(db).RunAsync(dryRun: true, default)).Should().HaveCount(4);
        }

        await using (var db = database.CreateContext())
        {
            (await db.InvestmentEvents.CountAsync()).Should().Be(0, "a dry run writes nothing");
            var changes = await Backfill(db).RunAsync(dryRun: false, default);
            changes.Select(x => x.Kind).Should().BeEquivalentTo("opening", "opening", "adjustment", "price_mark");
        }

        await using (var db = database.CreateContext())
        {
            (await Backfill(db).RunAsync(dryRun: false, default)).Should().BeEmpty();
            var userIds = await db.Investments.Select(x => x.UserId).Distinct().ToListAsync();
            foreach (var userId in userIds)
                await new CustodyService(db, new SystemClock()).RecalculateAllPositionsAsync(userId, default);
        }

        (await PositionsAsync(database)).Should().Equal(before, "replaying the ledger must reproduce what users registered");

        await using (var db = database.CreateContext())
        {
            await db.GetService<IMigrator>().MigrateAsync(BeforeAnalytics);
        }

        (await PositionsAsync(database)).Should().Equal(before);
    }

    [PostgresFact]
    public async Task Model_has_no_change_without_a_migration()
    {
        await using var database = await TestDatabase.CreateAsync();
        await using var db = database.CreateContext();
        db.Database.HasPendingModelChanges().Should().BeFalse();
    }

    private static AnalyticsBackfill Backfill(FinanceDbContext db) =>
        new(db, new CustodyService(db, new SystemClock()), new SystemClock());

    private static async Task<List<string>> PositionsAsync(TestDatabase database)
    {
        await using var db = database.CreateContext();
        return await db.Database
            .SqlQueryRaw<string>("""SELECT "Name" || ' ' || trim_scale("Quantity") || ' ' || trim_scale("AveragePrice") AS "Value" FROM investments WHERE NOT "IsWatchlist" ORDER BY "Name" """)
            .ToListAsync();
    }

    /// <summary>The ways positions exist today: bought, only registered, edited after buying, and watched.</summary>
    private const string LegacyRows = """
        INSERT INTO investments ("Id","UserId","WalletId","Name","Ticker","CurrencyCode","RiskLevel","IsActive","ProjectionEnabled","CreatedAt","UpdatedAt","LockVersion","AssetType","AveragePrice","CurrentPrice","Quantity","IsWatchlist","PurchaseDate")
        VALUES
        ('00000000-0000-0000-0000-0000000000a1','00000000-0000-0000-0000-000000000001',gen_random_uuid(),'Comprado','AAAA3','BRL','low',true,true,now(),now(),1,'stock',15,20,200,false,null),
        ('00000000-0000-0000-0000-0000000000a2','00000000-0000-0000-0000-000000000001',gen_random_uuid(),'Cadastrado','BBBB3','BRL','low',true,true,now(),now(),1,'stock',10,12,100,false,'2025-03-01'),
        ('00000000-0000-0000-0000-0000000000a3','00000000-0000-0000-0000-000000000001',gen_random_uuid(),'Editado','CCCC3','BRL','low',true,true,now(),now(),1,'stock',9.5,12,70,false,null),
        ('00000000-0000-0000-0000-0000000000a4','00000000-0000-0000-0000-000000000002',gen_random_uuid(),'CDB',null,'BRL','low',true,true,now(),now(),1,'cdb',1000,1080.55,2,false,'2026-01-10'),
        ('00000000-0000-0000-0000-0000000000a5','00000000-0000-0000-0000-000000000002',gen_random_uuid(),'Seguido','DDDD3','BRL','low',true,true,now(),now(),1,'stock',0,12,0,true,null);

        INSERT INTO transactions ("Id","UserId","TransactionType","Status","Description","Priority","CompetenceDate","AmountActual","CurrencyCode","IsFixed","OriginType","CreatedAt","UpdatedAt","LockVersion","IsDeleted","InvestmentId","InvestmentQuantity","UnitPrice")
        VALUES
        (gen_random_uuid(),'00000000-0000-0000-0000-000000000001','investment_buy','confirmed','c1','normal','2026-01-05',1000,'BRL',false,'manual',now(),now(),1,false,'00000000-0000-0000-0000-0000000000a1',100,10),
        (gen_random_uuid(),'00000000-0000-0000-0000-000000000001','investment_buy','confirmed','c2','normal','2026-02-05',2000,'BRL',false,'manual',now(),now(),1,false,'00000000-0000-0000-0000-0000000000a1',100,20),
        (gen_random_uuid(),'00000000-0000-0000-0000-000000000001','investment_buy','confirmed','c3','normal','2026-02-05',500,'BRL',false,'manual',now(),now(),1,false,'00000000-0000-0000-0000-0000000000a3',50,10);
        """;
}
