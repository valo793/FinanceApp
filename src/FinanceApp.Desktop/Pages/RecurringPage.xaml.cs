using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using FinanceApp.Contracts.Recurring;
using FinanceApp.Desktop.Controls;
using FinanceApp.Desktop.Services;
using FinanceApp.Desktop.ViewModels;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace FinanceApp.Desktop.Pages;

/// <summary>
/// Figma 06 Recorrências. The calendar shows only the weeks the month spans (5 in Dec/2026),
/// today in pink, the selected day outlined; the side card lists the selected day's commitments.
/// </summary>
public sealed partial class RecurringPage : Page
{
    private static readonly CultureInfo PtBr = new("pt-BR");
    private static readonly string[] Weekdays = ["DOM", "SEG", "TER", "QUA", "QUI", "SEX", "SÁB"];

    private DateOnly _selected = DateOnly.FromDateTime(DateTime.Today);

    public RecurringViewModel ViewModel { get; }
    private DashboardViewModel Values => App.Host.Services.GetRequiredService<DashboardViewModel>();

    public RecurringPage()
    {
        ViewModel = App.Host.Services.GetRequiredService<RecurringViewModel>();
        InitializeComponent();
        BuildWeekdays();

        ViewModel.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(RecurringViewModel.Occurrences) or nameof(RecurringViewModel.CurrentMonth))
                DispatcherQueue.TryEnqueue(Render);
            if (e.PropertyName == nameof(RecurringViewModel.ErrorMessage))
                DispatcherQueue.TryEnqueue(() =>
                {
                    ErrorText.Text = ViewModel.ErrorMessage ?? string.Empty;
                    ErrorText.Visibility = string.IsNullOrEmpty(ViewModel.ErrorMessage) ? Visibility.Collapsed : Visibility.Visible;
                });
        };
        Values.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(DashboardViewModel.HideValues))
            {
                DispatcherQueue.TryEnqueue(Render);
                DispatcherQueue.TryEnqueue(() => Motion.PrivacyReveal(SummaryCard, DayCard));
            }
        };
        Root.SizeChanged += (_, e) => ApplyDensity(e.NewSize);
        Unloaded += (_, _) => _mosaicMonth = default; // cached page: the mosaic replays on the next visit
        Loaded += async (_, _) =>
        {
            MotionFx.EditorialHeader(Header, Headline, "recurring");
            Motion.Stagger(new UIElement[] { CalendarCard, SummaryCard, DayCard }, 70, 18);
            Render();
            await ViewModel.LoadCommand.ExecuteAsync(null);
        };
    }

    private string Money(decimal value) => Values.HideValues ? "R$ —" : value.ToString("C2", PtBr);

    private void ApplyDensity(Windows.Foundation.Size size)
    {
        var compact = size.Width < 1360 || size.Height < 800;
        Headline.FontSize = compact ? 24 : 28;
        Header.Margin = new Thickness(0, 0, 0, compact ? 14 : 24);
        CalendarCard.Padding = compact ? new Thickness(20, 16, 20, 18) : new Thickness(25, 24, 25, 25);
        WeekdayRow.Margin = new Thickness(0, compact ? 8 : 14, 0, compact ? 8 : 12);
        DayGrid.RowSpacing = compact ? 8 : 12;
        SummaryCard.Padding = compact ? new Thickness(20, 16, 20, 14) : new Thickness(24, 24, 24, 22);
        DayCard.Padding = compact ? new Thickness(20, 16, 20, 14) : new Thickness(24, 24, 24, 20);
        DayEmptyTitle.FontSize = compact ? 22 : 26;
        DayEmptyTitle.LineHeight = compact ? 32 : 38;
        PendingText.FontSize = compact ? 24 : 28;
        Side.RowSpacing = compact ? 16 : 22;
    }

    private void BuildWeekdays()
    {
        for (var i = 0; i < 7; i++)
        {
            WeekdayRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var label = new TextBlock
            {
                Text = Weekdays[i],
                FontSize = 11,
                CharacterSpacing = 20, FontFamily = (FontFamily)Application.Current.Resources["FaFontMono"],
                HorizontalAlignment = HorizontalAlignment.Center,
                Foreground = (Brush)Application.Current.Resources["FaMutedBrush"]
            };
            Grid.SetColumn(label, i);
            WeekdayRow.Children.Add(label);
        }
        for (var i = 0; i < 7; i++)
            DayGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
    }

    // ───────────── Render ─────────────

    private void Render()
    {
        var month = ViewModel.CurrentMonth;
        var monthName = month.ToString("MMMM yyyy", PtBr);
        var monthTitle = char.ToUpper(monthName[0], PtBr) + monthName[1..];
        var monthChanged = _mosaicMonth != default && month != _mosaicMonth;
        if (monthChanged) MotionFx.GlyphDecode(MonthText, monthTitle, 600);
        else if (!_trackPending) MonthText.Text = monthTitle;
        EyebrowText.Text = $"RECORRÊNCIAS / {month.ToString("MMMM yyyy", PtBr).ToUpper(PtBr)}";

        var occurrences = ViewModel.Occurrences ?? [];
        var inMonth = occurrences.Where(o => o.PlannedDate.Year == month.Year && o.PlannedDate.Month == month.Month).ToList();
        // Digit Roll: the count rolls up when it grows and down when it shrinks (month change, new data).
        var pending = inMonth.Count.ToString(PtBr);
        if (int.TryParse(PendingText.Text, out var shownCount) && PendingText.IsLoaded) MicroFx.RollText(PendingText, pending, inMonth.Count >= shownCount ? 1 : -1);
        else PendingText.Text = pending;
#if DEBUG
        _probePending = pending;
#endif
        PayText.Text = Money(inMonth.Where(o => o.TransactionKind != "income").Sum(o => o.Amount));
        ReceiveText.Text = Money(inMonth.Where(o => o.TransactionKind == "income").Sum(o => o.Amount));

        if (_selected.Year != month.Year || _selected.Month != month.Month)
        {
            var today = DateOnly.FromDateTime(DateTime.Today);
            _selected = today.Year == month.Year && today.Month == month.Month ? today : month;
        }

        // Continuous Track between months: the old grid leaves on the rail while the new month arrives from the
        // side of travel (MotionFx.TrackSwap). Data that lands while the bitmap is taken is built by the swap itself.
        if (monthChanged)
        {
            var dir = month > _mosaicMonth ? 1 : -1;
            _mosaicMonth = month;
            _trackPending = true;
            MotionFx.TrackSwap(DayGrid, () =>
            {
                _trackPending = false;
                var all = ViewModel.Occurrences ?? [];
                BuildDays(ViewModel.CurrentMonth, all);
                RenderDay(all);
            }, dir);
            return;
        }
        if (_trackPending) return;
        BuildDays(month, occurrences);
        RenderDay(occurrences);
    }

    private bool _trackPending;

    private void BuildDays(DateOnly month, IReadOnlyCollection<PlannedOccurrence> occurrences)
    {
        DayGrid.Children.Clear();
        DayGrid.RowDefinitions.Clear();

        var first = new DateOnly(month.Year, month.Month, 1);
        var start = first.AddDays(-(int)first.DayOfWeek);
        var days = DateTime.DaysInMonth(month.Year, month.Month);
        var weeks = (int)Math.Ceiling(((int)first.DayOfWeek + days) / 7.0);
        for (var w = 0; w < weeks; w++)
            DayGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        var today = DateOnly.FromDateTime(DateTime.Today);
        for (var i = 0; i < weeks * 7; i++)
        {
            var date = start.AddDays(i);
            var cell = BuildDay(date, date.Month == month.Month, date == today, date == _selected,
                occurrences.Where(o => o.PlannedDate == date).ToList());
            Grid.SetRow(cell, i / 7);
            Grid.SetColumn(cell, i % 7);
            DayGrid.Children.Add(cell);
            // First build of a visit: the cells arrive as a diagonal mosaic (COMPOSE "mosaicIn").
            if (_mosaicMonth == default)
                Motion.EnterFromBelow(cell, 8, MotionTokens.Short, (i / 7 + i % 7) * 22);
        }
        _mosaicMonth = month;
    }

    private DateOnly _mosaicMonth;

    private Button BuildDay(DateOnly date, bool inMonth, bool isToday, bool isSelected, List<PlannedOccurrence> items)
    {
        var res = Application.Current.Resources;
        var ink = (Brush)res["FaInkBrush"];

        var content = new Grid { RowSpacing = 4 };
        content.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        content.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        content.Children.Add(new TextBlock
        {
            Text = date.Day.ToString(PtBr),
            FontSize = 15,
            FontWeight = Microsoft.UI.Text.FontWeights.Normal,
            Foreground = ink
        });

        if (items.Count > 0)
        {
            var list = new StackPanel { Spacing = 3, VerticalAlignment = VerticalAlignment.Bottom };
            foreach (var o in items.Take(2))
            {
                var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
                row.Children.Add(new Microsoft.UI.Xaml.Shapes.Ellipse
                {
                    Width = 6,
                    Height = 6,
                    VerticalAlignment = VerticalAlignment.Center,
                    Fill = isToday ? ink : (Brush)res[o.TransactionKind == "income" ? "FaGreenBrush" : "FaSoftBrush"]
                });
                row.Children.Add(new TextBlock
                {
                    Text = o.Description,
                    FontSize = 11,
                    FontWeight = Microsoft.UI.Text.FontWeights.Normal,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    MaxWidth = 120,
                    Foreground = isToday ? ink : (Brush)res["FaMutedBrush"]
                });
                list.Children.Add(row);
            }
            if (items.Count > 2)
            {
                list.Children.Add(new TextBlock
                {
                    Text = $"+{items.Count - 2}",
                    FontSize = 11,
                    Foreground = isToday ? ink : (Brush)res["FaMutedBrush"]
                });
            }
            Grid.SetRow(list, 1);
            content.Children.Add(list);
        }

        var button = new Button
        {
            Style = (Style)res["FaButtonBase"],
            Background = (Brush)res[isToday ? "FaPinkBrush" : "FaBgBrush"],
            BorderBrush = isSelected && !isToday ? (Brush)res["FaInkBrush"] : (Brush)res["FaTransparentBrush"],
            BorderThickness = new Thickness(isSelected && !isToday ? 1.5 : 0),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(12, 10, 10, 8),
            MinHeight = 0,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            VerticalContentAlignment = VerticalAlignment.Stretch,
            Opacity = inMonth ? 1 : 0.45,
            Content = content,
            Tag = date
        };
        var name = date.ToString("dddd, d 'de' MMMM", PtBr);
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(button,
            items.Count == 0 ? name : $"{name}, {items.Count} compromisso{(items.Count == 1 ? "" : "s")}");
        if (isToday) Microsoft.UI.Xaml.Automation.AutomationProperties.SetItemStatus(button, "Hoje");
        if (items.Count > 0)
        {
            ToolTipService.SetToolTip(button, string.Join("\n", items.Select(o => $"{o.Description} · {Money(o.Amount)}")));
        }
        button.Click += Day_Click;
        return button;
    }

    private void Day_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: DateOnly date }) return;
        var month = ViewModel.CurrentMonth;
        if (date.Month != month.Month || date.Year != month.Year)
        {
            _selected = date;
            _ = (date < month ? ViewModel.PreviousMonthCommand : ViewModel.NextMonthCommand).ExecuteAsync(null);
            return;
        }
        _selected = date;
        BuildDays(month, ViewModel.Occurrences ?? []);
        RenderDay(ViewModel.Occurrences ?? []);
        // Keep keyboard focus on the day that was picked after the grid is rebuilt.
        var picked = DayGrid.Children.OfType<Button>().FirstOrDefault(b => b.Tag is DateOnly d && d == date);
        picked?.Focus(FocusState.Programmatic);
        // Selection morph: the newly selected day settles into its highlighted state.
        if (picked is not null) Motion.PopIn(picked, MotionTokens.Short, 0.92f, 0.5f);
    }

    private void RenderDay(IReadOnlyCollection<PlannedOccurrence> occurrences)
    {
        var today = DateOnly.FromDateTime(DateTime.Today);
        var label = _selected.ToString("dd MMM", PtBr).Replace(".", "").ToUpper(PtBr);
        DayEyebrow.Text = _selected == today
            ? $"{label} / HOJE"
            : $"{label} / {_selected.ToString("dddd", PtBr).ToUpper(PtBr)}";

        var items = occurrences.Where(o => o.PlannedDate == _selected).ToList();
        DayEmpty.Visibility = items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        DayListScroller.Visibility = items.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        DayList.Children.Clear();
        foreach (var o in items) DayList.Children.Add(BuildOccurrenceRow(o));
        // Event reveal: the day's commitments rise in, one after another.
        // Event Reveal: the day's eyebrow and events arrive as the reference mosaicIn (opacity, y 22, scale .96).
        MotionFx.GridStagger(new UIElement[] { DayEyebrow }.Concat(items.Count == 0 ? new UIElement[] { DayEmpty } : DayList.Children).ToList(), 45, 700);
    }

    private FrameworkElement BuildOccurrenceRow(PlannedOccurrence o)
    {
        var res = Application.Current.Resources;
        var grid = new Grid { ColumnSpacing = 12, Padding = new Thickness(14, 10, 14, 10) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var left = new StackPanel { Spacing = 2 };
        left.Children.Add(new TextBlock { Text = o.Description, FontSize = 15, TextTrimming = TextTrimming.CharacterEllipsis, Foreground = (Brush)res["FaInkBrush"] });
        left.Children.Add(new TextBlock { Text = $"{o.FrequencyText} · {(o.TransactionKind == "income" ? "Receita" : "Gasto")}", FontSize = 12, Foreground = (Brush)res["FaMutedBrush"] });
        grid.Children.Add(left);
        var amount = new TextBlock
        {
            Text = (o.TransactionKind == "income" ? "+ " : "– ") + Money(o.Amount),
            FontSize = 15,
            VerticalAlignment = VerticalAlignment.Center,
            Foreground = (Brush)res[o.TransactionKind == "income" ? "FaGreenBrush" : "FaSoftBrush"]
        };
        Grid.SetColumn(amount, 1);
        grid.Children.Add(amount);

        var border = new Border
        {
            Background = (Brush)res["FaBgBrush"],
            CornerRadius = new CornerRadius(8),
            Child = grid,
            IsTabStop = true,
            UseSystemFocusVisuals = true
        };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(border, $"{o.Description}, {Money(o.Amount)}, {o.FrequencyText}");

        var menu = new MenuFlyout();
        var edit = new MenuFlyoutItem { Text = "Editar recorrência", Icon = new FontIcon { Glyph = "\uE70F" } };
        edit.Click += async (_, _) => await EditAsync(o.TemplateId);
        menu.Items.Add(edit);
        var pause = new MenuFlyoutItem { Text = "Pausar recorrência", Icon = new FontIcon { Glyph = "" } };
        pause.Click += async (_, _) => await PauseAsync(o.TemplateId, o.Description);
        menu.Items.Add(pause);
        border.ContextFlyout = menu;
        ToolTipService.SetToolTip(border, "Clique com o botão direito para editar ou pausar");
        return border;
    }

    // ───────────── Navigation ─────────────

    private async void Prev_Click(object sender, RoutedEventArgs e) => await ViewModel.PreviousMonthCommand.ExecuteAsync(null);

    private async void Next_Click(object sender, RoutedEventArgs e) => await ViewModel.NextMonthCommand.ExecuteAsync(null);

    private async void Today_Click(object sender, RoutedEventArgs e)
    {
        _selected = DateOnly.FromDateTime(DateTime.Today);
        await ViewModel.TodayCommand.ExecuteAsync(null);
    }

    // ───────────── Actions ─────────────

    private async Task PauseAsync(Guid id, string description)
    {
        var ok = await DesignedDialog.ConfirmAsync(XamlRoot, "FINANCEAPP / RECORRÊNCIAS", "Pausar recorrência",
            $"“{description}” deixa de gerar novos lançamentos até você retomar. Nada já lançado é alterado.", "Pausar");
        if (!ok) return;
        await ViewModel.PauseCommand.ExecuteAsync(id);
    }

    private async void ShowAll_Click(object sender, RoutedEventArgs e) => await ShowAllAsync();

    /// <summary>"Ver todas": every recurrence (active and paused) with pause / resume.</summary>
    private async Task ShowAllAsync()
    {
        var res = Application.Current.Resources;
        var list = new StackPanel { Spacing = 8 };
        var pending = new Dictionary<Guid, bool>(); // template id → wants paused
        var templates = ViewModel.Templates.Where(t => t.IsActive).OrderBy(t => t.IsPaused).ThenBy(t => t.NextRunDate).ToList();

        if (templates.Count == 0)
        {
            list.Children.Add(new TextBlock { Text = "—  NENHUMA RECORRÊNCIA  —", FontSize = 14, Foreground = (Brush)res["FaSoftBrush"], HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 24, 0, 6) });
            list.Children.Add(new TextBlock { Text = "Crie uma recorrência para vê-la no calendário.", Style = (Style)res["FaMutedText"], HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 24) });
        }

        foreach (var t in templates)
        {
            var row = new Grid { ColumnSpacing = 16, Padding = new Thickness(16, 12, 16, 12), Background = (Brush)res["FaBgBrush"], CornerRadius = new CornerRadius(8) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var left = new StackPanel { Spacing = 2 };
            left.Children.Add(new TextBlock { Text = t.Description, FontSize = 15, TextTrimming = TextTrimming.CharacterEllipsis, Foreground = (Brush)res["FaInkBrush"] });
            left.Children.Add(new TextBlock
            {
                Text = $"{Frequency(t)} · próxima em {t.NextRunDate.ToString("dd MMM yyyy", PtBr).Replace(".", "")}",
                FontSize = 12,
                Foreground = (Brush)res["FaMutedBrush"]
            });
            row.Children.Add(left);
            var amount = new TextBlock
            {
                Text = (t.TransactionKind == "income" ? "+ " : "– ") + Money(t.DefaultAmount),
                FontSize = 15,
                VerticalAlignment = VerticalAlignment.Center,
                Foreground = (Brush)res[t.TransactionKind == "income" ? "FaGreenBrush" : "FaSoftBrush"]
            };
            Grid.SetColumn(amount, 1);
            row.Children.Add(amount);
            var toggle = new ToggleSwitch
            {
                IsOn = !t.IsPaused,
                OnContent = "Ativa",
                OffContent = "Pausada",
                MinWidth = 0,
                VerticalAlignment = VerticalAlignment.Center
            };
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(toggle, $"{t.Description} ativa");
            var id = t.Id;
            var wasPaused = t.IsPaused;
            toggle.Toggled += (_, _) =>
            {
                if (!toggle.IsOn == wasPaused) pending.Remove(id); else pending[id] = !toggle.IsOn;
            };
            Grid.SetColumn(toggle, 2);
            row.Children.Add(toggle);
            list.Children.Add(row);
        }

        var body = new ScrollViewer { Content = list, MaxHeight = 420, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        var (dialog, frame) = DesignedDialog.Create(XamlRoot, "FINANCEAPP / RECORRÊNCIAS", "Todas as recorrências", templates.Count == 0 ? "Fechar" : "Salvar alterações", body, 720);
        frame.ShowRequiredNote = false;
        if (templates.Count == 0) frame.Loaded += (_, _) => { if (frame.FindName("CancelButton") is Button c) c.Visibility = Visibility.Collapsed; };
        if (await dialog.ShowSafelyAsync(this) != ContentDialogResult.Primary || pending.Count == 0) return;

        var done = 0;
        string? lastError = null;
        foreach (var (id, pause) in pending)
        {
            if (pause ? await ViewModel.PauseAsync(id) : await ViewModel.ResumeAsync(id)) done++;
            else lastError = ViewModel.ErrorMessage;
        }
        var info = App.Host.Services.GetRequiredService<InfoBarService>();
        if (done > 0) info.Success(done == 1 ? "Recorrência atualizada." : $"{done} recorrências atualizadas.");
        var failed = pending.Count - done;
        if (failed > 0)
            info.Error((failed == 1 ? "Uma recorrência não foi atualizada" : $"{failed} recorrências não foram atualizadas") + $": {lastError}");
    }

    private static string Frequency(RecurringDto t)
    {
        var n = t.IntervalValue > 1 ? t.IntervalValue : 1;
        return (t.Frequency, n) switch
        {
            ("daily", 1) => "Diária",
            ("weekly", 1) => "Semanal",
            ("monthly", 1) => "Mensal",
            ("yearly", 1) => "Anual",
            ("daily", _) => $"A cada {n} dias",
            ("weekly", _) => $"A cada {n} semanas",
            ("monthly", _) => $"A cada {n} meses",
            ("yearly", _) => $"A cada {n} anos",
            _ => t.Frequency
        };
    }

    /// <summary>Changes a recurrence (FI16). Its interval, end date and currency are kept: the dialog does not show them.</summary>
    public async Task EditAsync(Guid id)
    {
        if (ViewModel.Templates.FirstOrDefault(x => x.Id == id) is not { } template) return;
        try
        {
            var api = App.Host.Services.GetRequiredService<ApiClient>();
            var accounts = (await api.GetAccountsAsync()).Where(a => a.IsActive || a.Id == template.AccountId).ToList();
            var expense = await api.GetExpenseCategoriesAsync();
            var income = await api.GetIncomeCategoriesAsync();

            var dialog = new AddRecurringDialog(accounts, expense, income) { XamlRoot = XamlRoot };
            dialog.LoadForEdit(template);
            if (await dialog.ShowSafelyAsync(this) != ContentDialogResult.Primary) return;

            await api.UpdateRecurringTransactionAsync(id, new UpdateRecurringRequest
            {
                TransactionKind = dialog.TransactionKind,
                AccountId = dialog.AccountId,
                ExpenseCategoryId = dialog.TransactionKind == "expense" ? dialog.CategoryId : null,
                IncomeCategoryId = dialog.TransactionKind == "income" ? dialog.CategoryId : null,
                Description = dialog.Description,
                Frequency = dialog.Frequency,
                IntervalValue = template.IntervalValue,
                StartDate = dialog.StartDate,
                EndDate = template.EndDate,
                DefaultAmount = dialog.DefaultAmount,
                AutoConfirm = dialog.AutoConfirm,
                CurrencyCode = template.CurrencyCode,
                LockVersion = template.LockVersion
            });
            App.Host.Services.GetRequiredService<InfoBarService>().Success("Recorrência atualizada.");
            await ViewModel.LoadCommand.ExecuteAsync(null);
        }
        catch (Exception ex)
        {
            ViewModel.ErrorMessage = ex.Message;
        }
    }

    private async void AddRecurring_Click(object sender, RoutedEventArgs e) => await OpenCreateAsync();

    public async Task OpenCreateAsync()
    {
        try
        {
            var api = App.Host.Services.GetRequiredService<ApiClient>();
            var accounts = (await api.GetAccountsAsync()).Where(a => a.IsActive).ToList();
            var expense = await api.GetExpenseCategoriesAsync();
            var income = await api.GetIncomeCategoriesAsync();

            var dialog = new AddRecurringDialog(accounts, expense, income) { XamlRoot = XamlRoot };
            if (await dialog.ShowSafelyAsync(this) != ContentDialogResult.Primary) return;

            await api.CreateRecurringTransactionAsync(new CreateRecurringRequest
            {
                TransactionKind = dialog.TransactionKind,
                AccountId = dialog.AccountId,
                ExpenseCategoryId = dialog.TransactionKind == "expense" ? dialog.CategoryId : null,
                IncomeCategoryId = dialog.TransactionKind == "income" ? dialog.CategoryId : null,
                Description = dialog.Description,
                Frequency = dialog.Frequency,
                IntervalValue = dialog.IntervalValue,
                StartDate = dialog.StartDate,
                DefaultAmount = dialog.DefaultAmount,
                AutoConfirm = dialog.AutoConfirm,
                CurrencyCode = "BRL"
            });
            App.Host.Services.GetRequiredService<InfoBarService>().Success("Recorrência criada.");
            await ViewModel.LoadCommand.ExecuteAsync(null);
        }
        catch (Exception ex)
        {
            ViewModel.ErrorMessage = ex.Message;
        }
    }

#if DEBUG
    private string _probePending = "0";

    /// <summary>Motion probe: rolls the counter up to a preview value and back to the real one (display only).</summary>
    internal void ProbeRoll()
    {
        MicroFx.RollText(PendingText, "3", 1);
        var back = DispatcherQueue.CreateTimer();
        back.Interval = TimeSpan.FromMilliseconds(1100);
        back.IsRepeating = false;
        back.Tick += (_, _) => { back.Stop(); MicroFx.RollText(PendingText, _probePending, -1); };
        back.Start();
    }
#endif
}
