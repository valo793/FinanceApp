using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FinanceApp.Contracts.Transactions;
using FinanceApp.Contracts.Categories;
using FinanceApp.Desktop.Services;

namespace FinanceApp.Desktop.ViewModels;

[System.Runtime.Versioning.SupportedOSPlatform("windows")]
public partial class TransactionsViewModel(ApiClient apiClient) : ObservableObject
{
    [ObservableProperty] private ObservableCollection<TransactionDto> allTransactions = [];
    [ObservableProperty] private ObservableCollection<TransactionDto> filteredTransactions = [];
    [ObservableProperty] private ObservableCollection<CategoryDto> expenseCategories = [];
    [ObservableProperty] private ObservableCollection<CategoryDto> incomeCategories = [];
    [ObservableProperty] private string selectedTypeFilter = "all"; // "all", "income", "expense"
    [ObservableProperty] private bool isBusy;
    [ObservableProperty] private string? errorMessage;

    partial void OnSelectedTypeFilterChanged(string value)
    {
        UpdateFilteredTransactions();
    }

    private void UpdateFilteredTransactions()
    {
        if (string.Equals(SelectedTypeFilter, "income", StringComparison.OrdinalIgnoreCase))
        {
            FilteredTransactions = new ObservableCollection<TransactionDto>(
                AllTransactions.Where(x => string.Equals(x.TransactionType, "income", StringComparison.OrdinalIgnoreCase)));
        }
        else if (string.Equals(SelectedTypeFilter, "expense", StringComparison.OrdinalIgnoreCase))
        {
            FilteredTransactions = new ObservableCollection<TransactionDto>(
                AllTransactions.Where(x => string.Equals(x.TransactionType, "expense", StringComparison.OrdinalIgnoreCase)));
        }
        else
        {
            FilteredTransactions = new ObservableCollection<TransactionDto>(AllTransactions);
        }
    }

    [RelayCommand]
    public async Task LoadAsync()
    {
        try
        {
            IsBusy = true;
            ErrorMessage = null;

            var transactionsTask = apiClient.GetTransactionsAsync(null);
            var expenseCatsTask = apiClient.GetExpenseCategoriesAsync();
            var incomeCatsTask = apiClient.GetIncomeCategoriesAsync();

            await Task.WhenAll(transactionsTask, expenseCatsTask, incomeCatsTask);

            _totalsAsked = null; // the figures may have changed with the entries
            AllTransactions = new ObservableCollection<TransactionDto>(transactionsTask.Result);
            ExpenseCategories = new ObservableCollection<CategoryDto>(expenseCatsTask.Result);
            IncomeCategories = new ObservableCollection<CategoryDto>(incomeCatsTask.Result);

            UpdateFilteredTransactions();
        }
        catch (Exception ex)
        {
            ErrorMessage = ex.Message;
        }
        finally
        {
            IsBusy = false;
        }
    }

    // Each write returns whether the server accepted it; the page shows success only then. A failure sets
    // ErrorMessage (shown as an error toast). A reload that fails after a write that worked is reported apart.

    [RelayCommand]
    public Task<bool> CreateTransactionAsync(UpsertTransactionRequest request) => WriteAsync(() => apiClient.CreateTransactionAsync(request));

    [RelayCommand]
    public Task<bool> UpdateTransactionAsync((Guid Id, UpsertTransactionRequest Request) change) =>
        WriteAsync(() => apiClient.UpdateTransactionAsync(change.Id, change.Request));

    [RelayCommand]
    public Task<bool> DeleteTransactionAsync(Guid id) => WriteAsync(() => apiClient.DeleteTransactionAsync(id));

    [RelayCommand]
    public Task<bool> CreateExpenseCategoryAsync(CreateCategoryRequest request) => WriteAsync(() => apiClient.CreateExpenseCategoryAsync(request));

    [RelayCommand]
    public Task<bool> CreateIncomeCategoryAsync(CreateCategoryRequest request) => WriteAsync(() => apiClient.CreateIncomeCategoryAsync(request));

    public Task<bool> UpdateCategoryAsync(Guid id, UpdateCategoryRequest request, bool expense) => WriteAsync(() => expense
        ? apiClient.UpdateExpenseCategoryAsync(id, request)
        : apiClient.UpdateIncomeCategoryAsync(id, request));

    [RelayCommand]
    public Task<bool> DeleteExpenseCategoryAsync(Guid id) => WriteAsync(() => apiClient.DeleteExpenseCategoryAsync(id));

    [RelayCommand]
    public Task<bool> DeleteIncomeCategoryAsync(Guid id) => WriteAsync(() => apiClient.DeleteIncomeCategoryAsync(id));

    // ── Totals (FI16, finding F8): the server's figures for the period shown, not a sum of the rows. ──

    /// <summary>Income and expenses confirmed in <see cref="From"/>..<see cref="To"/>, as the Dashboard counts them.</summary>
    public sealed record PeriodTotals(DateOnly From, DateOnly To, decimal Income, decimal Expenses);

    /// <summary>Null while the server has not answered for the period shown, or when it failed.</summary>
    [ObservableProperty] private PeriodTotals? totals;

    private (DateOnly From, DateOnly To)? _totalsAsked;
    private int _totalsVersion;

    /// <summary>The period the totals cover: the month chosen, or every month with entries up to the current one.</summary>
    public static (DateOnly From, DateOnly To) TotalsPeriod(DateOnly? month, IEnumerable<DateOnly> entryDates, DateOnly today)
    {
        if (month is { } m)
            return (m, m.AddMonths(1).AddDays(-1));
        var dates = entryDates.Append(today).ToList();
        var first = dates.Min();
        var last = dates.Max();
        return (new DateOnly(first.Year, first.Month, 1), new DateOnly(last.Year, last.Month, 1).AddMonths(1).AddDays(-1));
    }

    /// <summary>Asks the server for the totals of a period, unless they were asked for already since the last load.</summary>
    public async Task LoadTotalsAsync(DateOnly from, DateOnly to)
    {
        if (_totalsAsked == (from, to)) return;
        _totalsAsked = (from, to);
        var version = ++_totalsVersion;
        Totals = null;
        try
        {
            var overview = await apiClient.GetDashboardOverviewAsync(from, to);
            if (version == _totalsVersion && overview is not null)
                Totals = new PeriodTotals(from, to, overview.MonthIncome, overview.MonthExpenses);
        }
        catch
        {
            // Unknown totals show as a dash; the list itself still loaded.
            if (version == _totalsVersion) _totalsAsked = null;
        }
    }

    private async Task<bool> WriteAsync(Func<Task> write)
    {
        try
        {
            IsBusy = true;
            ErrorMessage = null;
            await write();
        }
        catch (Exception ex)
        {
            ErrorMessage = ex.Message;
            IsBusy = false;
            return false;
        }

        await LoadAsync();
        return true;
    }
}
