using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using FinanceApp.Contracts.Accounts;
using FinanceApp.Contracts.Categories;
using FinanceApp.Desktop.Controls;
using FinanceApp.Desktop.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace FinanceApp.Desktop.Pages;

public sealed partial class AddRecurringDialog : ContentDialog
{
    private static readonly CultureInfo PtBr = new("pt-BR");
    private readonly IReadOnlyCollection<CategoryDto> _expenseCategories;
    private readonly IReadOnlyCollection<CategoryDto> _incomeCategories;
    private decimal _amount;
    private bool _ready;

    public AddRecurringDialog(IReadOnlyCollection<AccountDto> accounts, IReadOnlyCollection<CategoryDto> expenseCategories, IReadOnlyCollection<CategoryDto> incomeCategories)
    {
        _expenseCategories = TransactionsViewModel.Active(expenseCategories).ToList();
        _incomeCategories = TransactionsViewModel.Active(incomeCategories).ToList();
        InitializeComponent();
        Frame.Owner = this;

        AccountInput.ItemsSource = accounts;
        if (accounts.Count == 1) AccountInput.SelectedIndex = 0;
        DateInput.Date = DateTimeOffset.Now;
        _ready = true;
        UpdateCategories();
        Opened += (_, _) => DescriptionInput.Focus(FocusState.Programmatic);
    }

    /// <summary>Opens the dialog on an existing recurrence (FI16). Entries it already created keep their values.</summary>
    public void LoadForEdit(FinanceApp.Contracts.Recurring.RecurringDto template)
    {
        Frame.Heading = "Editar recorrência";
        Frame.PrimaryText = "Salvar alterações";
        Select(KindInput, template.TransactionKind);
        UpdateCategories();
        Select(FrequencyInput, template.Frequency);
        DescriptionInput.Text = template.Description;
        _amount = template.DefaultAmount;
        AmountInput.Text = _amount.ToString("C2", PtBr);
        AccountInput.SelectedValue = template.AccountId;
        CategoryInput.SelectedValue = template.TransactionKind == "income" ? template.IncomeCategoryId : template.ExpenseCategoryId;
        DateInput.Date = new DateTimeOffset(template.StartDate.ToDateTime(TimeOnly.MinValue));
        AutoConfirmInput.IsChecked = template.AutoConfirm;
    }

    private static void Select(ComboBox input, string tag) =>
        input.SelectedItem = input.Items.OfType<ComboBoxItem>().FirstOrDefault(x => x.Tag?.ToString() == tag) ?? input.SelectedItem;

    private void Kind_Changed(object sender, SelectionChangedEventArgs e) => UpdateCategories();

    private void UpdateCategories()
    {
        if (!_ready) return;
        CategoryInput.ItemsSource = TransactionKind == "expense" ? _expenseCategories : _incomeCategories;
        CategoryInput.SelectedIndex = -1;
    }

    // The amount reads as "R$ 0,00" at rest and as a plain number while typing.
    private void Amount_GotFocus(object sender, RoutedEventArgs e)
    {
        AmountInput.Text = _amount == 0 ? string.Empty : _amount.ToString("0.##", PtBr);
        AmountInput.SelectAll();
    }

    private void Amount_LostFocus(object sender, RoutedEventArgs e)
    {
        _amount = ParseAmount(AmountInput.Text);
        AmountInput.Text = _amount.ToString("C2", PtBr);
    }

    private static decimal ParseAmount(string text)
    {
        var clean = new string(text.Where(c => char.IsDigit(c) || c is ',' or '.' or '-').ToArray());
        if (clean.Contains(',')) clean = clean.Replace(".", "");
        return decimal.TryParse(clean, NumberStyles.Number, PtBr, out var v) ? Math.Round(Math.Abs(v), 2) : 0m;
    }

    public string Description => DescriptionInput.Text.Trim();
    public decimal DefaultAmount => AmountInput.FocusState == FocusState.Unfocused ? _amount : ParseAmount(AmountInput.Text);
    public string TransactionKind => (KindInput.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "expense";
    public Guid AccountId => AccountInput.SelectedValue is Guid guid ? guid : Guid.Empty;
    public Guid? CategoryId => CategoryInput.SelectedValue as Guid?;
    public string Frequency => (FrequencyInput.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "monthly";
    public int IntervalValue => 1;
    public DateOnly StartDate => DateOnly.FromDateTime((DateInput.Date ?? DateTimeOffset.Now).DateTime);
    public bool AutoConfirm => AutoConfirmInput.IsChecked ?? true;

    private void Frame_PrimaryRequested(object? sender, DialogPrimaryEventArgs e)
    {
        _amount = DefaultAmount;
        if (string.IsNullOrWhiteSpace(DescriptionInput.Text))
        {
            e.Cancel = true; e.Error = "Descreva a recorrência."; DescriptionInput.Focus(FocusState.Programmatic);
        }
        else if (_amount <= 0)
        {
            e.Cancel = true; e.Error = "Informe um valor maior que zero."; AmountInput.Focus(FocusState.Programmatic);
        }
        else if (AccountId == Guid.Empty)
        {
            e.Cancel = true; e.Error = "Escolha a conta."; AccountInput.Focus(FocusState.Programmatic);
        }
        else if (DateInput.Date is null)
        {
            e.Cancel = true; e.Error = "Escolha a primeira competência."; DateInput.Focus(FocusState.Programmatic);
        }
    }
}
