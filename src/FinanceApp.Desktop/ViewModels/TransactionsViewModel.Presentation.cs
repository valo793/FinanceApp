using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using System.Text;
using CommunityToolkit.Mvvm.ComponentModel;
using FinanceApp.Contracts.Categories;
using FinanceApp.Contracts.Transactions;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;

namespace FinanceApp.Desktop.ViewModels;

/// <summary>One line of the Extrato table (Figma 04): display strings only, the source DTO is untouched.</summary>
public sealed record TransactionRow(
    TransactionDto Source,
    string Description,
    string Category,
    string DateText,
    string ValueText,
    Brush ValueBrush,
    string StatusText,
    Brush StatusBrush);

/// <summary>A month the Extrato can be scoped to; <see cref="Month"/> null means every month.</summary>
public sealed record MonthOption(DateOnly? Month, string Label);

/// <summary>Presentation for the Transações page: month scope, free-text filter, rows and KPIs.</summary>
public partial class TransactionsViewModel
{
    private static readonly CultureInfo PtBr = new("pt-BR");

    [ObservableProperty] private DateOnly? selectedMonth = new DateOnly(DateTime.Today.Year, DateTime.Today.Month, 1);
    [ObservableProperty] private string searchText = string.Empty;
    [ObservableProperty] private string statusFilter = "all"; // all | confirmed | planned

    /// <summary>Follows "ocultar valores" (the page copies it from the Dashboard's choice); figures show "R$ —".</summary>
    [ObservableProperty] private bool hideValues = true;

    public ObservableCollection<TransactionRow> Rows { get; } = [];
    public ObservableCollection<MonthOption> MonthOptions { get; } = [];

    public string IncomeTotalText { get; private set; } = "R$ 0,00";
    public string ExpenseTotalText { get; private set; } = "R$ 0,00";
    public string ResultTotalText { get; private set; } = "R$ 0,00";
    public string MonthLabel => SelectedMonth is { } m ? Capitalize(m.ToString("MMMM", PtBr)) : "Todos os meses";
    public string EyebrowText => SelectedMonth is { } m
        ? $"MOVIMENTOS / {m.ToString("MMMM yyyy", PtBr).ToUpperInvariant()}"
        : "MOVIMENTOS / TODO O PERÍODO";
    public string TypeFilterLabel => SelectedTypeFilter switch
    {
        "income" => "Receitas",
        "expense" => "Gastos",
        _ => "Todos os lançamentos"
    };
    public bool HasRows => Rows.Count > 0;
    public bool HasNoRows => Rows.Count == 0;
    public bool HasActiveFilter => !string.IsNullOrWhiteSpace(SearchText) || StatusFilter != "all";

    partial void OnSelectedMonthChanged(DateOnly? value) => RebuildRows();
    partial void OnSearchTextChanged(string value) => RebuildRows();
    partial void OnStatusFilterChanged(string value) => RebuildRows();
    partial void OnHideValuesChanged(bool value) => RebuildRows();

    private const string Masked = "R$ —";

    partial void OnTotalsChanged(PeriodTotals? value) => ShowTotals();

    private void ShowTotals()
    {
        // Only totals of the period on screen; until they arrive (or when the server failed) the cards show a dash.
        var (from, to) = TotalsPeriod(SelectedMonth, AllTransactions.Select(t => t.CompetenceDate), DateOnly.FromDateTime(DateTime.Today));
        var known = Totals is { } t && t.From == from && t.To == to ? Totals : null;
        IncomeTotalText = HideValues || known is null ? Masked : known.Income.ToString("C2", PtBr);
        ExpenseTotalText = HideValues || known is null ? Masked : known.Expenses.ToString("C2", PtBr);
        var result = known is null ? 0m : known.Income - known.Expenses;
        ResultTotalText = HideValues || known is null ? Masked : (result < 0 ? "– " : "") + Math.Abs(result).ToString("C2", PtBr);
        OnPropertyChanged(nameof(IncomeTotalText));
        OnPropertyChanged(nameof(ExpenseTotalText));
        OnPropertyChanged(nameof(ResultTotalText));
    }
    partial void OnFilteredTransactionsChanged(ObservableCollection<TransactionDto> value) => RebuildRows();

    private static string Capitalize(string s) => string.IsNullOrEmpty(s) ? s : char.ToUpper(s[0], PtBr) + s[1..];

    private static bool IsType(TransactionDto t, string type) => string.Equals(t.TransactionType, type, StringComparison.OrdinalIgnoreCase);

    private bool InMonth(TransactionDto t) =>
        SelectedMonth is not { } m || (t.CompetenceDate.Year == m.Year && t.CompetenceDate.Month == m.Month);

    private void RebuildRows()
    {
        // Months that actually have movements, newest first, plus the current month and "all".
        var months = AllTransactions
            .Select(t => new DateOnly(t.CompetenceDate.Year, t.CompetenceDate.Month, 1))
            .Append(new DateOnly(DateTime.Today.Year, DateTime.Today.Month, 1))
            .Distinct().OrderByDescending(x => x).ToList();
        MonthOptions.Clear();
        MonthOptions.Add(new MonthOption(null, "Todos os meses"));
        foreach (var m in months) MonthOptions.Add(new MonthOption(m, Capitalize(m.ToString("MMMM yyyy", PtBr))));

        var query = (FilteredTransactions ?? []).Where(InMonth);
        if (!string.IsNullOrWhiteSpace(SearchText))
        {
            var needle = SearchText.Trim();
            query = query.Where(t => t.Description.Contains(needle, StringComparison.CurrentCultureIgnoreCase));
        }
        if (StatusFilter != "all")
        {
            query = query.Where(t => string.Equals(t.Status, StatusFilter, StringComparison.OrdinalIgnoreCase));
        }

        Rows.Clear();
        foreach (var t in query.OrderByDescending(x => x.CompetenceDate).ThenBy(x => x.Description))
        {
            Rows.Add(ToRow(t));
        }

        // KPIs follow the month scope (not the type/text filters), like the Figma header cards. They are the server's
        // figures for that period (confirmed entries only, as on the Dashboard), never a sum of the rows (FI16).
        var (from, to) = TotalsPeriod(SelectedMonth, AllTransactions.Select(t => t.CompetenceDate), DateOnly.FromDateTime(DateTime.Today));
        _ = LoadTotalsAsync(from, to);
        ShowTotals();
        OnPropertyChanged(nameof(MonthLabel));
        OnPropertyChanged(nameof(EyebrowText));
        OnPropertyChanged(nameof(TypeFilterLabel));
        OnPropertyChanged(nameof(HasRows));
        OnPropertyChanged(nameof(HasNoRows));
        OnPropertyChanged(nameof(HasActiveFilter));
    }

    private static Brush Res(string key) => (Brush)Application.Current.Resources[key];

    private TransactionRow ToRow(TransactionDto t)
    {
        // The category's name when the API sends it (FI16); otherwise, and for entries without one, the movement kind.
        var named = t.ExpenseCategoryId is { } e ? ExpenseCategories.FirstOrDefault(c => c.Id == e)?.Name
            : t.IncomeCategoryId is { } i ? IncomeCategories.FirstOrDefault(c => c.Id == i)?.Name
            : null;
        var category = named is not null ? named
            : t.InvestmentId is not null ? "Investimentos"
            : IsType(t, "income") ? "Receita"
            : IsType(t, "expense") ? "Despesa"
            : IsType(t, "transfer") ? "Transferência"
            : Capitalize(t.TransactionType);

        var amount = t.AmountActual ?? t.AmountExpected;
        string value;
        Brush valueBrush;
        if (HideValues && amount is not null && amount != 0)
        {
            value = Masked;
            valueBrush = Res("FaMutedBrush");
        }
        else if (amount is null || amount == 0)
        {
            value = "—";
            valueBrush = Res("FaMutedBrush");
        }
        else if (IsType(t, "income"))
        {
            value = "+ " + amount.Value.ToString("C2", PtBr);
            valueBrush = Res("FaGreenBrush");
        }
        else if (IsType(t, "expense"))
        {
            value = "– " + amount.Value.ToString("C2", PtBr);
            valueBrush = Res("FaInkBrush");
        }
        else
        {
            value = amount.Value.ToString("C2", PtBr);
            valueBrush = Res("FaInkBrush");
        }

        var (status, statusBrush) = t.Status?.ToLowerInvariant() switch
        {
            "confirmed" => ("Confirmado", Res("FaGreenBrush")),
            "planned" => ("Previsto", Res("FaAmberBrush")),
            "cancelled" or "canceled" => ("Cancelado", Res("FaMutedBrush")),
            "pending" => ("Pendente", Res("FaAmberBrush")),
            var other => (Capitalize(other ?? "—"), Res("FaMutedBrush"))
        };

        return new TransactionRow(t, t.Description, category, t.CompetenceDate.ToString("dd MMM", PtBr).Replace(".", ""),
            value, valueBrush, status, statusBrush);
    }

    /// <summary>CSV of the rows currently shown (semicolon separated, pt-BR numbers, UTF-8 BOM for Excel).</summary>
    public string BuildCsv()
    {
        var sb = new StringBuilder();
        sb.AppendLine("Descrição;Tipo;Data;Valor;Status");
        foreach (var r in Rows)
        {
            var t = r.Source;
            var amount = (t.AmountActual ?? t.AmountExpected)?.ToString("N2", PtBr) ?? "";
            sb.AppendLine(string.Join(';', Csv(t.Description), Csv(r.Category), t.CompetenceDate.ToString("dd/MM/yyyy", PtBr), amount, Csv(r.StatusText)));
        }
        return sb.ToString();

        static string Csv(string s) => s.Contains(';') || s.Contains('"') || s.Contains('\n') ? "\"" + s.Replace("\"", "\"\"") + "\"" : s;
    }

    public static IReadOnlyList<CategoryDto> Active(IEnumerable<CategoryDto> items) =>
        items.OrderBy(c => c.DisplayOrder).ThenBy(c => c.Name).ToList();
}
