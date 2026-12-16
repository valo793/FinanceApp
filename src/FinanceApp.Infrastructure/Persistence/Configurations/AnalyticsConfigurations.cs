using FinanceApp.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace FinanceApp.Infrastructure.Persistence.Configurations;

public sealed class InvestmentEventConfiguration : IEntityTypeConfiguration<InvestmentEvent>
{
    public void Configure(EntityTypeBuilder<InvestmentEvent> builder)
    {
        builder.ToTable("investment_events");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.EventType).HasMaxLength(20).IsRequired();
        builder.Property(x => x.QuantityDelta).HasPrecision(28, 8);
        builder.Property(x => x.CostDelta).HasPrecision(28, 8);
        builder.Property(x => x.SplitFactor).HasPrecision(18, 8);
        builder.Property(x => x.LockVersion).IsConcurrencyToken();
        builder.HasIndex(x => new { x.UserId, x.InvestmentId, x.EventDate });
        builder.HasOne<Investment>().WithMany().HasForeignKey(x => x.InvestmentId).OnDelete(DeleteBehavior.Cascade);
    }
}

public sealed class InvestmentPriceMarkConfiguration : IEntityTypeConfiguration<InvestmentPriceMark>
{
    public void Configure(EntityTypeBuilder<InvestmentPriceMark> builder)
    {
        builder.ToTable("investment_price_marks");
        builder.HasKey(x => new { x.InvestmentId, x.MarkDate });
        builder.Property(x => x.UnitPrice).HasPrecision(19, 4);
        builder.HasIndex(x => x.UserId);
        builder.HasOne<Investment>().WithMany().HasForeignKey(x => x.InvestmentId).OnDelete(DeleteBehavior.Cascade);
    }
}

public sealed class MarketPriceConfiguration : IEntityTypeConfiguration<MarketPrice>
{
    public void Configure(EntityTypeBuilder<MarketPrice> builder)
    {
        builder.ToTable("market_prices");
        builder.HasKey(x => new { x.Symbol, x.PriceDate });
        builder.Property(x => x.Symbol).HasMaxLength(40);
        builder.Property(x => x.Open).HasPrecision(24, 10);
        builder.Property(x => x.High).HasPrecision(24, 10);
        builder.Property(x => x.Low).HasPrecision(24, 10);
        builder.Property(x => x.Close).HasPrecision(24, 10);
        builder.Property(x => x.CurrencyCode).HasMaxLength(3).IsFixedLength().IsRequired();
    }
}

public sealed class MarketSplitConfiguration : IEntityTypeConfiguration<MarketSplit>
{
    public void Configure(EntityTypeBuilder<MarketSplit> builder)
    {
        builder.ToTable("market_splits");
        builder.HasKey(x => new { x.Symbol, x.ExDate });
        builder.Property(x => x.Symbol).HasMaxLength(40);
        builder.Property(x => x.Factor).HasPrecision(18, 8);
    }
}

public sealed class IndexRateConfiguration : IEntityTypeConfiguration<IndexRate>
{
    public void Configure(EntityTypeBuilder<IndexRate> builder)
    {
        builder.ToTable("index_rates");
        builder.HasKey(x => new { x.IndexCode, x.RefDate });
        builder.Property(x => x.IndexCode).HasMaxLength(20);
        builder.Property(x => x.Rate).HasPrecision(18, 10);
    }
}

public sealed class MarketSyncStateConfiguration : IEntityTypeConfiguration<MarketSyncState>
{
    public void Configure(EntityTypeBuilder<MarketSyncState> builder)
    {
        builder.ToTable("market_sync_states");
        builder.HasKey(x => x.SeriesKey);
        builder.Property(x => x.SeriesKey).HasMaxLength(60);
        builder.Property(x => x.LastError).HasMaxLength(500);
    }
}

public sealed class ProjectionSettingsConfiguration : IEntityTypeConfiguration<ProjectionSettings>
{
    public void Configure(EntityTypeBuilder<ProjectionSettings> builder)
    {
        builder.ToTable("projection_settings");
        builder.HasKey(x => x.UserId);
        builder.Property(x => x.UserId).ValueGeneratedNever();
        builder.Property(x => x.TargetAmount).HasPrecision(19, 4);
        builder.Property(x => x.MonthlyContribution).HasPrecision(19, 4);
        builder.Property(x => x.DesiredMonthlyIncome).HasPrecision(19, 4);
        builder.Property(x => x.PersonalReturnTarget).HasPrecision(9, 6);
        builder.Property(x => x.WithdrawalRate).HasPrecision(9, 6);
        builder.Property(x => x.InflationRate).HasPrecision(9, 6);
        builder.Property(x => x.PessimisticRealReturn).HasPrecision(9, 6);
        builder.Property(x => x.BaseRealReturn).HasPrecision(9, 6);
        builder.Property(x => x.OptimisticRealReturn).HasPrecision(9, 6);
    }
}
