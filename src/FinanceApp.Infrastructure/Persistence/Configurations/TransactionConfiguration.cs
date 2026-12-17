using FinanceApp.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace FinanceApp.Infrastructure.Persistence.Configurations;

public sealed class TransactionConfiguration : IEntityTypeConfiguration<Transaction>
{
    public void Configure(EntityTypeBuilder<Transaction> builder)
    {
        builder.ToTable("transactions");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.TransactionType).HasMaxLength(30).IsRequired();
        builder.Property(x => x.Status).HasMaxLength(20).IsRequired();
        builder.Property(x => x.Description).HasMaxLength(300).IsRequired();
        builder.Property(x => x.CurrencyCode).HasMaxLength(3).IsFixedLength().IsRequired();
        builder.Property(x => x.AmountExpected).HasPrecision(19, 4);
        builder.Property(x => x.AmountActual).HasPrecision(19, 4);
        builder.Property(x => x.InvestmentQuantity).HasPrecision(28, 8);
        builder.Property(x => x.UnitPrice).HasPrecision(19, 4);
        builder.Property(x => x.FeesAmount).HasPrecision(19, 4);
        builder.Property(x => x.TaxesAmount).HasPrecision(19, 4);
        builder.Property(x => x.LockVersion).IsConcurrencyToken();
        builder.HasIndex(x => x.InvestmentId);
        builder.HasIndex(x => new { x.UserId, x.CompetenceDate });
        builder.HasIndex(x => new { x.UserId, x.AccountId, x.CompetenceDate });
        // Accounts, investments, transactions and rules are only soft deleted, so RESTRICT never blocks the app;
        // categories are really deleted and leave the reference empty, as the screens already show it.
        builder.HasOne<Account>().WithMany().HasForeignKey(x => x.AccountId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Account>().WithMany().HasForeignKey(x => x.DestinationAccountId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Investment>().WithMany().HasForeignKey(x => x.InvestmentId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<RecurringTransaction>().WithMany().HasForeignKey(x => x.RecurringTransactionId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<IncomeCategory>().WithMany().HasForeignKey(x => x.IncomeCategoryId).OnDelete(DeleteBehavior.SetNull);
        builder.HasOne<ExpenseCategory>().WithMany().HasForeignKey(x => x.ExpenseCategoryId).OnDelete(DeleteBehavior.SetNull);
    }
}
