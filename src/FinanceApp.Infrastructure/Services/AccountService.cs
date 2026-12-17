using FluentValidation;
using FluentValidation.Results;
using FinanceApp.Application.Abstractions;
using FinanceApp.Contracts.Accounts;
using FinanceApp.Domain.Entities;
using FinanceApp.Domain.Services;
using FinanceApp.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace FinanceApp.Infrastructure.Services;

public sealed class AccountService(FinanceDbContext dbContext) : IAccountService
{
    public async Task<IReadOnlyCollection<AccountDto>> ListAsync(Guid userId, CancellationToken cancellationToken)
    {
        return await dbContext.Accounts
            .Where(x => x.UserId == userId && !x.IsDeleted)
            .OrderBy(x => x.Name)
            .Select(Map)
            .ToListAsync(cancellationToken);
    }

    public async Task<AccountDto> GetAsync(Guid userId, Guid id, CancellationToken cancellationToken)
    {
        var dto = await dbContext.Accounts
            .Where(x => x.UserId == userId && x.Id == id && !x.IsDeleted)
            .Select(Map)
            .FirstOrDefaultAsync(cancellationToken);

        return dto ?? throw new KeyNotFoundException("Conta não encontrada.");
    }

    public async Task<AccountDto> CreateAsync(Guid userId, CreateAccountRequest request, CancellationToken cancellationToken)
    {
        var entity = new Account(userId, request.Name, request.AccountType, request.CurrencyCode, request.OpeningBalance, request.IncludeInNetWorth, request.IsManual);
        dbContext.Accounts.Add(entity);
        await dbContext.SaveChangesAsync(cancellationToken);
        return Map.Compile().Invoke(entity);
    }

    public Task<AccountDto> UpdateAsync(Guid userId, Guid id, UpdateAccountRequest request, CancellationToken cancellationToken) =>
        dbContext.InUserTransactionAsync(userId, async () =>
        {
            var entity = await dbContext.Accounts.FirstOrDefaultAsync(x => x.UserId == userId && x.Id == id && !x.IsDeleted, cancellationToken)
                ?? throw new KeyNotFoundException("Conta não encontrada.");
            dbContext.ExpectVersion(entity, request.LockVersion);

            entity.Update(request.Name, request.AccountType, request.CurrencyCode, request.OpeningBalance, request.IncludeInNetWorth, request.IsManual, request.IsActive);
            // The current balance is the opening balance plus every confirmed entry, so it follows the opening balance.
            var entries = await dbContext.Transactions
                .Where(x => x.UserId == userId && !x.IsDeleted && (x.AccountId == id || x.DestinationAccountId == id))
                .ToListAsync(cancellationToken);
            entity.RecalculateBalance(BalanceCalculator.CalculateConfirmedDelta(entries, id));
            await dbContext.SaveChangesAsync(cancellationToken);
            return Map.Compile().Invoke(entity);
        }, cancellationToken);

    public async Task DeleteAsync(Guid userId, Guid id, CancellationToken cancellationToken)
    {
        var entity = await dbContext.Accounts.FirstOrDefaultAsync(x => x.UserId == userId && x.Id == id && !x.IsDeleted, cancellationToken)
            ?? throw new KeyNotFoundException("Conta não encontrada.");

        // A deleted account leaves the balances and their history. One with entries or running recurrences would
        // change past figures, or get new entries after it is gone: it can be deactivated instead.
        var used = await dbContext.Transactions.AnyAsync(x => x.UserId == userId && !x.IsDeleted && (x.AccountId == id || x.DestinationAccountId == id), cancellationToken)
            || await dbContext.RecurringTransactions.AnyAsync(x => x.UserId == userId && x.IsActive && x.AccountId == id, cancellationToken)
            || await dbContext.Investments.AnyAsync(x => x.UserId == userId && x.IsActive && x.AccountId == id, cancellationToken);
        if (used)
            throw new ValidationException([new ValidationFailure("id",
                "Esta conta tem lançamentos, recorrências ou ativos. Para tirá-la dos saldos sem mudar o histórico, desative-a.")]);

        entity.MarkDeleted(userId);
        await dbContext.SaveChangesAsync(cancellationToken);
    }

    private static readonly System.Linq.Expressions.Expression<Func<Account, AccountDto>> Map = x => new AccountDto
    {
        Id = x.Id,
        Name = x.Name,
        AccountType = x.AccountType,
        CurrencyCode = x.CurrencyCode,
        OpeningBalance = x.OpeningBalance,
        CurrentBalanceCached = x.CurrentBalanceCached,
        IncludeInNetWorth = x.IncludeInNetWorth,
        IsManual = x.IsManual,
        IsActive = x.IsActive,
        LockVersion = x.LockVersion
    };
}
