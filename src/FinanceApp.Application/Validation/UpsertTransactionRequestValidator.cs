using FinanceApp.Contracts.Transactions;
using FinanceApp.Domain.Enums;
using FluentValidation;

namespace FinanceApp.Application.Validation;

public sealed class UpsertTransactionRequestValidator : AbstractValidator<UpsertTransactionRequest>
{
    private static readonly string[] Types =
    [
        TransactionTypes.Income, TransactionTypes.Expense, TransactionTypes.Transfer, TransactionTypes.InvestmentBuy,
        TransactionTypes.InvestmentSell, TransactionTypes.InvestmentYield, TransactionTypes.Adjustment
    ];

    private static readonly string[] Statuses =
        [TransactionStatuses.Planned, TransactionStatuses.Confirmed, TransactionStatuses.Canceled, TransactionStatuses.Failed];

    public UpsertTransactionRequestValidator()
    {
        RuleFor(x => x.TransactionType).Must(Types.Contains).WithMessage("Tipo de lançamento desconhecido.");
        RuleFor(x => x.Status).Must(Statuses.Contains).WithMessage("Situação do lançamento desconhecida.");
        RuleFor(x => x.Description).NotEmpty().MaximumLength(300);
        RuleFor(x => x.CurrencyCode).NotEmpty().Length(3);
        RuleFor(x => x.AccountId).NotEmpty().WithMessage("Informe a conta do lançamento.");
        RuleFor(x => x)
            .Must(x => x.AmountActual.HasValue || x.AmountExpected.HasValue)
            .WithMessage("A transação deve conter ao menos um valor.");

        // An adjustment corrects a balance in either direction; everything else carries its sign in the type.
        When(x => x.TransactionType == TransactionTypes.Adjustment, () =>
        {
            RuleFor(x => x.AmountActual).NotEqual(0).When(x => x.AmountActual.HasValue).WithMessage("O ajuste não pode ser zero.");
            RuleFor(x => x.AmountExpected).NotEqual(0).When(x => x.AmountExpected.HasValue).WithMessage("O ajuste não pode ser zero.");
        }).Otherwise(() =>
        {
            RuleFor(x => x.AmountActual).GreaterThan(0).When(x => x.AmountActual.HasValue).WithMessage("O valor deve ser maior que zero.");
            RuleFor(x => x.AmountExpected).GreaterThan(0).When(x => x.AmountExpected.HasValue).WithMessage("O valor deve ser maior que zero.");
        });

        When(x => x.TransactionType == TransactionTypes.Transfer, () =>
        {
            RuleFor(x => x.DestinationAccountId).NotEmpty().WithMessage("Informe a conta de destino.");
            RuleFor(x => x.DestinationAccountId).NotEqual(x => x.AccountId).WithMessage("A conta de destino deve ser diferente da de origem.");
        });

        When(x => x.TransactionType is TransactionTypes.InvestmentBuy or TransactionTypes.InvestmentSell or TransactionTypes.InvestmentYield, () =>
            RuleFor(x => x.InvestmentId).NotEmpty().WithMessage("Informe o investimento."));
        When(x => x.TransactionType is TransactionTypes.InvestmentBuy or TransactionTypes.InvestmentSell, () =>
        {
            RuleFor(x => x.InvestmentQuantity).NotNull().GreaterThan(0).WithMessage("A quantidade deve ser maior que zero.");
            RuleFor(x => x.UnitPrice).NotNull().GreaterThan(0).WithMessage("O preço deve ser maior que zero.");
        });

        RuleFor(x => x.FeesAmount).GreaterThanOrEqualTo(0).When(x => x.FeesAmount.HasValue);
        RuleFor(x => x.TaxesAmount).GreaterThanOrEqualTo(0).When(x => x.TaxesAmount.HasValue);
    }
}
