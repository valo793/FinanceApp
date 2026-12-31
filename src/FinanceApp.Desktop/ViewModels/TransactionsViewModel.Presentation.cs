using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using System.Text;
using CommunityToolkit.Mvvm.ComponentModel;
using FinanceApp.Contracts.Accounts;
using FinanceApp.Contracts.Categories;
using FinanceApp.Contracts.Transactions;
using FinanceApp.Desktop.Controls;
using FinanceApp.Desktop.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;

namespace FinanceApp.Desktop.ViewModels;

/// <summary>One line of the Extrato table (Figma 04): display strings only, the source DTO is untouched.</summary>
public sealed record TransactionRow(
    TransactionDto Source,
    string Description,
    string Category,
    string Account,
    string Icon,
    Brush IconBrush,
    string ValueText,
    Brush ValueBrush,
    string StatusText,
    Brush StatusBrush)
{
    /// <summary>Income and expenses are edited in the Extrato; transfers, adjustments and investment entries are not.</summary>
    public bool IsEditable => Source.InvestmentId is null && Source.TransactionType is "income" or "expense";

    /// <summary>Confirmed is the rule, so only the exceptions are marked.</summary>
    public Visibility StatusVisibility => string.Equals(Source.Status, "confirmed", StringComparison.OrdinalIgnoreCase) ? Visibility.Collapsed : Visibility.Visible;

    public string? Hint => IsEditable ? "Clique para editar" : null;
}

/// <summary>The entries of a day, with how much they add up to.</summary>
public sealed class DayGroup(string title, string total, IEnumerable<TransactionRow> rows) : List<TransactionRow>(rows)
{
    public string Title { get; } = title;
    public string Total { get; } = total;
}

/// <summary>A month the Extrato can be scoped to; <see cref="Month"/> null means every month.</summary>
public sealed record MonthOption(DateOnly? Month, string Label);

/// <summary>Presentation for the Movimentos page: account, month, day, category and text filters, rows by day and KPIs.</summary>
public partial class TransactionsViewModel
{
    private static readonly CultureInfo PtBr = new("pt-BR");

    [ObservableProperty] private DateOnly? selectedMonth = new DateOnly(DateTime.Today.Year, DateTime.Today.Month, 1);
    [ObservableProperty] private string searchText = string.Empty;
    [ObservableProperty] private string statusFilter = "all"; // all | confirmed | planned

    /// <summary>Follows "ocultar valores" (the page copies it from the Dashboard's choice); figures show "R$ —".</summary>
    [ObservableProperty] private bool hideValues = true;

    /// <summary>Null shows every account.</summary>
    [ObservableProperty] private Guid? selectedAccountId;
    [ObservableProperty] private Guid? selectedCategoryId;
    [ObservableProperty] private DateOnly? selectedDay;

    /// <summary>The accounts of the app, given by the page: names and currencies of the entries.</summary>
    [ObservableProperty] private IReadOnlyList<AccountDto> accounts = [];

    public ObservableCollection<TransactionRow> Rows { get; } = [];

    /// <summary><see cref="Rows"/> by day, newest first.</summary>
    [ObservableProperty] private IReadOnlyList<DayGroup> days = [];

    /// <summary>Income and expenses of the account and month shown: per day, or per month when every month is.</summary>
    [ObservableProperty] private IReadOnlyList<EntryFigures.Flow> flow = [];

    public string? SelectedAccountName => AccountOf(SelectedAccountId)?.Name;
    public string? SelectedCategoryName => ExpenseCategories.Concat(IncomeCategories).FirstOrDefault(c => c.Id == SelectedCategoryId)?.Name;
    public string CountText => Rows.Count == 1 ? "1 lançamento" : $"{Rows.Count} lançamentos";
    public ObservableCollection<MonthOption> MonthOptions { get; } = [];

    public string IncomeTotalText { get; private set; } = "R$ 0,00";
    public string ExpenseTotalText { get; private set; } = "R$ 0,00";
    public string ResultTotalText { get; private set; } = "R$ 0,00";

    /// <summary>"Saldo das contas: + R$ 209,28": income and expenses plus invoice payments and money invested. Empty when equal to the result.</summary>
    public string BalanceChangeText { get; private set; } = "";
    public bool HasBalanceChange => BalanceChangeText.Length > 0;
    public string MonthLabel => SelectedMonth is { } m ? Capitalize(m.ToString("MMMM", PtBr)) : "Todos os meses";
    public string EyebrowText => SelectedMonth is { } m
        ? $"MOVIMENTOS / {m.ToString("MMMM yyyy", PtBr).ToUpperInvariant()}"
        : "MOVIMENTOS / TODO O PERÍODO";
    public string TypeFilterLabel => SelectedTypeFilter switch
    {
        "income" => "Entradas",
        "expense" => "Saídas",
        _ => "Tudo"
    };
    public bool HasRows => Rows.Count > 0;
    public bool HasNoRows => Rows.Count == 0;
    public bool HasActiveFilter => !string.IsNullOrWhiteSpace(SearchText) || StatusFilter != "all" || SelectedTypeFilter != "all"
        || SelectedAccountId is not null || SelectedCategoryId is not null || SelectedDay is not null;

    partial void OnSelectedMonthChanged(DateOnly? value) => Rescope();
    partial void OnSelectedAccountIdChanged(Guid? value) => Rescope();
    partial void OnSelectedCategoryIdChanged(Guid? value) => RebuildRows();
    partial void OnSelectedDayChanged(DateOnly? value) { if (!_rescoping) RebuildRows(); }
    partial void OnAccountsChanged(IReadOnlyList<AccountDto> value) => RebuildRows();

    private bool _rescoping;

    /// <summary>Another account or month: a day chosen before would only hide entries.</summary>
    private void Rescope()
    {
        _rescoping = true;
        SelectedDay = null;
        _rescoping = false;
        RebuildRows();
    }

    public void ClearFilters()
    {
        SelectedDay = null;
        SelectedCategoryId = null;
        SearchText = string.Empty;
        StatusFilter = "all";
        SelectedTypeFilter = "all";
        SelectedAccountId = null;
    }

    private AccountDto? AccountOf(Guid? id) => id is null ? null : Accounts.FirstOrDefault(a => a.Id == id);

    private static bool IsReais(string? code) => string.IsNullOrWhiteSpace(code) || code.Trim().Equals("BRL", StringComparison.OrdinalIgnoreCase);

    private bool InAccount(TransactionDto t) => SelectedAccountId is not { } id || EntryFigures.Touches(t, id);

    /// <summary>Entries whose amounts can be added up: those of the account chosen, or every one in reais.</summary>
    private IEnumerable<TransactionDto> Summable => AllTransactions.Where(t => InAccount(t) && (SelectedAccountId is not null || IsReais(t.CurrencyCode)));

    /// <summary>An amount in the currency of the account chosen (reais when none is).</summary>
    public string Money(decimal amount) => AccountTotals.Balance(amount, AccountOf(SelectedAccountId)?.CurrencyCode, HideValues);

    private string SignedMoney(decimal amount) => HideValues ? Money(0) : (amount < 0 ? "– " : amount > 0 ? "+ " : "") + Money(Math.Abs(amount));
    partial void OnSearchTextChanged(string value) => RebuildRows();
    partial void OnStatusFilterChanged(string value) => RebuildRows();
    partial void OnHideValuesChanged(bool value) => RebuildRows();

    private const string Masked = "R$ —";

    partial void OnTotalsChanged(PeriodTotals? value) => ShowTotals();

    private void ShowTotals()
    {
        // Only totals of the period on screen; until they arrive (or when the server failed) the cards show a dash.
        var (from, to) = TotalsPeriod(SelectedMonth, AllTransactions.Select(t => t.CompetenceDate), DateOnly.FromDateTime(DateTime.Today));
        // The server has no figures per account: with one chosen they come from its confirmed entries, by the same rule.
        var known = SelectedAccountId is not null
            ? new PeriodTotals(from, to, Flow.Sum(f => f.Income), Flow.Sum(f => f.Expenses))
            : Totals is { } t && t.From == from && t.To == to ? Totals : null;
        IncomeTotalText = known is null ? Masked : Money(known.Income);
        ExpenseTotalText = known is null ? Masked : Money(known.Expenses);
        ResultTotalText = known is null ? Masked : SignedMoney(known.Income - known.Expenses);
        var change = EntryFigures.BalanceChange(Summable, from, to, SelectedAccountId);
        BalanceChangeText = change is not { } moved ? "" : $"Saldo {(SelectedAccountId is null ? "das contas" : "da conta")}: {SignedMoney(moved)}";
        OnPropertyChanged(nameof(BalanceChangeText));
        OnPropertyChanged(nameof(HasBalanceChange));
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

        var query = (FilteredTransactions ?? []).Where(t => InMonth(t) && InAccount(t));
        if (!string.IsNullOrWhiteSpace(SearchText))
        {
            var needle = SearchText.Trim();
            query = query.Where(t => t.Description.Contains(needle, StringComparison.CurrentCultureIgnoreCase)
                || CategoryOf(t).Name.Contains(needle, StringComparison.CurrentCultureIgnoreCase));
        }
        if (SelectedCategoryId is { } category) query = query.Where(t => t.ExpenseCategoryId == category || t.IncomeCategoryId == category);
        if (SelectedDay is { } day) query = query.Where(t => t.CompetenceDate == day);
        if (StatusFilter != "all")
        {
            query = query.Where(t => string.Equals(t.Status, StatusFilter, StringComparison.OrdinalIgnoreCase));
        }

        Rows.Clear();
        foreach (var t in query.OrderByDescending(x => x.CompetenceDate).ThenBy(x => x.Description))
        {
            Rows.Add(ToRow(t));
        }
        Days = Rows.GroupBy(r => r.Source.CompetenceDate)
            .Select(g => new DayGroup(DayTitle(g.Key), SignedMoney(g.Where(CountsInDay).Sum(r => EntryFigures.SignedAmount(r.Source, SelectedAccountId))), g)).ToList();

        // KPIs follow the month scope (not the type/text filters), like the Figma header cards. They are the server's
        // figures for that period (confirmed entries only, as on the Dashboard), never a sum of the rows (FI16).
        var (from, to) = TotalsPeriod(SelectedMonth, AllTransactions.Select(t => t.CompetenceDate), DateOnly.FromDateTime(DateTime.Today));
        Flow = EntryFigures.FlowOf(Summable, from, to, monthly: SelectedMonth is null);
        _ = LoadTotalsAsync(from, to);
        ShowTotals();
        OnPropertyChanged(nameof(MonthLabel));
        OnPropertyChanged(nameof(EyebrowText));
        OnPropertyChanged(nameof(TypeFilterLabel));
        OnPropertyChanged(nameof(HasRows));
        OnPropertyChanged(nameof(HasNoRows));
        OnPropertyChanged(nameof(HasActiveFilter));
        OnPropertyChanged(nameof(CountText));
    }

    private bool CountsInDay(TransactionRow row) => row.Source.Status?.ToLowerInvariant() is not ("cancelled" or "canceled")
        && (SelectedAccountId is not null || IsReais(row.Source.CurrencyCode));

    private static string DayTitle(DateOnly day)
    {
        var today = DateOnly.FromDateTime(DateTime.Today);
        var date = day.ToString(day.Year == today.Year ? "d 'de' MMMM" : "d 'de' MMMM 'de' yyyy", PtBr);
        var name = day == today ? "Hoje" : day == today.AddDays(-1) ? "Ontem" : Capitalize(day.ToString("dddd", PtBr));
        return $"{name}, {date}";
    }

    /// <summary>Name, icon and colour of what an entry is.</summary>
    private (string Name, string Icon, Brush Brush) CategoryOf(TransactionDto t)
    {
        // The category's name when the API sends it (FI16); otherwise, and for entries without one, the movement kind.
        var named = t.ExpenseCategoryId is { } e ? ExpenseCategories.FirstOrDefault(c => c.Id == e)
            : t.IncomeCategoryId is { } i ? IncomeCategories.FirstOrDefault(c => c.Id == i)
            : null;
        if (named is not null) return (named.Name, IconFor(named), ColorOf(named));
        if (t.InvestmentId is not null) return ("Investimentos", "trend", Res("FaVioletBrush"));
        if (IsType(t, "income")) return ("Receita", "download", Res("FaGreenBrush"));
        if (IsType(t, "expense")) return ("Despesa", "upload", Res("FaSoftBrush"));
        if (IsType(t, "transfer")) return ("Transferência", "transfer", Res("FaBlueBrush"));
        if (IsType(t, "adjustment")) return (EntryFigures.AdjustmentLabel(t.Description), "refresh", Res("FaMutedBrush"));
        return (Capitalize(t.TransactionType), "star", Res("FaMutedBrush"));
    }

    public static Brush ColorOf(CategoryDto category) =>
        Studio.Colors.Parse(category.Color) is { } color ? new SolidColorBrush(color) : Res("FaMutedBrush");

    public static string IconFor(CategoryDto c)
    {
        if (!string.IsNullOrWhiteSpace(c.Icon) && LineIcon.IsKnown(c.Icon)) return c.Icon!;
        var n = c.Name.ToLowerInvariant();
        if (n.Contains("aliment") || n.Contains("mercado") || n.Contains("restaur") || n.Contains("comida")) return "food";
        if (n.Contains("transp") || n.Contains("uber") || n.Contains("combust")) return "arrow-right";
        if (n.Contains("invest")) return "trend";
        if (n.Contains("casa") || n.Contains("morad") || n.Contains("aluguel")) return "home";
        if (n.Contains("cart") || n.Contains("conta")) return "card";
        return "star";
    }

    private static Brush Res(string key) => (Brush)Application.Current.Resources[key];

    private TransactionRow ToRow(TransactionDto t)
    {
        var (category, icon, iconBrush) = CategoryOf(t);
        string Amount(decimal x) => AccountTotals.Balance(Math.Abs(x), t.CurrencyCode, hide: false);

        var amount = t.AmountActual ?? t.AmountExpected;
        string value;
        Brush valueBrush;
        if (HideValues && amount is not null && amount != 0)
        {
            value = AccountTotals.Balance(0, t.CurrencyCode, hide: true);
            valueBrush = Res("FaMutedBrush");
        }
        else if (amount is null || amount == 0)
        {
            value = "—";
            valueBrush = Res("FaMutedBrush");
        }
        else if (IsType(t, "income"))
        {
            value = "+ " + Amount(amount.Value);
            valueBrush = Res("FaGreenBrush");
        }
        else if (IsType(t, "expense"))
        {
            value = "– " + Amount(amount.Value);
            valueBrush = Res("FaInkBrush");
        }
        else if (IsType(t, "adjustment"))
        {
            value = (amount.Value < 0 ? "– " : "+ ") + Amount(amount.Value);
            valueBrush = Res("FaInkBrush");
        }
        else
        {
            // Investments and transfers: the direction is that of the account's money, when it moves.
            var signed = EntryFigures.SignedAmount(t, SelectedAccountId);
            value = (signed < 0 ? "– " : signed > 0 ? "+ " : "") + Amount(amount.Value);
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

        return new TransactionRow(t, t.Description, category, AccountOf(t.AccountId)?.Name ?? "", icon, iconBrush,
            value, valueBrush, status, statusBrush);
    }

    /// <summary>CSV of the rows currently shown (semicolon separated, pt-BR numbers, UTF-8 BOM for Excel).</summary>
    public string BuildCsv()
    {
        var sb = new StringBuilder();
        sb.AppendLine("Descrição;Tipo;Data;Valor;Status;Conta");
        foreach (var r in Rows)
        {
            var t = r.Source;
            var amount = (t.AmountActual ?? t.AmountExpected)?.ToString("N2", PtBr) ?? "";
            sb.AppendLine(string.Join(';', Csv(t.Description), Csv(r.Category), t.CompetenceDate.ToString("dd/MM/yyyy", PtBr), amount, Csv(r.StatusText), Csv(r.Account)));
        }
        return sb.ToString();

        static string Csv(string s) => s.Contains(';') || s.Contains('"') || s.Contains('\n') ? "\"" + s.Replace("\"", "\"\"") + "\"" : s;
    }

    public static IReadOnlyList<CategoryDto> Active(IEnumerable<CategoryDto> items) =>
        items.OrderBy(c => c.DisplayOrder).ThenBy(c => c.Name).ToList();
}
