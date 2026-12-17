using System;
using System.ComponentModel;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using FinanceApp.Contracts.Categories;
using FinanceApp.Contracts.Recurring;
using FinanceApp.Contracts.Transactions;
using FinanceApp.Desktop.Controls;
using FinanceApp.Desktop.Services;
using FinanceApp.Desktop.ViewModels;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;

namespace FinanceApp.Desktop.Pages;

public sealed partial class TransactionsPage : Page
{
    public TransactionsViewModel ViewModel { get; }

    public TransactionsPage()
    {
        ViewModel = App.Host.Services.GetRequiredService<TransactionsViewModel>();
        InitializeComponent();
        ViewModel.PropertyChanged += ViewModel_PropertyChanged;
        // "Ocultar valores" is chosen on the Dashboard (or Ctrl+H) and applies here too.
        var values = App.Host.Services.GetRequiredService<DashboardViewModel>();
        ViewModel.HideValues = values.HideValues;
        values.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName != nameof(DashboardViewModel.HideValues)) return;
            DispatcherQueue.TryEnqueue(() =>
            {
                ViewModel.HideValues = values.HideValues;
                Motion.PrivacyReveal(Kpis, RowsList);
            });
        };
        Root.SizeChanged += (_, e) => ApplyDensity(e.NewSize);
        Loaded += async (_, _) =>
        {
            // Rows that remain slide up to close the gap after a confirmed delete or a filter change (Completo only;
            // the system transition ignores the app motion level, so it is added per visit).
            RowsList.ItemContainerTransitions.Clear();
            if (Motion.AnimationsEnabled) RowsList.ItemContainerTransitions.Add(new Microsoft.UI.Xaml.Media.Animation.RepositionThemeTransition());
            MotionFx.EditorialHeader(Header, Headline, "transactions");
            Motion.Stagger(new UIElement[] { Kpis, MainRow }, 70, 18);
            SyncTypeMenu();
            RenderOrganization();
            await ViewModel.LoadCommand.ExecuteAsync(null);
        };
    }

    private void ViewModel_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(TransactionsViewModel.ExpenseCategories) or nameof(TransactionsViewModel.IncomeCategories))
        {
            DispatcherQueue.TryEnqueue(RenderOrganization);
        }
        else if (e.PropertyName is nameof(TransactionsViewModel.IncomeTotalText) or nameof(TransactionsViewModel.ExpenseTotalText) or nameof(TransactionsViewModel.ResultTotalText))
        {
            // Metric count on the month totals: first reveal from zero, then from the last value shown.
            DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
            {
                Motion.CountUp(IncomeTotal, "tx.income");
                Motion.CountUp(ExpenseTotal, "tx.expense");
                Motion.CountUp(ResultTotal, "tx.result");
            });
        }
        else if (e.PropertyName == nameof(TransactionsViewModel.ErrorMessage) && !string.IsNullOrEmpty(ViewModel.ErrorMessage))
        {
            App.Host.Services.GetRequiredService<InfoBarService>().Error(ViewModel.ErrorMessage);
        }
    }

    private void ApplyDensity(Windows.Foundation.Size size)
    {
        var compact = size.Width < 1360 || size.Height < 800;
        Headline.FontSize = compact ? 30 : 40;
        Header.Margin = new Thickness(0, 0, 0, compact ? 16 : 24);
        KpiRow.Height = new GridLength(compact ? 92 : 115);
        GapRow.Height = new GridLength(compact ? 16 : 20);
    }

    // ───────────── Organização ─────────────

    private static string IconFor(CategoryDto c)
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

    private void RenderOrganization()
    {
        ExpenseCategoryList.Children.Clear();
        foreach (var c in TransactionsViewModel.Active(ViewModel.ExpenseCategories))
        {
            var row = new Grid { Height = 42, ColumnSpacing = 18, Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(22) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.Children.Add(new LineIcon { Kind = IconFor(c), Width = 22, Height = 22, VerticalAlignment = VerticalAlignment.Center, Foreground = (Brush)Application.Current.Resources["FaInkBrush"] });
            var label = new TextBlock { Text = c.Name, FontSize = 16, VerticalAlignment = VerticalAlignment.Center, Foreground = (Brush)Application.Current.Resources["FaInkBrush"], TextTrimming = TextTrimming.CharacterEllipsis };
            Grid.SetColumn(label, 1);
            row.Children.Add(label);
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(row, $"Categoria {c.Name}");

            var menu = new MenuFlyout();
            var category = c;
            var edit = new MenuFlyoutItem { Text = "Editar categoria", Icon = new FontIcon { Glyph = "\uE70F" } };
            edit.Click += async (_, _) => await EditCategoryAsync(category, expense: true);
            menu.Items.Add(edit);
            var delete = new MenuFlyoutItem { Text = "Excluir categoria", Icon = new FontIcon { Glyph = "" } };
            var id = c.Id; var name = c.Name;
            delete.Click += async (_, _) => await DeleteCategoryAsync(id, name, expense: true);
            menu.Items.Add(delete);
            row.ContextFlyout = menu;
            ExpenseCategoryList.Children.Add(row);
        }
        if (ExpenseCategoryList.Children.Count == 0)
        {
            ExpenseCategoryList.Children.Add(new TextBlock { Text = "Nenhuma categoria ainda.", Style = (Style)Application.Current.Resources["FaMutedText"], Margin = new Thickness(0, 6, 0, 6) });
        }

        var sources = TransactionsViewModel.Active(ViewModel.IncomeCategories);
        IncomeSourceText.Inlines.Clear();
        for (int i = 0; i < sources.Count; i++)
        {
            if (i > 0) IncomeSourceText.Inlines.Add(new Run { Text = "  ·  ", Foreground = (Brush)Application.Current.Resources["FaMutedBrush"] });
            IncomeSourceText.Inlines.Add(new Run { Text = sources[i].Name });
        }
        if (sources.Count == 0) IncomeSourceText.Inlines.Add(new Run { Text = "Nenhuma fonte ainda.", Foreground = (Brush)Application.Current.Resources["FaMutedBrush"] });

        var sourceMenu = new MenuFlyout();
        foreach (var s in sources)
        {
            var source = s;
            var edit = new MenuFlyoutItem { Text = $"Editar “{s.Name}”", Icon = new FontIcon { Glyph = "\uE70F" } };
            edit.Click += async (_, _) => await EditCategoryAsync(source, expense: false);
            sourceMenu.Items.Add(edit);
            var item = new MenuFlyoutItem { Text = $"Excluir “{s.Name}”", Icon = new FontIcon { Glyph = "" } };
            var id = s.Id; var name = s.Name;
            item.Click += async (_, _) => await DeleteCategoryAsync(id, name, expense: false);
            sourceMenu.Items.Add(item);
        }
        IncomeSourceText.ContextFlyout = sources.Count > 0 ? sourceMenu : null;
    }

    private async Task EditCategoryAsync(CategoryDto category, bool expense)
    {
        var dialog = new AddCategoryDialog { IsExpense = expense, XamlRoot = this.XamlRoot };
        dialog.LoadForEdit(category);
        if (await dialog.ShowSafelyAsync(this) != ContentDialogResult.Primary) return;
        if (string.IsNullOrWhiteSpace(dialog.CategoryName)) return;

        var request = new UpdateCategoryRequest
        {
            Name = dialog.CategoryName,
            Color = dialog.CategoryColor,
            Icon = dialog.CategoryIcon,
            DisplayOrder = category.DisplayOrder,
            IsActive = category.IsActive,
            MonthlyBudgetLimit = expense ? dialog.CategoryBudgetLimit : category.MonthlyBudgetLimit,
            LockVersion = category.LockVersion
        };
        if (await ViewModel.UpdateCategoryAsync(category.Id, request, expense))
            App.Host.Services.GetRequiredService<InfoBarService>().Success(expense ? "Categoria atualizada." : "Fonte atualizada.");
    }

    private async Task DeleteCategoryAsync(Guid id, string name, bool expense)
    {
        var ok = await DesignedDialog.ConfirmAsync(XamlRoot, expense ? "CATEGORIA DE DESPESA" : "FONTE DE RECEITA",
            $"Excluir “{name}”?", "Lançamentos existentes não são apagados. Esta ação não pode ser desfeita.", "Excluir");
        if (!ok) return;
        var done = expense ? await ViewModel.DeleteExpenseCategoryAsync(id) : await ViewModel.DeleteIncomeCategoryAsync(id);
        if (done) App.Host.Services.GetRequiredService<InfoBarService>().Success(expense ? "Categoria excluída." : "Fonte excluída.");
    }

    // ───────────── Filters ─────────────

    private void SyncTypeMenu()
    {
        foreach (var item in TypeMenu.Items.OfType<RadioMenuFlyoutItem>())
        {
            item.IsChecked = (string)item.Tag == ViewModel.SelectedTypeFilter;
        }
    }

    private void TypeOption_Click(object sender, RoutedEventArgs e)
    {
        if (sender is RadioMenuFlyoutItem { Tag: string tag })
        {
            ViewModel.SelectedTypeFilter = tag;
            SyncTypeMenu();
        }
    }

    private void MonthButton_Click(object sender, RoutedEventArgs e)
    {
        var menu = new MenuFlyout { Placement = Microsoft.UI.Xaml.Controls.Primitives.FlyoutPlacementMode.BottomEdgeAlignedLeft };
        foreach (var option in ViewModel.MonthOptions)
        {
            var item = new RadioMenuFlyoutItem { Text = option.Label, GroupName = "month", IsChecked = option.Month == ViewModel.SelectedMonth };
            var month = option.Month;
            item.Click += (_, _) => ViewModel.SelectedMonth = month;
            menu.Items.Add(item);
        }
        menu.ShowAt(MonthButton);
    }

    private void StatusCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (StatusCombo.SelectedItem is ComboBoxItem { Tag: string tag }) ViewModel.StatusFilter = tag;
    }

    private void ClearFilters_Click(object sender, RoutedEventArgs e)
    {
        ViewModel.SearchText = string.Empty;
        StatusCombo.SelectedIndex = 0;
    }

    private async void Export_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var picker = new Windows.Storage.Pickers.FileSavePicker { SuggestedFileName = $"extrato-{DateTime.Now:yyyy-MM}" };
            picker.FileTypeChoices.Add("CSV", [".csv"]);
            WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(App.MainWindow));
            var file = await picker.PickSaveFileAsync();
            if (file is null) return;
            var bytes = Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(ViewModel.BuildCsv())).ToArray();
            await Windows.Storage.FileIO.WriteBytesAsync(file, bytes);
            App.Host.Services.GetRequiredService<InfoBarService>().Success($"Extrato exportado: {file.Name}");
        }
        catch (Exception ex)
        {
            App.Host.Services.GetRequiredService<InfoBarService>().Error($"Não foi possível exportar: {ex.Message}");
        }
    }

    // ───────────── Rows ─────────────

    private void Row_ContextRequested(UIElement sender, ContextRequestedEventArgs args)
    {
        if (sender is not FrameworkElement { Tag: Guid id } element) return;
        var menu = new MenuFlyout();
        if (ViewModel.AllTransactions.FirstOrDefault(x => x.Id == id) is { } entry && IsEditable(entry))
        {
            var edit = new MenuFlyoutItem { Text = "Editar lançamento", Icon = new FontIcon { Glyph = "\uE70F" } };
            edit.Click += async (_, _) => await EditTransactionAsync(entry);
            menu.Items.Add(edit);
        }
        var delete = new MenuFlyoutItem { Text = "Excluir lançamento", Icon = new FontIcon { Glyph = "" } };
        delete.Click += async (_, _) => await DeleteTransactionAsync(id);
        menu.Items.Add(delete);
        if (args.TryGetPosition(element, out var point)) menu.ShowAt(element, point);
        else menu.ShowAt(element);
        args.Handled = true;
    }

    private async void RowsList_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (FocusManager.GetFocusedElement(XamlRoot) is not ListViewItem { Content: TransactionRow row }) return;
        if (e.Key == Windows.System.VirtualKey.Delete)
        {
            e.Handled = true;
            await DeleteTransactionAsync(row.Source.Id);
        }
        else if (e.Key is Windows.System.VirtualKey.Enter or Windows.System.VirtualKey.F2 && IsEditable(row.Source))
        {
            e.Handled = true;
            await EditTransactionAsync(row.Source);
        }
    }

    /// <summary>Income and expenses are edited here; transfers and investment entries keep their own screens.</summary>
    private static bool IsEditable(TransactionDto entry) =>
        entry.InvestmentId is null && entry.TransactionType is "income" or "expense";

    /// <summary>Opens an income or expense to change it (FI16). The rest of the entry (status, due date, link to a recurrence) is kept.</summary>
    public async Task EditTransactionAsync(TransactionDto entry)
    {
        try
        {
            var apiClient = App.Host.Services.GetRequiredService<ApiClient>();
            var type = entry.TransactionType;
            var accounts = await apiClient.GetAccountsAsync();
            var categories = type == "income" ? await apiClient.GetIncomeCategoriesAsync() : await apiClient.GetExpenseCategoriesAsync();
            var dialog = new AddTransactionDialog(accounts, categories, [], type) { XamlRoot = this.XamlRoot };
            dialog.LoadForEdit(entry);
            if (await dialog.ShowSafelyAsync(this) != ContentDialogResult.Primary) return;
            if (string.IsNullOrWhiteSpace(dialog.Description) || dialog.Amount <= 0) return;

            var request = new UpsertTransactionRequest
            {
                TransactionType = type,
                Description = dialog.Description,
                Status = entry.Status,
                AccountId = dialog.AccountId,
                ExpenseCategoryId = type == "expense" ? dialog.CategoryId : null,
                IncomeCategoryId = type == "income" ? dialog.CategoryId : null,
                CompetenceDate = dialog.CompetenceDate,
                DueDate = entry.DueDate,
                PaidAt = entry.PaidAt,
                // A planned entry has only the expected amount until it is confirmed.
                AmountExpected = dialog.Amount,
                AmountActual = entry.AmountActual is null ? null : dialog.Amount,
                CurrencyCode = entry.CurrencyCode,
                IsFixed = entry.IsFixed,
                LockVersion = entry.LockVersion
            };
            if (await ViewModel.UpdateTransactionAsync((entry.Id, request)))
                App.Host.Services.GetRequiredService<InfoBarService>().Success("Lançamento atualizado.");
        }
        catch (Exception ex)
        {
            ViewModel.ErrorMessage = ex.Message;
        }
    }

    private async Task DeleteTransactionAsync(Guid id)
    {
        var ok = await DesignedDialog.ConfirmAsync(XamlRoot, "EXTRATO", "Excluir lançamento?",
            "O lançamento será removido do extrato e dos totais. Esta ação não pode ser desfeita.", "Excluir");
        if (!ok) return;
        if (await ViewModel.DeleteTransactionAsync(id))
            App.Host.Services.GetRequiredService<InfoBarService>().Success("Lançamento excluído.");
    }

    // ───────────── Create ─────────────

    public Task OpenCreateAsync(string kind) => kind == "income"
        ? OpenAddTransactionDialogAsync("income", "Nova receita")
        : OpenAddTransactionDialogAsync("expense", "Novo gasto");

    private async void AddIncome_Click(object sender, RoutedEventArgs e) => await OpenAddTransactionDialogAsync("income", "Nova receita");

    private async void AddExpense_Click(object sender, RoutedEventArgs e) => await OpenAddTransactionDialogAsync("expense", "Novo gasto");

    private async Task OpenAddTransactionDialogAsync(string type, string title)
    {
        try
        {
            var apiClient = App.Host.Services.GetRequiredService<ApiClient>();
            var accounts = await apiClient.GetAccountsAsync();
            var categories = type == "income"
                ? await apiClient.GetIncomeCategoriesAsync()
                : await apiClient.GetExpenseCategoriesAsync();
            var investments = await apiClient.GetInvestmentsAsync();

            var dialog = new AddTransactionDialog(accounts, categories, investments, type)
            {
                XamlRoot = this.XamlRoot
            };

            var result = await dialog.ShowSafelyAsync(this);
            if (result != ContentDialogResult.Primary) return;
            if (string.IsNullOrWhiteSpace(dialog.Description) || dialog.Amount <= 0) return;

            var request = new UpsertTransactionRequest
            {
                TransactionType = type,
                Description = dialog.Description,
                AmountExpected = dialog.Amount,
                AmountActual = dialog.Amount,
                CompetenceDate = dialog.CompetenceDate,
                AccountId = dialog.AccountId,
                ExpenseCategoryId = type == "expense" ? dialog.CategoryId : null,
                IncomeCategoryId = type == "income" ? dialog.CategoryId : null,
                Status = "confirmed",
                IsFixed = dialog.IsFixed
            };

            // Nothing more happens when the entry was refused: no success message and no recurrence.
            if (!await ViewModel.CreateTransactionAsync(request)) return;
            App.Host.Services.GetRequiredService<InfoBarService>().Success(type == "income" ? "Receita registrada." : "Gasto registrado.");

            if (dialog.IsFixed && dialog.AccountId.HasValue)
            {
                var nextDate = dialog.Frequency switch
                {
                    "daily" => dialog.CompetenceDate.AddDays(dialog.IntervalValue),
                    "weekly" => dialog.CompetenceDate.AddDays(7 * dialog.IntervalValue),
                    "monthly" => dialog.CompetenceDate.AddMonths(dialog.IntervalValue),
                    "yearly" => dialog.CompetenceDate.AddYears(dialog.IntervalValue),
                    _ => dialog.CompetenceDate.AddMonths(dialog.IntervalValue)
                };

                try
                {
                    await apiClient.CreateRecurringTransactionAsync(new CreateRecurringRequest
                    {
                        TransactionKind = type,
                        AccountId = dialog.AccountId.Value,
                        ExpenseCategoryId = type == "expense" ? dialog.CategoryId : null,
                        IncomeCategoryId = type == "income" ? dialog.CategoryId : null,
                        Description = dialog.Description,
                        Frequency = dialog.Frequency,
                        IntervalValue = dialog.IntervalValue,
                        StartDate = nextDate,
                        DefaultAmount = dialog.Amount,
                        AutoConfirm = dialog.AutoConfirm,
                        CurrencyCode = "BRL"
                    });
                }
                catch (Exception ex)
                {
                    App.Host.Services.GetRequiredService<InfoBarService>().Error(
                        $"O lançamento foi registrado, mas a recorrência não foi criada: {ex.Message}");
                }
            }
        }
        catch (Exception ex)
        {
            ViewModel.ErrorMessage = ex.Message;
        }
    }

    private async void NewExpenseCategory_Click(object sender, RoutedEventArgs e) => await CreateCategoryAsync(expense: true);

    private async void NewIncomeCategory_Click(object sender, RoutedEventArgs e) => await CreateCategoryAsync(expense: false);

    public async Task CreateCategoryAsync(bool expense)
    {
        var dialog = new AddCategoryDialog { IsExpense = expense, XamlRoot = this.XamlRoot };
        if (await dialog.ShowSafelyAsync(this) != ContentDialogResult.Primary) return;
        if (string.IsNullOrWhiteSpace(dialog.CategoryName)) return;

        var request = new CreateCategoryRequest
        {
            Name = dialog.CategoryName,
            Color = dialog.CategoryColor,
            Icon = dialog.CategoryIcon,
            MonthlyBudgetLimit = expense ? dialog.CategoryBudgetLimit : null
        };
        var done = expense ? await ViewModel.CreateExpenseCategoryAsync(request) : await ViewModel.CreateIncomeCategoryAsync(request);
        if (done) App.Host.Services.GetRequiredService<InfoBarService>().Success(expense ? "Categoria criada." : "Fonte criada.");
    }

    // Rows rise in staggered the first time each container is realised (first screenful only).
    private void RowsList_ContainerContentChanging(ListViewBase sender, ContainerContentChangingEventArgs args)
    {
        if (args.InRecycleQueue || args.Phase != 0 || args.ItemIndex > 12) return;
        Motion.EnterFromBelow(args.ItemContainer, 10, MotionTokens.Short, args.ItemIndex * MotionTokens.StaggerStep);
    }}
