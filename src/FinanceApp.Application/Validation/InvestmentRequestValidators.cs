using FinanceApp.Contracts.Investments;
using FluentValidation;

namespace FinanceApp.Application.Validation;

public sealed class CreateInvestmentRequestValidator : AbstractValidator<CreateInvestmentRequest>
{
    public CreateInvestmentRequestValidator()
    {
        RuleFor(x => x.Name).NotEmpty().MaximumLength(200);
        RuleFor(x => x.AssetType).NotEmpty().MaximumLength(30);
        RuleFor(x => x.CurrencyCode).NotEmpty().Length(3);
        RuleFor(x => x.Quantity).GreaterThanOrEqualTo(0).WithMessage("A quantidade não pode ser negativa.");
        RuleFor(x => x.AveragePrice).GreaterThanOrEqualTo(0).WithMessage("O preço médio não pode ser negativo.");
        RuleFor(x => x.CurrentPrice).GreaterThanOrEqualTo(0).WithMessage("O preço atual não pode ser negativo.");
    }
}

public sealed class UpdateInvestmentRequestValidator : AbstractValidator<UpdateInvestmentRequest>
{
    public UpdateInvestmentRequestValidator()
    {
        RuleFor(x => x.Name).NotEmpty().MaximumLength(200);
        RuleFor(x => x.AssetType).NotEmpty().MaximumLength(30);
        RuleFor(x => x.Quantity).GreaterThanOrEqualTo(0).WithMessage("A quantidade não pode ser negativa.");
        RuleFor(x => x.AveragePrice).GreaterThanOrEqualTo(0).WithMessage("O preço médio não pode ser negativo.");
        RuleFor(x => x.CurrentPrice).GreaterThanOrEqualTo(0).WithMessage("O preço atual não pode ser negativo.");
    }
}
