using FinanceApp.Contracts.Transactions;
using FinanceApp.Desktop.Services;
using FluentAssertions;
using Xunit;

namespace FinanceApp.UnitTests;

/// <summary>The Extrato names imported adjustments and shows how much the accounts moved.</summary>
public sealed class EntryFiguresTests
{
    private static readonly DateOnly From = new(2026, 12, 1), To = new(2026, 12, 31);

    private static TransactionDto Entry(string type, decimal amount, int month = 12, string status = "confirmed") =>
        new() { TransactionType = type, AmountActual = amount, CompetenceDate = new DateOnly(2026, month, 10), Status = status };

    [Theory]
    [InlineData("Pagamento de fatura", "Pagamento de fatura")]
    [InlineData("Pagamento em 29 NOV", "Pagamento de fatura")]
    [InlineData("Aplicação CDB - BANCO FICTICIO", "Investimento")]
    [InlineData("Compra de BDR - FICT34", "Investimento")]
    [InlineData("Estorno - Loja", "Estorno")]
    [InlineData("Crédito em conta", "Ajuste")]
    public void Adjustments_have_a_name(string description, string expected) =>
        EntryFigures.AdjustmentLabel(description).Should().Be(expected);

    [Fact]
    public void The_change_of_the_accounts_counts_what_is_neither_income_nor_expense()
    {
        TransactionDto[] entries = [Entry("income", 1_000m), Entry("expense", 100m), Entry("adjustment", -700m), Entry("adjustment", 5m),
            Entry("transfer", 50m), Entry("adjustment", -9_000m, month: 11), Entry("adjustment", -9_000m, status: "planned")];

        EntryFigures.BalanceChange(entries, From, To).Should().Be(205m);
    }

    [Fact]
    public void Both_sides_of_an_invoice_payment_cancel_out() =>
        EntryFigures.BalanceChange([Entry("expense", 80m), Entry("adjustment", -80m), Entry("adjustment", 80m)], From, To).Should().Be(-80m);

    [Fact]
    public void Nothing_is_shown_when_the_change_is_the_result() =>
        EntryFigures.BalanceChange([Entry("income", 10m), Entry("expense", 4m)], From, To).Should().BeNull();

    [Fact]
    public void A_transfer_leaves_one_account_and_enters_the_other()
    {
        Guid here = Guid.NewGuid(), there = Guid.NewGuid();
        var transfer = new TransactionDto { TransactionType = "transfer", AmountActual = 50m, AccountId = here, DestinationAccountId = there, Status = "confirmed", CompetenceDate = From };

        EntryFigures.SignedAmount(transfer).Should().Be(0m);
        EntryFigures.SignedAmount(transfer, here).Should().Be(-50m);
        EntryFigures.SignedAmount(transfer, there).Should().Be(50m);
        EntryFigures.Touches(transfer, there).Should().BeTrue();
        EntryFigures.Touches(transfer, Guid.NewGuid()).Should().BeFalse();
        EntryFigures.BalanceChange([transfer], From, To, here).Should().Be(-50m);
    }

    [Fact]
    public void The_daily_flow_counts_confirmed_income_and_expenses_and_keeps_empty_days()
    {
        TransactionDto[] entries = [Entry("income", 100m), Entry("expense", 30m), Entry("expense", 5m), Entry("expense", 999m, status: "planned"),
            Entry("adjustment", 7m), Entry("income", 1m, month: 11)];

        var days = EntryFigures.FlowOf(entries, From, To, monthly: false);
        days.Should().HaveCount(31);
        days[9].Should().Be(new EntryFigures.Flow(new(2026, 12, 10), new(2026, 12, 10), 100m, 35m));
        days.Where((_, i) => i != 9).Should().OnlyContain(d => d.Income == 0m && d.Expenses == 0m);

        var months = EntryFigures.FlowOf(entries, new(2026, 10, 1), To, monthly: true);
        months.Select(m => m.Income).Should().Equal(0m, 1m, 100m);
        months[^1].To.Should().Be(To);
    }
}
