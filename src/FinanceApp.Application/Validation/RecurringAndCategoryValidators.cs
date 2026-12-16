using FinanceApp.Contracts.Categories;
using FinanceApp.Contracts.Recurring;
using FinanceApp.Domain.Enums;
using FluentValidation;

namespace FinanceApp.Application.Validation;

/// <summary>Also checks <see cref="UpdateRecurringRequest"/>.</summary>
public sealed class CreateRecurringRequestValidator : AbstractValidator<CreateRecurringRequest>
{
    // "daily" is offered by the desktop dialogs.
    private static readonly string[] Frequencies = ["daily", "weekly", "biweekly", "monthly", "yearly"];

    public CreateRecurringRequestValidator()
    {
        RuleFor(x => x.TransactionKind).Must(x => x is TransactionTypes.Income or TransactionTypes.Expense)
            .WithMessage("A recorrência deve ser uma receita ou um gasto.");
        RuleFor(x => x.AccountId).NotEmpty();
        RuleFor(x => x.Description).NotEmpty().MaximumLength(300);
        RuleFor(x => x.Frequency).Must(Frequencies.Contains).WithMessage("Frequência desconhecida.");
        RuleFor(x => x.IntervalValue).InclusiveBetween(1, 365);
        RuleFor(x => x.DefaultAmount).GreaterThan(0).WithMessage("O valor deve ser maior que zero.");
        RuleFor(x => x.CurrencyCode).NotEmpty().Length(3);
        RuleFor(x => x.EndDate).GreaterThanOrEqualTo(x => x.StartDate).When(x => x.EndDate.HasValue)
            .WithMessage("A data final não pode ser anterior ao início.");
    }
}

public sealed class CreateCategoryRequestValidator : AbstractValidator<CreateCategoryRequest>
{
    public CreateCategoryRequestValidator()
    {
        RuleFor(x => x.Name).NotEmpty().MaximumLength(80);
        RuleFor(x => x.MonthlyBudgetLimit).GreaterThanOrEqualTo(0).When(x => x.MonthlyBudgetLimit.HasValue);
    }
}

public sealed class UpdateCategoryRequestValidator : AbstractValidator<UpdateCategoryRequest>
{
    public UpdateCategoryRequestValidator()
    {
        RuleFor(x => x.Name).NotEmpty().MaximumLength(80);
        RuleFor(x => x.MonthlyBudgetLimit).GreaterThanOrEqualTo(0).When(x => x.MonthlyBudgetLimit.HasValue);
    }
}
