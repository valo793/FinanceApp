using FinanceApp.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace FinanceApp.Infrastructure.Persistence.Configurations;

public sealed class ImportBatchConfiguration : IEntityTypeConfiguration<ImportBatch>
{
    public void Configure(EntityTypeBuilder<ImportBatch> builder)
    {
        builder.ToTable("import_batches");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.IdempotencyKey).HasMaxLength(64).IsFixedLength().IsRequired();
        builder.Property(x => x.FileSha256).HasMaxLength(64).IsFixedLength().IsRequired();
        builder.Property(x => x.Adapter).HasMaxLength(60).IsRequired();
        builder.Property(x => x.AdapterVersion).HasMaxLength(20).IsRequired();
        builder.Property(x => x.BindingId).HasMaxLength(60).IsRequired();
        builder.Property(x => x.PeriodSource).HasMaxLength(30).IsRequired();
        builder.Property(x => x.ReconciliationStatus).HasMaxLength(20).IsRequired();
        builder.Property(x => x.Status).HasMaxLength(20).IsRequired();
        builder.Property(x => x.Reasons).IsRequired();
        builder.HasIndex(x => x.IdempotencyKey).IsUnique();
        builder.HasIndex(x => new { x.UserId, x.AccountId, x.Status });
        builder.HasOne<Account>().WithMany().HasForeignKey(x => x.AccountId).OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class ImportEntryConfiguration : IEntityTypeConfiguration<ImportEntry>
{
    public void Configure(EntityTypeBuilder<ImportEntry> builder)
    {
        builder.ToTable("import_entries");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.DedupeKey).HasMaxLength(140).IsRequired();
        builder.Property(x => x.EntryId).HasMaxLength(36).IsRequired();
        builder.Property(x => x.Kind).HasMaxLength(30).IsRequired();
        builder.Property(x => x.ReversesEntryId).HasMaxLength(36);
        builder.Property(x => x.FileSha256).HasMaxLength(64).IsFixedLength().IsRequired();
        builder.HasIndex(x => new { x.AccountId, x.DedupeKey }).IsUnique();
        builder.HasIndex(x => x.TransactionId);
        builder.HasIndex(x => x.BatchId);
        builder.HasIndex(x => x.UserId);
        builder.HasOne<Account>().WithMany().HasForeignKey(x => x.AccountId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ImportBatch>().WithMany().HasForeignKey(x => x.BatchId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Transaction>().WithMany().HasForeignKey(x => x.TransactionId).OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class SyncStateConfiguration : IEntityTypeConfiguration<SyncState>
{
    public void Configure(EntityTypeBuilder<SyncState> builder)
    {
        builder.ToTable("sync_state", t => t.HasCheckConstraint("CK_sync_state_published", "\"PublishedRevision\" <= \"Revision\""));
        builder.HasKey(x => x.UserId);
    }
}

public sealed class SyncOutboxConfiguration : IEntityTypeConfiguration<SyncOutboxEntry>
{
    public void Configure(EntityTypeBuilder<SyncOutboxEntry> builder)
    {
        builder.ToTable("sync_outbox");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).UseIdentityAlwaysColumn();
        builder.Property(x => x.Changes).HasMaxLength(300).IsRequired();
        builder.HasIndex(x => new { x.UserId, x.Revision }).IsUnique();
        builder.HasIndex(x => x.PublishedAt);
    }
}
