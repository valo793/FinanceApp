using FinanceApp.Application.Abstractions;
using FinanceApp.Contracts.Common;
using FinanceApp.Contracts.Transactions;
using FinanceApp.Domain.Entities;
using FinanceApp.Domain.Enums;
using FinanceApp.Domain.Services;
using FinanceApp.Infrastructure.Persistence;
using FluentValidation;
using FluentValidation.Results;
using Microsoft.EntityFrameworkCore;

namespace FinanceApp.Infrastructure.Services;

public sealed class TransactionService(FinanceDbContext dbContext, ICustodyService custodyService) : ITransactionService
{
    public async Task<PagedResult<TransactionDto>> ListAsync(Guid userId, int page, int pageSize, CancellationToken cancellationToken)
    {
        var query = dbContext.Transactions.Where(x => x.UserId == userId && !x.IsDeleted);

        var totalCount = await query.CountAsync(cancellationToken);
        var items = await query
            .OrderByDescending(x => x.CompetenceDate)
            .ThenByDescending(x => x.CreatedAt)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(Map)
            .ToListAsync(cancellationToken);

        return new PagedResult<TransactionDto>
        {
            Items = items,
            Page = page,
            PageSize = pageSize,
            TotalCount = totalCount
        };
    }

    public async Task<TransactionDto> GetAsync(Guid userId, Guid id, CancellationToken cancellationToken)
    {
        var transaction = await dbContext.Transactions
            .Where(x => x.UserId == userId && x.Id == id && !x.IsDeleted)
            .Select(Map)
            .FirstOrDefaultAsync(cancellationToken);

        return transaction ?? throw new KeyNotFoundException("Lançamento não encontrado.");
    }

    // Each write saves the entry, then the balances, then the position: one database transaction holds all three.
    public Task<TransactionDto> CreateAsync(Guid userId, UpsertTransactionRequest request, CancellationToken cancellationToken) =>
        dbContext.InUserTransactionAsync(userId, () => CreateCoreAsync(userId, request, cancellationToken), cancellationToken);

    public Task<TransactionDto> UpdateAsync(Guid userId, Guid id, UpsertTransactionRequest request, CancellationToken cancellationToken) =>
        dbContext.InUserTransactionAsync(userId, () => UpdateCoreAsync(userId, id, request, cancellationToken), cancellationToken);

    public Task DeleteAsync(Guid userId, Guid id, CancellationToken cancellationToken) =>
        dbContext.InUserTransactionAsync(userId, () => DeleteCoreAsync(userId, id, cancellationToken), cancellationToken);

    public Task ConfirmExpenseAsync(Guid userId, Guid id, CancellationToken cancellationToken) =>
        dbContext.InUserTransactionAsync(userId, () => ConfirmCoreAsync(userId, id, cancellationToken), cancellationToken);

    private async Task<TransactionDto> CreateCoreAsync(Guid userId, UpsertTransactionRequest request, CancellationToken cancellationToken)
    {
        await ValidateRelatedOwnershipAsync(userId, request, cancellationToken);
        var entity = new Transaction(
            userId,
            request.TransactionType,
            request.Description,
            request.Status,
            request.CompetenceDate,
            request.AmountExpected,
            request.AmountActual,
            request.CurrencyCode,
            request.AccountId,
            request.DestinationAccountId,
            request.IncomeCategoryId,
            request.ExpenseCategoryId,
            request.DueDate,
            request.PaidAt,
            request.IsFixed,
            null,
            "manual",
            request.InvestmentId,
            request.InvestmentQuantity,
            request.UnitPrice);
        ValidateCosts(request);
        entity.SetCosts(request.FeesAmount, request.TaxesAmount);

        dbContext.Transactions.Add(entity);
        await dbContext.SaveChangesAsync(cancellationToken);
        await RecalculateBalancesAsync(userId, cancellationToken);

        if (entity.InvestmentId.HasValue && IsInvestmentType(entity.TransactionType))
        {
            await custodyService.RecalculatePositionAsync(userId, entity.InvestmentId.Value, cancellationToken);
        }

        return Map.Compile().Invoke(entity);
    }

    private async Task<TransactionDto> UpdateCoreAsync(Guid userId, Guid id, UpsertTransactionRequest request, CancellationToken cancellationToken)
    {
        await ValidateRelatedOwnershipAsync(userId, request, cancellationToken);
        var entity = await dbContext.Transactions.FirstOrDefaultAsync(x => x.UserId == userId && x.Id == id && !x.IsDeleted, cancellationToken)
            ?? throw new KeyNotFoundException("Lançamento não encontrado.");
        if (request.LockVersion is long version)
            dbContext.ExpectVersion(entity, version);

        var oldInvestmentId = entity.InvestmentId;
        var oldTransactionType = entity.TransactionType;

        entity.Update(
            request.TransactionType,
            request.Description,
            request.Status,
            request.CompetenceDate,
            request.AmountExpected,
            request.AmountActual,
            request.CurrencyCode,
            request.AccountId,
            request.DestinationAccountId,
            request.IncomeCategoryId,
            request.ExpenseCategoryId,
            request.DueDate,
            request.PaidAt,
            request.IsFixed,
            request.InvestmentId,
            request.InvestmentQuantity,
            request.UnitPrice);
        ValidateCosts(request);
        entity.SetCosts(request.FeesAmount ?? entity.FeesAmount, request.TaxesAmount ?? entity.TaxesAmount);

        await dbContext.SaveChangesAsync(cancellationToken);
        await RecalculateBalancesAsync(userId, cancellationToken);

        if (oldInvestmentId.HasValue && IsInvestmentType(oldTransactionType))
        {
            await custodyService.RecalculatePositionAsync(userId, oldInvestmentId.Value, cancellationToken);
        }
        if (entity.InvestmentId.HasValue && entity.InvestmentId != oldInvestmentId && IsInvestmentType(entity.TransactionType))
        {
            await custodyService.RecalculatePositionAsync(userId, entity.InvestmentId.Value, cancellationToken);
        }

        return Map.Compile().Invoke(entity);
    }

    private async Task DeleteCoreAsync(Guid userId, Guid id, CancellationToken cancellationToken)
    {
        var entity = await dbContext.Transactions.FirstOrDefaultAsync(x => x.UserId == userId && x.Id == id && !x.IsDeleted, cancellationToken)
            ?? throw new KeyNotFoundException("Lançamento não encontrado.");

        var investmentId = entity.InvestmentId;
        var transactionType = entity.TransactionType;

        entity.MarkDeleted(userId);
        await dbContext.SaveChangesAsync(cancellationToken);
        await RecalculateBalancesAsync(userId, cancellationToken);

        if (investmentId.HasValue && IsInvestmentType(transactionType))
        {
            await custodyService.RecalculatePositionAsync(userId, investmentId.Value, cancellationToken);
        }
    }

    private async Task ConfirmCoreAsync(Guid userId, Guid id, CancellationToken cancellationToken)
    {
        var entity = await dbContext.Transactions.FirstOrDefaultAsync(x => x.UserId == userId && x.Id == id && !x.IsDeleted, cancellationToken)
            ?? throw new KeyNotFoundException("Lançamento não encontrado.");

        entity.Confirm(DateTimeOffset.UtcNow);
        await dbContext.SaveChangesAsync(cancellationToken);
        await RecalculateBalancesAsync(userId, cancellationToken);

        if (entity.InvestmentId.HasValue && IsInvestmentType(entity.TransactionType))
        {
            await custodyService.RecalculatePositionAsync(userId, entity.InvestmentId.Value, cancellationToken);
        }
    }

    private async Task RecalculateBalancesAsync(Guid userId, CancellationToken cancellationToken)
    {
        var accounts = await dbContext.Accounts.Where(x => x.UserId == userId && !x.IsDeleted).ToListAsync(cancellationToken);
        var transactions = await dbContext.Transactions.Where(x => x.UserId == userId && !x.IsDeleted).ToListAsync(cancellationToken);

        foreach (var account in accounts)
        {
            var delta = BalanceCalculator.CalculateConfirmedDelta(transactions, account.Id);
            account.RecalculateBalance(delta);
        }

        await dbContext.SaveChangesAsync(cancellationToken);
    }

    private static readonly System.Linq.Expressions.Expression<Func<Transaction, TransactionDto>> Map = x => new TransactionDto
    {
        Id = x.Id,
        TransactionType = x.TransactionType,
        Status = x.Status,
        AccountId = x.AccountId,
        DestinationAccountId = x.DestinationAccountId,
        Description = x.Description,
        CompetenceDate = x.CompetenceDate,
        DueDate = x.DueDate,
        PaidAt = x.PaidAt,
        AmountExpected = x.AmountExpected,
        AmountActual = x.AmountActual,
        CurrencyCode = x.CurrencyCode,
        IsFixed = x.IsFixed,
        LockVersion = x.LockVersion,
        InvestmentId = x.InvestmentId,
        InvestmentQuantity = x.InvestmentQuantity,
        UnitPrice = x.UnitPrice,
        FeesAmount = x.FeesAmount,
        TaxesAmount = x.TaxesAmount
    };

    /// <summary>Every id the entry points to must exist and belong to the same user; a transfer stays in one currency.</summary>
    private async Task ValidateRelatedOwnershipAsync(Guid userId, UpsertTransactionRequest request, CancellationToken cancellationToken)
    {
        var accountIds = new[] { request.AccountId, request.DestinationAccountId }
            .Where(id => id.HasValue).Select(id => id!.Value).Distinct().ToArray();
        var accounts = await dbContext.Accounts.AsNoTracking()
            .Where(x => accountIds.Contains(x.Id) && x.UserId == userId && !x.IsDeleted)
            .ToListAsync(cancellationToken);
        if (accounts.Count != accountIds.Length)
            throw new KeyNotFoundException("Conta não encontrada.");
        if (request.IncomeCategoryId is Guid incomeId && !await dbContext.IncomeCategories.AnyAsync(
                x => x.Id == incomeId && x.UserId == userId, cancellationToken))
            throw new KeyNotFoundException("Categoria não encontrada.");
        if (request.ExpenseCategoryId is Guid expenseId && !await dbContext.ExpenseCategories.AnyAsync(
                x => x.Id == expenseId && x.UserId == userId, cancellationToken))
            throw new KeyNotFoundException("Categoria não encontrada.");
        if (request.InvestmentId is Guid investmentId && !await dbContext.Investments.AnyAsync(
                x => x.Id == investmentId && x.UserId == userId, cancellationToken))
            throw new KeyNotFoundException("Investimento não encontrado.");

        // Nothing converts the amount between currencies, so such a transfer would create or destroy money.
        if (request.TransactionType == TransactionTypes.Transfer && accounts.Select(x => x.CurrencyCode).Distinct().Count() > 1)
            throw new ValidationException([new ValidationFailure(nameof(request.DestinationAccountId),
                "Transferência entre contas de moedas diferentes ainda não é suportada.")]);
    }

    private static void ValidateCosts(UpsertTransactionRequest request)
    {
        if (request.FeesAmount < 0 || request.TaxesAmount < 0)
            throw new ValidationException([new ValidationFailure(nameof(request.FeesAmount), "Taxas e impostos não podem ser negativos.")]);
    }

    private static bool IsInvestmentType(string type) =>
        type is TransactionTypes.InvestmentBuy
            or TransactionTypes.InvestmentSell
            or TransactionTypes.InvestmentYield;
}
