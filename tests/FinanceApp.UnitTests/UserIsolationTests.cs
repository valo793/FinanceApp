using FinanceApp.Domain.Entities;
using FinanceApp.Infrastructure.Persistence;
using FinanceApp.Infrastructure.Services;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace FinanceApp.UnitTests;

public sealed class UserIsolationTests
{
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
