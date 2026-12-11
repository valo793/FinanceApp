using FinanceApp.Domain.Entities;
using FinanceApp.Infrastructure.Persistence;
using FinanceApp.Infrastructure.Services;
using FinanceApp.Contracts.Transactions;
using FinanceApp.Contracts.Recurring;
using FinanceApp.Contracts.Investments;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace FinanceApp.UnitTests;

public sealed class UserIsolationTests
{
    [Fact]
    public async Task Transaction_cannot_reference_another_users_account()
    {
        var ownerId = Guid.NewGuid();
        var otherUserId = Guid.NewGuid();
        await using var dbContext = CreateDbContext();
        var account = new Account(ownerId, "Owner account", "checking", "BRL", 100m, true, true);
        dbContext.Accounts.Add(account);
        await dbContext.SaveChangesAsync();

        var service = new TransactionService(dbContext, new CustodyService(dbContext, new SystemClock()));
        var request = new UpsertTransactionRequest
        {
            TransactionType = "income",
            Description = "Cross-user attempt",
            Status = "confirmed",
            CompetenceDate = new DateOnly(2026, 12, 1),
            AmountActual = 10m,
            AccountId = account.Id
        };

        var action = () => service.CreateAsync(otherUserId, request, CancellationToken.None);
        await action.Should().ThrowAsync<KeyNotFoundException>();
        dbContext.Transactions.Should().BeEmpty();
    }

    [Fact]
    public async Task Recurrence_cannot_reference_another_users_account()
    {
        var ownerId = Guid.NewGuid();
        await using var dbContext = CreateDbContext();
        var account = new Account(ownerId, "Owner account", "checking", "BRL", 100m, true, true);
        dbContext.Accounts.Add(account);
        await dbContext.SaveChangesAsync();

        var request = new CreateRecurringRequest
        {
            AccountId = account.Id, TransactionKind = "expense", Description = "Cross-user attempt",
            StartDate = new DateOnly(2026, 12, 1), DefaultAmount = 10m
        };
        var action = () => new RecurringService(dbContext).CreateAsync(Guid.NewGuid(), request, CancellationToken.None);

        await action.Should().ThrowAsync<KeyNotFoundException>();
        dbContext.RecurringTransactions.Should().BeEmpty();
    }

    [Fact]
    public async Task Investment_cannot_reference_another_users_wallet()
    {
        var ownerId = Guid.NewGuid();
        await using var dbContext = CreateDbContext();
        var wallet = new Wallet(ownerId, "Owner wallet", "investment", "BRL");
        dbContext.Wallets.Add(wallet);
        await dbContext.SaveChangesAsync();

        var (service, _) = PositionIntegrityTests.CreateServices(dbContext);
        var request = new CreateInvestmentRequest { WalletId = wallet.Id, Name = "Cross-user attempt" };
        var action = () => service.CreateAsync(Guid.NewGuid(), request, CancellationToken.None);

        await action.Should().ThrowAsync<KeyNotFoundException>();
        dbContext.Investments.Should().BeEmpty();
    }

    [Fact]
    public async Task Transaction_cannot_reference_another_users_category()
    {
        await using var dbContext = CreateDbContext();
        var category = new IncomeCategory(Guid.NewGuid(), "Owner category");
        dbContext.IncomeCategories.Add(category);
        await dbContext.SaveChangesAsync();

        var service = new TransactionService(dbContext, new CustodyService(dbContext, new SystemClock()));
        var request = new UpsertTransactionRequest
        {
            TransactionType = "income", Description = "Cross-user attempt", Status = "confirmed",
            CompetenceDate = new DateOnly(2026, 12, 1), AmountActual = 10m,
            IncomeCategoryId = category.Id
        };
        var action = () => service.CreateAsync(Guid.NewGuid(), request, CancellationToken.None);

        await action.Should().ThrowAsync<KeyNotFoundException>();
        dbContext.Transactions.Should().BeEmpty();
    }

    [Fact]
    public async Task Investment_cannot_reference_another_users_account()
    {
        await using var dbContext = CreateDbContext();
        var account = new Account(Guid.NewGuid(), "Owner account", "checking", "BRL", 100m, true, true);
        dbContext.Accounts.Add(account);
        await dbContext.SaveChangesAsync();

        var (service, _) = PositionIntegrityTests.CreateServices(dbContext);
        var request = new CreateInvestmentRequest { Name = "Cross-user attempt", AccountId = account.Id };
        var action = () => service.CreateAsync(Guid.NewGuid(), request, CancellationToken.None);

        await action.Should().ThrowAsync<KeyNotFoundException>();
        dbContext.Investments.Should().BeEmpty();
    }

    [Fact]
    public async Task Account_list_must_not_return_another_users_data()
    {
        var ownerId = Guid.NewGuid();
        var otherUserId = Guid.NewGuid();
        await using var dbContext = CreateDbContext();
        dbContext.Accounts.Add(new Account(ownerId, "Owner account", "checking", "BRL", 100m, true, true));
        await dbContext.SaveChangesAsync();

        var service = new AccountService(dbContext);
        var result = await service.ListAsync(otherUserId, CancellationToken.None);

        result.Should().BeEmpty();
    }

    [Fact]
    public async Task Account_lookup_must_treat_another_users_id_as_not_found()
    {
        var ownerId = Guid.NewGuid();
        var otherUserId = Guid.NewGuid();
        await using var dbContext = CreateDbContext();
        var account = new Account(ownerId, "Owner account", "checking", "BRL", 100m, true, true);
        dbContext.Accounts.Add(account);
        await dbContext.SaveChangesAsync();

        var service = new AccountService(dbContext);
        var action = () => service.GetAsync(otherUserId, account.Id, CancellationToken.None);

        await action.Should().ThrowAsync<KeyNotFoundException>();
    }

    private static FinanceDbContext CreateDbContext()
    {
        var options = new DbContextOptionsBuilder<FinanceDbContext>()
            .UseInMemoryDatabase($"user-isolation-{Guid.NewGuid()}")
            .Options;
        return new FinanceDbContext(options);
    }
}
