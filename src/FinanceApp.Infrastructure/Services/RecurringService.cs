using FluentValidation;
using FluentValidation.Results;
using FinanceApp.Application.Abstractions;
using FinanceApp.Contracts.Recurring;
using FinanceApp.Domain.Entities;
using FinanceApp.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace FinanceApp.Infrastructure.Services;

public sealed class RecurringService(FinanceDbContext dbContext) : IRecurringService
{
    public async Task<IReadOnlyCollection<RecurringDto>> ListAsync(Guid userId, CancellationToken cancellationToken) =>
        await dbContext.RecurringTransactions
            .Where(x => x.UserId == userId && x.IsActive)
            .OrderByDescending(x => x.NextRunDate)
            .Select(Map)
            .ToListAsync(cancellationToken);

    /// <summary>A period longer than this is refused: the calendar asks for a few months at a time.</summary>
    public const int MaxOccurrenceDays = 400;

    public async Task<IReadOnlyList<RecurringOccurrenceDto>> OccurrencesAsync(Guid userId, DateOnly from, DateOnly to, CancellationToken cancellationToken)
    {
        if (to < from || to.DayNumber - from.DayNumber > MaxOccurrenceDays)
            throw new ValidationException([new ValidationFailure("to", $"O período precisa ter entre 0 e {MaxOccurrenceDays} dias.")]);

        var running = await dbContext.RecurringTransactions.AsNoTracking()
            .Where(x => x.UserId == userId && x.IsActive && !x.IsPaused && x.NextRunDate <= to && (x.EndDate == null || x.EndDate >= from))
            .ToListAsync(cancellationToken);

        var found = new List<RecurringOccurrenceDto>();
        foreach (var rule in running)
        {
            // Dates before the next run were already turned into entries (or skipped): they are not occurrences.
            var date = rule.FirstOnOrAfter(from > rule.NextRunDate ? from : rule.NextRunDate);
            while (date <= to && (rule.EndDate is null || date <= rule.EndDate))
            {
                found.Add(new RecurringOccurrenceDto
                {
                    RecurringId = rule.Id, Date = date, Description = rule.Description, TransactionKind = rule.TransactionKind,
                    AccountId = rule.AccountId, Amount = rule.DefaultAmount, CurrencyCode = rule.CurrencyCode
                });
                date = rule.FirstOnOrAfter(date.AddDays(1));
            }
        }
        return found.OrderBy(x => x.Date).ThenBy(x => x.Description, StringComparer.CurrentCulture).ToList();
    }

    public async Task<RecurringDto> GetAsync(Guid userId, Guid id, CancellationToken cancellationToken)
    {
        var dto = await dbContext.RecurringTransactions
            .Where(x => x.UserId == userId && x.Id == id)
            .Select(Map)
            .FirstOrDefaultAsync(cancellationToken);
        return dto ?? throw new KeyNotFoundException("Recorrência não encontrada.");
    }

    public async Task<RecurringDto> CreateAsync(Guid userId, CreateRecurringRequest request, CancellationToken cancellationToken)
    {
        await EnsureReferencesAsync(userId, request, cancellationToken);
        var entity = new RecurringTransaction(
            userId, request.AccountId, request.TransactionKind,
            request.Description, request.Frequency, request.StartDate,
            request.StartDate, request.DefaultAmount, request.CurrencyCode,
            request.IncomeCategoryId, request.ExpenseCategoryId,
            request.IntervalValue, request.EndDate, request.AutoConfirm);
        dbContext.RecurringTransactions.Add(entity);
        await dbContext.SaveChangesAsync(cancellationToken);
        return Map.Compile().Invoke(entity);
    }

    /// <summary>Changes the template; entries already created stay as they are.</summary>
    public async Task<RecurringDto> UpdateAsync(Guid userId, Guid id, UpdateRecurringRequest request, CancellationToken cancellationToken)
    {
        var entity = await dbContext.RecurringTransactions.FirstOrDefaultAsync(x => x.UserId == userId && x.Id == id && x.IsActive, cancellationToken)
            ?? throw new KeyNotFoundException("Recorrência não encontrada.");
        await EnsureReferencesAsync(userId, request, cancellationToken);
        dbContext.ExpectVersion(entity, request.LockVersion);
        entity.Update(
            request.AccountId, request.TransactionKind, request.Description,
            request.Frequency, request.IntervalValue, request.StartDate, request.EndDate,
            request.DefaultAmount, request.CurrencyCode,
            request.IncomeCategoryId, request.ExpenseCategoryId, request.AutoConfirm);
        await dbContext.SaveChangesAsync(cancellationToken);
        return Map.Compile().Invoke(entity);
    }

    private async Task EnsureReferencesAsync(Guid userId, CreateRecurringRequest request, CancellationToken cancellationToken)
    {
        if (!await dbContext.Accounts.AnyAsync(x => x.Id == request.AccountId && x.UserId == userId && !x.IsDeleted, cancellationToken))
            throw new KeyNotFoundException("Conta não encontrada.");
        if (request.IncomeCategoryId is Guid incomeId && !await dbContext.IncomeCategories.AnyAsync(
                x => x.Id == incomeId && x.UserId == userId, cancellationToken))
            throw new KeyNotFoundException("Categoria não encontrada.");
        if (request.ExpenseCategoryId is Guid expenseId && !await dbContext.ExpenseCategories.AnyAsync(
                x => x.Id == expenseId && x.UserId == userId, cancellationToken))
            throw new KeyNotFoundException("Categoria não encontrada.");
    }

    public async Task PauseAsync(Guid userId, Guid id, CancellationToken cancellationToken)
    {
        var entity = await dbContext.RecurringTransactions.FirstOrDefaultAsync(x => x.UserId == userId && x.Id == id, cancellationToken)
            ?? throw new KeyNotFoundException("Recorrência não encontrada.");
        entity.Pause();
        await dbContext.SaveChangesAsync(cancellationToken);
    }

    public async Task ResumeAsync(Guid userId, Guid id, CancellationToken cancellationToken)
    {
        var entity = await dbContext.RecurringTransactions.FirstOrDefaultAsync(x => x.UserId == userId && x.Id == id, cancellationToken)
            ?? throw new KeyNotFoundException("Recorrência não encontrada.");
        entity.Resume();
        await dbContext.SaveChangesAsync(cancellationToken);
    }

    private static readonly System.Linq.Expressions.Expression<Func<RecurringTransaction, RecurringDto>> Map = x => new RecurringDto
    {
        Id = x.Id, TransactionKind = x.TransactionKind, AccountId = x.AccountId,
        IncomeCategoryId = x.IncomeCategoryId, ExpenseCategoryId = x.ExpenseCategoryId,
        Description = x.Description, Frequency = x.Frequency, IntervalValue = x.IntervalValue,
        StartDate = x.StartDate, EndDate = x.EndDate, NextRunDate = x.NextRunDate,
        DefaultAmount = x.DefaultAmount, CurrencyCode = x.CurrencyCode,
        AutoConfirm = x.AutoConfirm, IsPaused = x.IsPaused, IsActive = x.IsActive,
        LockVersion = x.LockVersion
    };
}
