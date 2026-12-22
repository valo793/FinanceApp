using FinanceApp.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace FinanceApp.Infrastructure.Persistence;

public sealed class FinanceDbContext(DbContextOptions<FinanceDbContext> options) : DbContext(options)
{
    public DbSet<User> Users => Set<User>();
    public DbSet<UserProfile> UserProfiles => Set<UserProfile>();
    public DbSet<UserPreference> UserPreferences => Set<UserPreference>();
    public DbSet<Account> Accounts => Set<Account>();
    public DbSet<Wallet> Wallets => Set<Wallet>();
    public DbSet<Transaction> Transactions => Set<Transaction>();
    public DbSet<IncomeCategory> IncomeCategories => Set<IncomeCategory>();
    public DbSet<ExpenseCategory> ExpenseCategories => Set<ExpenseCategory>();
    public DbSet<RecurringTransaction> RecurringTransactions => Set<RecurringTransaction>();
    public DbSet<RecurringTransactionRun> RecurringTransactionRuns => Set<RecurringTransactionRun>();
    public DbSet<Investment> Investments => Set<Investment>();
    public DbSet<Session> Sessions => Set<Session>();
    public DbSet<Notification> Notifications => Set<Notification>();
    public DbSet<AuditLog> AuditLogs => Set<AuditLog>();
    public DbSet<BalanceSnapshot> BalanceSnapshots => Set<BalanceSnapshot>();
    public DbSet<InvestmentSnapshot> InvestmentSnapshots => Set<InvestmentSnapshot>();
    public DbSet<InvestmentEvent> InvestmentEvents => Set<InvestmentEvent>();
    public DbSet<InvestmentPriceMark> InvestmentPriceMarks => Set<InvestmentPriceMark>();
    public DbSet<MarketPrice> MarketPrices => Set<MarketPrice>();
    public DbSet<MarketSplit> MarketSplits => Set<MarketSplit>();
    public DbSet<IndexRate> IndexRates => Set<IndexRate>();
    public DbSet<MarketSyncState> MarketSyncStates => Set<MarketSyncState>();
    public DbSet<ProjectionSettings> ProjectionSettings => Set<ProjectionSettings>();
    public DbSet<ImportBatch> ImportBatches => Set<ImportBatch>();
    public DbSet<ImportEntry> ImportEntries => Set<ImportEntry>();
    public DbSet<SyncState> SyncStates => Set<SyncState>();
    public DbSet<SyncOutboxEntry> SyncOutbox => Set<SyncOutboxEntry>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(FinanceDbContext).Assembly);
        base.OnModelCreating(modelBuilder);
    }

    // Every save that changes a user's money data also advances that user's sync revision, in the same database
    // transaction (SyncRevisions). The synchronous overload is not used by the app; it gets the same treatment.
    public override int SaveChanges(bool acceptAllChangesOnSuccess) =>
        SyncRevisions.SaveAsync(this, () => Task.FromResult(base.SaveChanges(acceptAllChangesOnSuccess)), CancellationToken.None)
            .GetAwaiter().GetResult();

    public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default) =>
        SyncRevisions.SaveAsync(this, () => base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken), cancellationToken);

    /// <summary>Users whose revision this context already advanced inside the open database transaction.</summary>
    internal (Guid Transaction, HashSet<Guid> Users) RevisedInTransaction { get; set; }
}
