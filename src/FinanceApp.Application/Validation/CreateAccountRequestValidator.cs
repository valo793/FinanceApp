using FinanceApp.Contracts.Accounts;
using FluentValidation;

namespace FinanceApp.Application.Validation;

/// <summary>Also checks <see cref="UpdateAccountRequest"/>. A negative opening balance is allowed: card or overdraft debt.</summary>
public sealed class CreateAccountRequestValidator : AbstractValidator<CreateAccountRequest>
{
    public CreateAccountRequestValidator()
    {
        RuleFor(x => x.Name).NotEmpty().MaximumLength(120);
        RuleFor(x => x.AccountType).NotEmpty().MaximumLength(30);
        RuleFor(x => x.CurrencyCode).NotEmpty().Length(3);
    }
}
