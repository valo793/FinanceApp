using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using FinanceApp.Contracts.Accounts;
using FinanceApp.Contracts.Categories;
using FinanceApp.Contracts.Investments;
using FinanceApp.Desktop.Controls;
using FinanceApp.Desktop.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace FinanceApp.Desktop.Pages;

/// <summary>
/// Figma Modal/Novo gasto and Nova receita. Also used for investment buy, sell and yield entries,
/// where the amount comes from quantity × unit price. The public surface is unchanged for callers.
/// </summary>
public sealed partial class AddTransactionDialog : ContentDialog
{
    private static readonly CultureInfo PtBr = new("pt-BR");
    private readonly string _type;
    private decimal _amount;
    private bool _ready;
    private bool _editing;

    public AddTransactionDialog(
        IReadOnlyCollection<AccountDto> accounts,
        IReadOnlyCollection<CategoryDto> categories,
        IReadOnlyCollection<InvestmentDto> investments,
        string transactionType,
        Guid? preSelectedInvestmentId = null)
    {
        _type = transactionType;
        InitializeComponent();
        Frame.Owner = this;

        AccountInput.ItemsSource = accounts;
        if (accounts.Count == 1) AccountInput.SelectedIndex = 0;

        var activeCategories = TransactionsViewModel.Active(categories).ToList();
        CategoryInput.ItemsSource = activeCategories;
        if (activeCategories.Count > 0) CategoryInput.SelectedIndex = 0;

        InvestmentInput.ItemsSource = investments;
        InvestmentDto? investment = null;
        if (investments is { Count: > 0 })
        {
            investment = preSelectedInvestmentId is Guid id ? investments.FirstOrDefault(x => x.Id == id) : null;
            if (investment is not null) InvestmentInput.SelectedValue = investment.Id;
            else InvestmentInput.SelectedIndex = 0;
        }

        DateInput.Date = DateTimeOffset.Now;
        _ready = true;
        ConfigureForType(investment);
        Opened += (_, _) => (IsBuySell ? (Control)QuantityInput : DescriptionInput).Focus(FocusState.Programmatic);
    }

    /// <summary>
    /// Opens the dialog on an existing income or expense (FI16). The category shows only when the API sent it;
    /// otherwise the field stays empty and saving keeps what the person picks there.
    /// </summary>
    public void LoadForEdit(FinanceApp.Contracts.Transactions.TransactionDto entry)
    {
        _editing = true;
        Frame.Heading = _type == "income" ? "Editar receita" : "Editar gasto";
        Frame.PrimaryText = "Salvar alterações";
        DescriptionInput.Text = entry.Description;
        _amount = entry.AmountActual ?? entry.AmountExpected ?? 0m;
        AmountInput.Text = _amount.ToString("C2", PtBr);
        DateInput.Date = new DateTimeOffset(entry.CompetenceDate.ToDateTime(TimeOnly.MinValue));
        if (entry.AccountId is { } account) AccountInput.SelectedValue = account;
        CategoryInput.SelectedValue = _type == "income" ? entry.IncomeCategoryId : entry.ExpenseCategoryId;
        if (CategoryInput.SelectedValue is null) CategoryInput.SelectedIndex = -1;
        // Making an entry recurring is a creation choice; an existing one keeps its own link.
        IsFixedInput.Visibility = Visibility.Collapsed;
    }

    private bool IsInvestment => _type is "investment_buy" or "investment_sell" or "investment_yield";
    private bool IsBuySell => _type is "investment_buy" or "investment_sell";

    private void ConfigureForType(InvestmentDto? investment)
    {
        var label = investment?.Ticker ?? investment?.Name ?? "ativo";
        switch (_type)
        {
            case "income":
                Frame.Heading = "Nova receita";
                Frame.PrimaryText = "Salvar receita";
                ValueEyebrow.Text = "VALOR DA RECEITA";
                KindIcon.Kind = "trend";
                DescriptionInput.PlaceholderText = "Ex.: Dividendos";
                CategoryLabel.Text = "Fonte de receita";
                OriginEyebrow.Text = "02 / DESTINO";
                break;
            case "investment_buy":
                Frame.Eyebrow = "INVESTIMENTOS / CARTEIRA";
                Frame.Heading = $"Comprar {label}";
                Frame.PrimaryText = "Registrar compra";
                ValueEyebrow.Text = "VALOR DA COMPRA";
                KindIcon.Kind = "trend";
                break;
            case "investment_sell":
                Frame.Eyebrow = "INVESTIMENTOS / CARTEIRA";
                Frame.Heading = $"Vender {label}";
                Frame.PrimaryText = "Registrar venda";
                ValueEyebrow.Text = "VALOR DA VENDA";
                KindIcon.Kind = "transfer";
                OriginEyebrow.Text = "02 / DESTINO";
                break;
            case "investment_yield":
                Frame.Eyebrow = "INVESTIMENTOS / CARTEIRA";
                Frame.Heading = $"Rendimento de {label}";
                Frame.PrimaryText = "Registrar rendimento";
                ValueEyebrow.Text = "VALOR DO RENDIMENTO";
                KindIcon.Kind = "trend";
                OriginEyebrow.Text = "02 / DESTINO";
                break;
        }

        if (!IsInvestment) return;

        // pt-BR digits ("402.150,00") instead of the invariant "402150".
        UnitPriceInput.NumberFormatter = new Windows.Globalization.NumberFormatting.DecimalFormatter(new[] { "pt-BR" }, "BR") { FractionDigits = 2, IsGrouped = true };
        QuantityInput.NumberFormatter = new Windows.Globalization.NumberFormatting.DecimalFormatter(new[] { "pt-BR" }, "BR") { FractionDigits = 0, IsGrouped = true };

        FeesInput.NumberFormatter = TaxesInput.NumberFormatter = UnitPriceInput.NumberFormatter;
        CostFields.Visibility = Visibility.Visible;
        CategoryField.Visibility = Visibility.Collapsed;
        IsFixedInput.Visibility = Visibility.Collapsed;
        InvestmentField.Visibility = Visibility.Visible;
        DescriptionInput.PlaceholderText = "Ex.: Compra mensal";

        if (investment is not null)
        {
            if (_type == "investment_sell")
            {
                QuantityInput.Value = (double)investment.Quantity;
                UnitPriceInput.Value = (double)investment.CurrentPrice;
                DescriptionInput.Text = $"Venda total de {label}";
            }
            else if (_type == "investment_buy")
            {
                UnitPriceInput.Value = (double)investment.CurrentPrice;
                DescriptionInput.Text = $"Compra de {label}";
            }
            else
            {
                DescriptionInput.Text = $"Rendimento de {label}";
            }
        }

        if (IsBuySell)
        {
            BuySellFields.Visibility = Visibility.Visible;
            AmountInput.IsReadOnly = true;
            AmountInput.IsTabStop = false;
            ValueHint.Text = _type == "investment_buy"
                ? "Quantidade × preço unitário, mais taxas e impostos."
                : "Quantidade × preço unitário, menos taxas e impostos.";
            RecalculateAmount();
        }
        else
        {
            ValueHint.Text = "Informe o valor que entrou na conta, já sem taxas e impostos.";
        }
    }

    // ───────────── Amount ─────────────

    // The amount reads as "R$ 0,00" at rest and as a plain number while typing.
    private void Amount_GotFocus(object sender, RoutedEventArgs e)
    {
        if (AmountInput.IsReadOnly) return;
        AmountInput.Text = _amount == 0 ? string.Empty : _amount.ToString("0.##", PtBr);
        AmountInput.SelectAll();
    }

    private void Amount_LostFocus(object sender, RoutedEventArgs e)
    {
        if (AmountInput.IsReadOnly) return;
        _amount = ParseAmount(AmountInput.Text);
        AmountInput.Text = _amount.ToString("C2", PtBr);
    }

    private static decimal ParseAmount(string text)
    {
        var clean = new string(text.Where(c => char.IsDigit(c) || c is ',' or '.' or '-').ToArray());
        if (clean.Contains(',')) clean = clean.Replace(".", "");
        return decimal.TryParse(clean, NumberStyles.Number, PtBr, out var v) ? Math.Round(Math.Abs(v), 2) : 0m;
    }

    private static double Safe(double value) => double.IsNaN(value) ? 0.0 : value;

    private void RecalculateAmount()
    {
        if (!_ready || !IsBuySell) return;
        var costs = Safe(FeesInput.Value) + Safe(TaxesInput.Value);
        var traded = Safe(QuantityInput.Value) * Safe(UnitPriceInput.Value);
        _amount = Math.Round((decimal)(_type == "investment_buy" ? traded + costs : traded - costs), 2);
        AmountInput.Text = _amount.ToString("C2", PtBr);
    }

    private void OnBuySellFieldsChanged(NumberBox sender, NumberBoxValueChangedEventArgs args) => RecalculateAmount();

    private void IsFixed_Changed(object sender, RoutedEventArgs e)
    {
        if (RecurrenceFields is null) return;
        var on = IsFixedInput.IsChecked == true;
        RecurrenceFields.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        if (on) Motion.EnterFromBelow(RecurrenceFields, 8, 200, 0);
    }

    // ───────────── Result (same surface the pages already read) ─────────────

    public string Description => DescriptionInput.Text.Trim();
    public decimal Amount => IsBuySell || AmountInput.FocusState == FocusState.Unfocused ? _amount : ParseAmount(AmountInput.Text);
    public DateOnly CompetenceDate => DateOnly.FromDateTime((DateInput.Date ?? DateTimeOffset.Now).DateTime);
    public Guid? AccountId => AccountInput.SelectedValue as Guid?;
    public Guid? CategoryId => CategoryInput.SelectedValue as Guid?;
    public Guid? InvestmentId => InvestmentInput.SelectedValue as Guid?;
    public decimal? InvestmentQuantity => IsBuySell ? (decimal?)Safe(QuantityInput.Value) : null;
    public decimal? UnitPrice => IsBuySell ? (decimal?)Safe(UnitPriceInput.Value) : null;
    public decimal? FeesAmount => CostOf(FeesInput);
    public decimal? TaxesAmount => CostOf(TaxesInput);

    /// <summary>An empty field means the cost was not informed.</summary>
    private static decimal? CostOf(NumberBox input) => double.IsNaN(input.Value) ? null : Math.Round((decimal)input.Value, 2);

    public bool IsFixed => !IsInvestment && (IsFixedInput.IsChecked ?? false);

    public string Frequency => (FrequencyInput.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "monthly";
    public int IntervalValue => double.IsNaN(IntervalInput.Value) || IntervalInput.Value < 1 ? 1 : (int)IntervalInput.Value;
    public bool AutoConfirm => AutoConfirmInput.IsChecked ?? true;

    private void Frame_PrimaryRequested(object? sender, DialogPrimaryEventArgs e)
    {
        if (!IsBuySell) _amount = Amount;
        if (string.IsNullOrWhiteSpace(DescriptionInput.Text))
        {
            e.Cancel = true; e.Error = "Descreva o lançamento."; DescriptionInput.Focus(FocusState.Programmatic);
        }
        else if (IsBuySell && (Safe(QuantityInput.Value) <= 0 || Safe(UnitPriceInput.Value) <= 0))
        {
            e.Cancel = true; e.Error = "Informe quantidade e preço unitário maiores que zero."; QuantityInput.Focus(FocusState.Programmatic);
        }
        else if (_amount <= 0)
        {
            e.Cancel = true; e.Error = _type == "investment_sell" ? "As taxas e os impostos passam do valor da venda." : "Informe um valor maior que zero."; AmountInput.Focus(FocusState.Programmatic);
        }
        else if (AccountId is null)
        {
            e.Cancel = true; e.Error = "Escolha a conta."; AccountInput.Focus(FocusState.Programmatic);
        }
        else if (DateInput.Date is null)
        {
            e.Cancel = true; e.Error = "Escolha a data de competência."; DateInput.Focus(FocusState.Programmatic);
        }
        else if (_editing && CategoryId is null && CategoryInput.Items.Count > 0)
        {
            // Saving replaces the whole entry: an empty field would drop the category it had.
            e.Cancel = true; e.Error = "Escolha a categoria."; CategoryInput.Focus(FocusState.Programmatic);
        }
        else if (IsInvestment && InvestmentId is null)
        {
            e.Cancel = true; e.Error = "Escolha o ativo."; InvestmentInput.Focus(FocusState.Programmatic);
        }
    }
}
