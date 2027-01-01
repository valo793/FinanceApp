using FinanceApp.Desktop.Controls;
using FinanceApp.Desktop.Pages;
using FinanceApp.Desktop.Services;
using FinanceApp.Desktop.ViewModels;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI;
using Microsoft.UI.Composition;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using System.Numerics;

namespace FinanceApp.Desktop;

public sealed partial class MainWindow : Window
{
    private bool _signedIn;
    private string? _selectedTag;
    private readonly List<PaletteEntry> _paletteEntries = [];
    private List<PaletteEntry> _visibleEntries = [];
    private int _paletteIndex;
    private Flyout? _profileFlyout;
    private Flyout? _quickAddFlyout;

    private static readonly (string Tag, Type Page, string Label, string Icon)[] Destinations =
    [
        ("dashboard", typeof(DashboardPage), "Visão geral", "home"),
        ("transactions", typeof(TransactionsPage), "Movimentos", "transfer"),
        ("recurring", typeof(RecurringPage), "Recorrências", "recurring"),
        ("investments", typeof(InvestmentsPage), "Investimentos", "trend"),
        ("settings", typeof(SettingsPage), "Configurações", "settings"),
    ];

    private bool _closingChecked;

    public MainWindow()
    {
        InitializeComponent();

        ConfigureTitleBar();
        // Closing the window with a dashboard edited and not saved asks first, as leaving the page does.
        AppWindow.Closing += async (_, args) =>
        {
            if (_closingChecked || !Studio.StudioHost.AnyDirty) return;
            args.Cancel = true;
            if (!await Studio.StudioHost.LeaveAsync()) return;
            _closingChecked = true;
            Close();
        };
        App.Host.Services.GetRequiredService<InfoBarService>().Register(ToastHost, GlobalInfoBar);
        _ = RestoreWindowModeAsync();

        MotionFx.Layer = FxLayer;
        ShowSignedOut();

        // The server refused the session (expired or revoked): back to the login, saying why.
        App.Host.Services.GetRequiredService<ApiClient>().SessionExpired += () => DispatcherQueue.TryEnqueue(() =>
        {
            if (!_signedIn) return;
            ShowSignedOut();
            App.Host.Services.GetRequiredService<InfoBarService>().Warning("Sua sessão expirou. Entre de novo.");
        });

        var loginVm = App.Host.Services.GetRequiredService<LoginViewModel>();
        // Success Morph on the login button, then the Split Curtain swaps the login screen for the app.
        loginVm.LoginSucceeded += () => DispatcherQueue.TryEnqueue(() =>
        {
            (RootFrame.Content as LoginPage)?.ShowSuccess();
            AfterSuccessBeat(() => MotionFx.SplitCurtain(ShowSignedIn));
        });
#if DEBUG
        MotionProbe.Start(DispatcherQueue, RunProbe);
#endif

        Dock.Loaded += (_, _) => AttachDockShadow();
        DockItems.SizeChanged += (_, _) => MoveDockIndicator(animate: false);
        MicroFx.AttachDockMagnify(DockItems);
        // Customizing a dashboard takes the whole window: the dock would cover the widgets being edited.
        Studio.StudioHost.FocusChanged += editing => DockHost.Visibility = editing ? Visibility.Collapsed : Visibility.Visible;
        // Dialog morph: remember which button the user is pressing (on press, before its Click opens a dialog;
        // handled events included, since buttons handle them).
        RootGrid.AddHandler(UIElement.PointerPressedEvent, new Microsoft.UI.Xaml.Input.PointerEventHandler((_, a) => DialogMorph.NotePress(a.OriginalSource)), true);
        RootGrid.AddHandler(UIElement.KeyDownEvent, new Microsoft.UI.Xaml.Input.KeyEventHandler((_, a) =>
        {
            if (a.Key is Windows.System.VirtualKey.Enter or Windows.System.VirtualKey.Space) DialogMorph.NotePress(a.OriginalSource);
        }), true);
        // Visual validation of the signed-out screens without touching the stored session.
        if (Environment.GetEnvironmentVariable("FINANCEAPP_SKIP_SESSION_RESTORE") != "1")
        {
            _ = TryRestoreSessionAsync();
        }
    }

    // ───────────────────────── window chrome ─────────────────────────

    private void ConfigureTitleBar()
    {
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(DragStrip);
        var titleBar = AppWindow.TitleBar;
        titleBar.ButtonBackgroundColor = Colors.Transparent;
        titleBar.ButtonInactiveBackgroundColor = Colors.Transparent;
        titleBar.ButtonForegroundColor = ColorHelper.FromArgb(0xFF, 0xA0, 0xA2, 0xAE);
        titleBar.ButtonHoverBackgroundColor = ColorHelper.FromArgb(0xFF, 0x1F, 0x21, 0x29);
        titleBar.ButtonHoverForegroundColor = ColorHelper.FromArgb(0xFF, 0xF4, 0xEF, 0xE7);
        titleBar.ButtonPressedBackgroundColor = ColorHelper.FromArgb(0xFF, 0x2D, 0x20, 0x29);
        titleBar.ButtonInactiveForegroundColor = ColorHelper.FromArgb(0xFF, 0x6E, 0x69, 0x76);
        if (AppWindow.Presenter is OverlappedPresenter presenter)
        {
            AppWindow.Resize(new Windows.Graphics.SizeInt32(1440, 900));
            presenter.PreferredMinimumWidth = 1100;
            presenter.PreferredMinimumHeight = 680;
        }
    }

    public async Task RestoreWindowModeAsync()
    {
        var sessionStorage = App.Host.Services.GetRequiredService<SessionStorage>();
        var mode = await sessionStorage.LoadWindowStateAsync();
        ApplyWindowMode(mode);
    }

    public void ApplyWindowMode(string mode)
    {
        var appWindow = AppWindow;
        if (appWindow == null) return;

        switch (mode.ToLowerInvariant())
        {
            case "fullscreen":
                appWindow.SetPresenter(AppWindowPresenterKind.FullScreen);
                break;
            case "maximized":
                appWindow.SetPresenter(AppWindowPresenterKind.Overlapped);
                if (appWindow.Presenter is OverlappedPresenter opMax) opMax.Maximize();
                break;
            default:
                appWindow.SetPresenter(AppWindowPresenterKind.Overlapped);
                if (appWindow.Presenter is OverlappedPresenter opWin) opWin.Restore();
                break;
        }
    }

    private void RootGrid_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        var side = ShellLayout.SideMargin(e.NewSize.Width);
        var compact = ShellLayout.IsCompactHeight(e.NewSize.Height);
        TopBar.Margin = new Thickness(side, compact ? 24 : 33, side, 0);
        DockHost.Margin = new Thickness(0, 0, 0, compact ? 14 : 25);
        ToastHost.Margin = new Thickness(0, compact ? 80 : 92, side, 0);
    }

    // ───────────────────────── session ─────────────────────────

    private void ShowSignedOut()
    {
        var wasSignedIn = _signedIn;
        _signedIn = false;
        App.Host.Services.GetRequiredService<DashboardViewModel>().ForgetValuesVisibility();
        if (wasSignedIn) ForgetSignedOutPerson();
        ShellChrome.Visibility = Visibility.Collapsed;
        HidePalette();
        NavigateTo(typeof(LoginPage), clearHistory: true);
    }

    /// <summary>
    /// Nothing of the person who left stays for the next one: their cached answers, their view models and the
    /// pages the frame keeps alive (NavigationCacheMode) go, and a new frame takes the old one's place.
    /// </summary>
    private void ForgetSignedOutPerson()
    {
        _ = App.Host.Services.GetRequiredService<CacheService>().InvalidateAllAsync();
        App.Host.Services.GetRequiredService<SessionScope>().Reset();
        if (RootFrame.Parent is not Panel parent) return;
        var fresh = new Frame { Background = RootFrame.Background };
        fresh.Navigated += RootFrame_Navigated;
        parent.Children[parent.Children.IndexOf(RootFrame)] = fresh;
        RootFrame = fresh;
    }

    private void ShowSignedIn()
    {
        _signedIn = true;
        ShellChrome.Visibility = Visibility.Visible;
        NavigateTo(typeof(DashboardPage), clearHistory: true);
        Motion.EnterFromBelow(Dock, 24, 420, 120);
    }

    private async Task TryRestoreSessionAsync()
    {
        var apiClient = App.Host.Services.GetRequiredService<ApiClient>();
        if (await apiClient.TryRestoreSessionAsync())
        {
            DispatcherQueue.TryEnqueue(ShowSignedIn);
        }
    }

    private async Task ConfirmLogoutAsync()
    {
        if (Content?.XamlRoot is not { } root) return;
        if (await DesignedDialog.ConfirmAsync(root, "FINANCEAPP / CONTA", "Sair da conta",
                "Sua sessão neste dispositivo será encerrada. Seus dados continuam salvos.", "Sair"))
        {
            var apiClient = App.Host.Services.GetRequiredService<ApiClient>();
            await apiClient.LogoutAsync();
            DispatcherQueue.TryEnqueue(ShowSignedOut);
        }
    }

    // ───────────────────────── navigation & dock ─────────────────────────

    private async void NavigateTo(Type pageType, bool clearHistory = false)
    {
        if (RootFrame.CurrentSourcePageType == pageType) return;
        // A dashboard being edited is locked first; with unsaved changes the person chooses, and may stay.
        if (!await Studio.StudioHost.LeaveAsync())
        {
            SelectDockItem(Destinations.FirstOrDefault(d => d.Page == RootFrame.CurrentSourcePageType).Tag);
            return;
        }

        // Pages run their own staggered entrance (Motion.Stagger) on Loaded; the frame's built-in
        // entrance transition would animate the same content twice with a different curve.
        var navigated = RootFrame.Navigate(pageType, null, new SuppressNavigationTransitionInfo());

        if (navigated && clearHistory) RootFrame.BackStack.Clear();
    }

    private void RootFrame_Navigated(object sender, Microsoft.UI.Xaml.Navigation.NavigationEventArgs e)
    {
        var match = Destinations.FirstOrDefault(d => d.Page == e.SourcePageType);
        SelectDockItem(match.Tag);
    }

    public void Navigate(string tag)
    {
        var match = Destinations.FirstOrDefault(d => d.Tag == tag);
        if (match.Page is null || RootFrame.CurrentSourcePageType == match.Page) return;
        // Page transition chosen in Configurações › Aparência (PageTransitions); the dock answers at once.
        var from = Array.FindIndex(Destinations, d => d.Page == RootFrame.CurrentSourcePageType);
        var to = Array.FindIndex(Destinations, d => d.Tag == tag);
        var origin = DockButtons().FirstOrDefault(b => Equals(b.Tag, tag));
        SelectDockItem(match.Tag);
        PageTransitions.Run(RootFrame, () => NavigateTo(match.Page), to >= from ? 1 : -1, match.Label, origin);
    }

    /// <summary>
    /// The Success Morph gets one beat (the disc pop settles at ~300 ms) before the curtain closes over it;
    /// below Completo there is nothing to wait for.
    /// </summary>
    private void AfterSuccessBeat(Action next)
    {
        if (!Motion.AnimationsEnabled) { next(); return; }
        var timer = DispatcherQueue.CreateTimer();
        timer.Interval = TimeSpan.FromMilliseconds(320);
        timer.IsRepeating = false;
        timer.Tick += (_, _) => { timer.Stop(); Motion.LiveTimers.Remove(timer); next(); };
        Motion.LiveTimers.Add(timer);
        timer.Start();
    }

    /// <summary>Shared Highlight: the card that was used grows into a pink bridge to the destination page.</summary>
    public void NavigateFrom(FrameworkElement source, string tag)
    {
        var match = Destinations.FirstOrDefault(d => d.Tag == tag);
        if (match.Page is null || RootFrame.CurrentSourcePageType == match.Page) return;
        MotionFx.SharedHighlight(source, match.Label, () => NavigateTo(match.Page));
    }

#if DEBUG
    // DEBUG motion probe (see Controls/MotionProbe): replays effects for evidence without OS input or data changes.
    private static Button? FindButton(DependencyObject root, string text)
    {
        var n = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < n; i++)
        {
            var child = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetChild(root, i);
            if (child is Button b && b.Content as string == text) return b;
            if (FindButton(child, text) is { } hit) return hit;
        }
        return null;
    }

    private static IEnumerable<Controls.Charts.ChartSurface> Charts(DependencyObject root)
    {
        for (var i = 0; i < Microsoft.UI.Xaml.Media.VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetChild(root, i);
            if (child is Controls.Charts.ChartSurface chart) yield return chart;
            else foreach (var inner in Charts(child)) yield return inner;
        }
    }

    private void RunProbe(string line)
    {
        var cmd = line.Split('#')[0].Trim();
        var arg = cmd.Contains(':') ? cmd[(cmd.IndexOf(':') + 1)..] : "";
        var verb = cmd.Contains(':') ? cmd[..cmd.IndexOf(':')] : cmd;
        switch (verb)
        {
            case "sweep":
                (PointerFx.Find(arg) ?? PointerFx.First())?.Simulate(.12, .18, .88, .82, 900, 700);
                break;
            case "hold":
                (PointerFx.Find(arg) ?? PointerFx.First())?.Simulate(.85, .2, .85, .2, 1, -1);
                break;
            case "leave":
                (PointerFx.Find(arg) ?? PointerFx.First())?.SimulateLeave();
                break;
            case "scramble":
                if (MotionFx.FindScrambleTarget(arg) is { } target) MotionFx.Scramble(target);
                break;
            case "curtain":
                MotionFx.SplitCurtain(() => { if (_signedIn) NavigateTo(typeof(DashboardPage)); });
                break;
            case "login-success":
                (RootFrame.Content as LoginPage)?.ShowSuccess();
                AfterSuccessBeat(() => MotionFx.SplitCurtain(() => (RootFrame.Content as LoginPage)?.ResetSuccess()));
                break;
            case "magnet":
                if (FindButton(RootGrid, arg) is { } magnet)
                {
                    var clock = System.Diagnostics.Stopwatch.StartNew();
                    var timer = DispatcherQueue.CreateTimer();
                    timer.Interval = TimeSpan.FromMilliseconds(16);
                    timer.Tick += (_, _) =>
                    {
                        var t = clock.ElapsedMilliseconds / 900.0;
                        if (t >= 1) { timer.Stop(); MotionFx.MagnetTo(magnet, 0, 0, 400); return; }
                        // Simulated pointer path across the button: (x, y) from (.05, .1) to (.95, .9).
                        double x = .05 + .9 * t, y = .1 + .8 * t;
                        MotionFx.MagnetTo(magnet, (float)((x - .5) * MotionFx.MagnetX), (float)((y - .5) * MotionFx.MagnetY), 320);
                    };
                    timer.Start();
                }
                break;
            case "studio":
                Studio.StudioHost.Visible?.RunProbe(arg);
                break;
            case "chart":
                // chart:<point> shows the tooltip of that point on every chart of the page; chart: hides it.
                foreach (var chart in Charts(RootFrame).Concat(Microsoft.UI.Xaml.Media.VisualTreeHelper.GetOpenPopupsForXamlRoot(Content.XamlRoot).SelectMany(x => Charts(x.Child)))) chart.Hover(int.TryParse(arg, out var point) ? point : null);
                break;
            case "skeleton":
                // Replays the dashboard's first-load skeleton for 1.4 s (the cache usually makes the real one too short to see).
                if (RootFrame.Content is DashboardPage dash)
                {
                    dash.ProbeSkeleton();
                    var hide = DispatcherQueue.CreateTimer();
                    hide.Interval = TimeSpan.FromMilliseconds(1400);
                    hide.IsRepeating = false;
                    hide.Tick += (_, _) => { hide.Stop(); MotionFx.HideSkeleton(dash); };
                    hide.Start();
                }
                break;
            case "toast-success":
                App.Host.Services.GetRequiredService<InfoBarService>().Success("Prévia de movimento (DEBUG): nenhum dado foi alterado.");
                break;
            case "toast-stack":
            {
                var toasts = App.Host.Services.GetRequiredService<InfoBarService>();
                toasts.Success("Prévia (DEBUG) 1/4: nenhum dado foi alterado.");
                After(500, () => toasts.Info("Prévia (DEBUG) 2/4: nenhum dado foi alterado."));
                After(1000, () => toasts.Success("Prévia (DEBUG) 3/4: nenhum dado foi alterado."));
                After(1500, () => toasts.Info("Prévia (DEBUG) 4/4: a mais antiga sai."));
                break;
            }
            case "hover":
                if (MicroFx.FindHoverTarget(arg) is { } hoverOn) MicroFx.HoverTo(hoverOn, true);
                break;
            case "unhover":
                if (MicroFx.FindHoverTarget(arg) is { } hoverOff) MicroFx.HoverTo(hoverOff, false);
                break;
            case "field":
                if (MicroFx.FindField(arg) is { } fieldOn) MicroFx.FieldTo(fieldOn, true);
                break;
            case "open":
                // UIA Expand is refused when the window is not in the foreground; open the list from inside instead.
                if (MicroFx.FindField(arg) is ComboBox combo) combo.IsDropDownOpen = true;
                break;
            case "close":
                if (MicroFx.FindField(arg) is ComboBox comboOff) comboOff.IsDropDownOpen = false;
                break;
            case "switch":
                // UIA finds the label TextBlock first (same text); flip the switch itself. The form is not saved.
                if (FindNamed(RootGrid, arg) is ToggleSwitch sw) sw.IsOn = !sw.IsOn;
                break;
            case "unfield":
                if (MicroFx.FindField(arg) is { } fieldOff) MicroFx.FieldTo(fieldOff, false);
                break;
            case "hittest":
                // hittest — for every button in the open dialogs/popups, is that button the topmost pointer hit
                // target at its centre? (UIA Invoke bypasses hit-testing, so it cannot catch an overlay.) Nothing is
                // clicked. Result in %LOCALAPPDATA%\FinanceApp\Logs\probe-hittest.txt.
                System.IO.File.AppendAllText(System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FinanceApp", "Logs", "probe-hittest.txt"),
                    HitTestReport.Run(Content.XamlRoot));
                break;
            case "go":
            {
                // go:<Kind>:<tag> — dock navigation with one catalogue transition, without saving the preference.
                var parts = arg.Split(':');
                if (parts.Length == 2 && Enum.TryParse<PageTransitionKind>(parts[0], out var kind)
                    && Destinations.FirstOrDefault(d => d.Tag == parts[1]) is { Page: not null } dest && RootFrame.CurrentSourcePageType != dest.Page)
                {
                    var from = Array.FindIndex(Destinations, d => d.Page == RootFrame.CurrentSourcePageType);
                    var to = Array.FindIndex(Destinations, d => d.Tag == parts[1]);
                    var origin = DockButtons().FirstOrDefault(b => Equals(b.Tag, parts[1]));
                    SelectDockItem(dest.Tag);
                    PageTransitions.Run(kind, RootFrame, () => NavigateTo(dest.Page), to >= from ? 1 : -1, dest.Label, origin);
                }
                break;
            }
            case "dock":
            {
                // Simulated pointer travelling along the dock (left → right), then leaving it.
                var clock = System.Diagnostics.Stopwatch.StartNew();
                var timer = DispatcherQueue.CreateTimer();
                timer.Interval = TimeSpan.FromMilliseconds(16);
                timer.Tick += (_, _) =>
                {
                    var t = clock.ElapsedMilliseconds / 1400.0;
                    if (t >= 1) { timer.Stop(); MicroFx.Magnify(DockItems, null); return; }
                    MicroFx.Magnify(DockItems, DockItems.ActualWidth * (.04 + .92 * t));
                };
                timer.Start();
                break;
            }
            case "tooltip":
                if (FindNamed(RootGrid, arg) is FrameworkElement owner && ToolTipService.GetToolTip(owner) is { } original)
                {
                    var tip = original as ToolTip ?? new ToolTip { Content = original };
                    if (!ReferenceEquals(tip, original)) ToolTipService.SetToolTip(owner, tip);
                    tip.PlacementTarget = owner;
                    tip.Placement = Microsoft.UI.Xaml.Controls.Primitives.PlacementMode.Top;
                    tip.XamlRoot = owner.XamlRoot;
                    tip.IsOpen = true;
                    After(1600, () => { tip.IsOpen = false; if (!ReferenceEquals(tip, original)) ToolTipService.SetToolTip(owner, original); });
                }
                break;
            case "privacy":
                MicroFx.PaletteDissolve(RootGrid, () => App.Host.Services.GetRequiredService<DashboardViewModel>().ToggleValuesVisibilityCommand.Execute(null));
                break;
            case "roll":
                (RootFrame.Content as RecurringPage)?.ProbeRoll();
                break;
            case "month":
                (RootFrame.Content as TransactionsPage)?.ProbeMonth(arg);
                break;
            case "card":
                (RootFrame.Content as TransactionsPage)?.ProbeCard(int.TryParse(arg, out var card) ? card : -1);
                break;
            case "savesync":
                if (RootFrame.Content is SettingsPage settings)
                {
                    settings.ProbeSaveSync(0);
                    After(600, () => settings.ProbeSaveSync(1));
                    After(1900, () => settings.ProbeSaveSync(2));
                }
                break;
        }
    }

    private void After(int ms, Action action)
    {
        var timer = DispatcherQueue.CreateTimer();
        timer.Interval = TimeSpan.FromMilliseconds(ms);
        timer.IsRepeating = false;
        timer.Tick += (_, _) => { timer.Stop(); Motion.LiveTimers.Remove(timer); action(); };
        Motion.LiveTimers.Add(timer);
        timer.Start();
    }

    private static DependencyObject? FindNamed(DependencyObject root, string name)
    {
        var n = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < n; i++)
        {
            var child = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetChild(root, i);
            if (child is UIElement ui && Microsoft.UI.Xaml.Automation.AutomationProperties.GetName(ui) == name) return child;
            if (FindNamed(child, name) is { } hit) return hit;
        }
        return null;
    }
#endif

    private void ShellNav_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string tag }) Navigate(tag);
    }

    private IEnumerable<Button> DockButtons() => DockItems.Children.OfType<Button>().Where(b => b.Tag is string);

    private void SelectDockItem(string? tag)
    {
        _selectedTag = tag;
        foreach (var button in DockButtons())
        {
            var selected = Equals(button.Tag, tag);
            if (button.Content is StackPanel panel && panel.Children.Count == 2 && panel.Children[1] is TextBlock label)
            {
                var reveal = selected && label.Visibility == Visibility.Collapsed;
                label.Visibility = selected ? Visibility.Visible : Visibility.Collapsed;
                // The label unfolds next to the icon while the indicator glides over.
                if (reveal) Motion.SlideIn(label, -8, MotionTokens.Short);
                label.Foreground = (Brush)Application.Current.Resources["FaSoftBrush"];
            }
            ToolTipService.SetToolTip(button, selected ? null : $"{Destinations.First(d => d.Tag == (string)button.Tag).Label} · {Array.FindIndex(Destinations, d => d.Tag == (string)button.Tag) + 1}");
            AutomationPropertiesHelper.SetSelected(button, selected);
        }

        DockItems.UpdateLayout();
        MoveDockIndicator(animate: true);
    }

    private void MoveDockIndicator(bool animate)
    {
        var target = DockButtons().FirstOrDefault(b => Equals(b.Tag, _selectedTag));
        if (target is null || target.ActualWidth <= 0)
        {
            DockIndicator.Opacity = 0;
            return;
        }

        var origin = target.TransformToVisual(DockItems).TransformPoint(new Windows.Foundation.Point(0, 0));
        var width = target.ActualWidth;
        var wasHidden = DockIndicator.Opacity == 0;
        DockIndicator.Opacity = 1;

        if (!animate || wasHidden || !Motion.AnimationsEnabled)
        {
            DockIndicatorShift.X = origin.X;
            DockIndicator.Width = width;
            return;
        }

        // Indicator glides to the new item and resizes to its label (COMPOSE ease, Short).
        var moveX = Motion.EasedTo(origin.X, MotionTokens.Short);
        var resize = Motion.EasedTo(width, MotionTokens.Short, dependent: true);
        Storyboard.SetTarget(moveX, DockIndicatorShift);
        Storyboard.SetTargetProperty(moveX, "X");
        Storyboard.SetTarget(resize, DockIndicator);
        Storyboard.SetTargetProperty(resize, "Width");
        var story = new Storyboard();
        story.Children.Add(moveX);
        story.Children.Add(resize);
        story.Begin();
    }

    private void AttachDockShadow()
    {
        // Short, subtle drop shadow: at most ~5 px past the dock edge (leo, 11/12: no big halo, no flat cut). A SpriteVisual's DropShadow is not clipped
        // to the visual's bounds (a LayerVisual's is, which produced the hard rectangle); its mask is the dock's own
        // rounded shape rendered through a visual surface, so the shadow follows the 16 px corners.
        var compositor = ElementCompositionPreview.GetElementVisual(Dock).Compositor;
        var geometry = compositor.CreateRoundedRectangleGeometry();
        geometry.CornerRadius = new Vector2(16, 16);
        var shape = compositor.CreateSpriteShape(geometry);
        shape.FillBrush = compositor.CreateColorBrush(ColorHelper.FromArgb(0xFF, 0x1F, 0x21, 0x29));
        var shapeVisual = compositor.CreateShapeVisual();
        shapeVisual.Shapes.Add(shape);
        var surface = compositor.CreateVisualSurface();
        surface.SourceVisual = shapeVisual;
        var mask = compositor.CreateSurfaceBrush(surface);
        mask.Stretch = CompositionStretch.None;

        var sprite = compositor.CreateSpriteVisual();
        sprite.Brush = mask;
        var shadow = compositor.CreateDropShadow();
        shadow.BlurRadius = 5;
        shadow.Offset = new Vector3(0, 1.5f, 0);
        shadow.Color = ColorHelper.FromArgb(0xFF, 0x04, 0x04, 0x07);
        shadow.Opacity = .45f;
        shadow.Mask = mask;
        sprite.Shadow = shadow;
        ElementCompositionPreview.SetElementChildVisual(DockShadowHost, sprite);

        void Resize()
        {
            var size = new Vector2((float)Dock.ActualWidth, (float)Dock.ActualHeight);
            geometry.Size = size;
            shapeVisual.Size = size;
            surface.SourceSize = size;
            sprite.Size = size;
        }

        Dock.SizeChanged += (_, _) => Resize();
        Resize();
    }
    // ───────────────────────── quick add & profile ─────────────────────────

    private void QuickAdd_Click(object sender, RoutedEventArgs e) => ShowQuickAdd(sender as FrameworkElement ?? TopQuickAddButton);

    private void ShowQuickAdd(FrameworkElement anchor)
    {
        _quickAddFlyout ??= BuildMenuFlyout(
            header: null,
            eyebrow: "NOVO MOVIMENTO",
            width: 280,
            items:
            [
                ("Nova receita", () => _ = OpenCreateAsync("income")),
                ("Novo gasto", () => _ = OpenCreateAsync("expense")),
                ("Nova conta", () => _ = OpenCreateAsync("account")),
                ("Novo investimento", () => _ = OpenCreateAsync("investment")),
            ]);
        var below = anchor == TopQuickAddButton;
        _quickAddFlyout.ShowAt(anchor, new FlyoutShowOptions
        {
            Placement = below ? FlyoutPlacementMode.BottomEdgeAlignedRight : FlyoutPlacementMode.Top,
        });
    }

    private void Profile_Click(object sender, RoutedEventArgs e)
    {
        _profileFlyout ??= BuildMenuFlyout(
            header: "Minha conta",
            eyebrow: null,
            width: 320,
            items:
            [
                ("Meu perfil", () => Navigate("settings")),
                ("Configurações", () => Navigate("settings")),
                ("Aparência", () => Navigate("settings")),
                ("Atalhos de teclado", () => _ = ShowShortcutsAsync()),
                ("Sair", () => _ = ConfirmLogoutAsync()),
            ]);
        _profileFlyout.ShowAt(ProfileButton, new FlyoutShowOptions { Placement = FlyoutPlacementMode.BottomEdgeAlignedRight });
    }

    private Flyout BuildMenuFlyout(string? header, string? eyebrow, double width, (string Label, Action Invoke)[] items)
    {
        var flyout = new Flyout();
        var presenterStyle = new Style(typeof(FlyoutPresenter));
        presenterStyle.Setters.Add(new Setter(FlyoutPresenter.BackgroundProperty, Application.Current.Resources["FaRaisedBrush"]));
        presenterStyle.Setters.Add(new Setter(FlyoutPresenter.BorderBrushProperty, Application.Current.Resources["FaRaisedEdgeBrush"]));
        presenterStyle.Setters.Add(new Setter(FlyoutPresenter.BorderThicknessProperty, new Thickness(1)));
        presenterStyle.Setters.Add(new Setter(FlyoutPresenter.CornerRadiusProperty, new CornerRadius(12)));
        presenterStyle.Setters.Add(new Setter(FlyoutPresenter.PaddingProperty, new Thickness(0)));
        presenterStyle.Setters.Add(new Setter(FrameworkElement.MinWidthProperty, width));
        flyout.FlyoutPresenterStyle = presenterStyle;

        var stack = new StackPanel { Width = width, Padding = new Thickness(12, 20, 12, 12) };
        if (header is not null)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 18, Margin = new Thickness(12, 2, 0, 4) };
            row.Children.Add(new LineIcon { Kind = "user", Width = 24, Height = 24, Foreground = (Brush)Application.Current.Resources["FaInkBrush"] });
            row.Children.Add(new TextBlock { Text = header, FontSize = 22, FontFamily = (FontFamily)Application.Current.Resources["FaFontDisplay"], Foreground = (Brush)Application.Current.Resources["FaInkBrush"], VerticalAlignment = VerticalAlignment.Center });
            stack.Children.Add(row);
            stack.Children.Add(new TextBlock { Text = "Workspace pessoal", FontSize = 14, Foreground = (Brush)Application.Current.Resources["FaMutedBrush"], Margin = new Thickness(12, 2, 0, 10) });
        }
        if (eyebrow is not null)
        {
            stack.Children.Add(new TextBlock { Text = eyebrow, Style = (Style)Application.Current.Resources["FaEyebrowText"], Margin = new Thickness(12, 0, 0, 8) });
        }

        foreach (var (label, invoke) in items)
        {
            var button = new Button { Content = label, Style = (Style)RootGrid.Resources["MenuRowStyle"], Padding = new Thickness(32, 0, 20, 0) };
            button.Click += (_, _) =>
            {
                flyout.Hide();
                invoke();
            };
            stack.Children.Add(button);
        }

        flyout.Content = stack;
        return flyout;
    }

    /// <summary>Opens a creation flow from anywhere: navigates to the owning page and asks it to show its dialog.</summary>
    private async Task OpenCreateAsync(string kind)
    {
        var tag = kind switch
        {
            "income" or "expense" or "account" => "transactions",
            "investment" => "investments",
            _ => "transactions",
        };
        Navigate(tag);
        await Task.Delay(Motion.FadesEnabled ? 260 : 30);
        switch (RootFrame.Content)
        {
            case TransactionsPage transactions:
                await transactions.OpenCreateAsync(kind);
                break;
            case InvestmentsPage investments:
                await investments.OpenCreateAsync();
                break;
        }
    }

    private async Task ShowShortcutsAsync()
    {
        var grid = new Grid { ColumnSpacing = 32, RowSpacing = 10, MinWidth = 420 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var rows = new (string, string)[]
        {
            ("Buscar em tudo", "Ctrl K"), ("Novo movimento", "Ctrl N"), ("Visão geral", "Ctrl D"),
            ("Movimentos e contas", "Ctrl T"), ("Recorrências", "Ctrl R"),
            ("Investimentos", "Ctrl I"), ("Configurações", "Ctrl S"), ("Ocultar valores", "Ctrl H"),
            ("Tela cheia", "F11"), ("Sair", "Ctrl Q"),
        };
        for (var i = 0; i < rows.Length; i++)
        {
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var name = new TextBlock { Text = rows[i].Item1, Style = (Style)Application.Current.Resources["FaBodyText"] };
            var keys = new TextBlock { Text = rows[i].Item2, Style = (Style)Application.Current.Resources["FaLabelText"] };
            Grid.SetRow(name, i); Grid.SetRow(keys, i); Grid.SetColumn(keys, 1);
            grid.Children.Add(name); grid.Children.Add(keys);
        }

        if (Content?.XamlRoot is not { } root) return;
        var (dialog, frame) = DesignedDialog.Create(root, "FINANCEAPP / ATALHOS", "Atalhos de teclado", "Fechar", grid, 520);
        frame.ShowCancel = false;
        await dialog.ShowSafelyAsync(root);
    }

    // ───────────────────────── global search ─────────────────────────

    private sealed record PaletteEntry(string Label, string Icon, string Hint, string Section, Action Invoke);

    private void BuildPaletteEntries()
    {
        _paletteEntries.Clear();
        for (var i = 0; i < Destinations.Length; i++)
        {
            var d = Destinations[i];
            _paletteEntries.Add(new PaletteEntry(d.Label, d.Icon, (i + 1).ToString(), "NAVEGAÇÃO", () => Navigate(d.Tag)));
        }

        _paletteEntries.Add(new PaletteEntry("Contas e cartões", "card", "", "NAVEGAÇÃO", () => Navigate("transactions")));
        _paletteEntries.Add(new PaletteEntry("Nova receita", "plus", "", "COMANDOS", () => _ = OpenCreateAsync("income")));
        _paletteEntries.Add(new PaletteEntry("Novo gasto", "plus", "", "COMANDOS", () => _ = OpenCreateAsync("expense")));
        _paletteEntries.Add(new PaletteEntry("Nova conta", "plus", "", "COMANDOS", () => _ = OpenCreateAsync("account")));
        _paletteEntries.Add(new PaletteEntry("Novo investimento", "plus", "", "COMANDOS", () => _ = OpenCreateAsync("investment")));
        _paletteEntries.Add(new PaletteEntry("Alternar tela cheia", "more", "F11", "COMANDOS", ToggleFullScreen));
        _paletteEntries.Add(new PaletteEntry("Sair da conta", "logout", "Ctrl Q", "COMANDOS", () => _ = ConfirmLogoutAsync()));

        var investments = App.Host.Services.GetRequiredService<InvestmentsViewModel>().SearchableAssets();
        foreach (var asset in investments)
        {
            _paletteEntries.Add(new PaletteEntry(asset, "trend", "", "ATIVOS", () => Navigate("investments")));
        }
    }

    private async Task ShowPaletteAsync()
    {
        if (!_signedIn) return;
        BuildPaletteEntries();
        PaletteQuery.Text = string.Empty;
        FilterPalette(string.Empty);
        PaletteOverlay.Visibility = Visibility.Visible;
        Motion.PopIn(PalettePanel);
        await Task.Yield();
        PaletteQuery.Focus(FocusState.Programmatic);
    }

    private void HidePalette()
    {
        PaletteOverlay.Visibility = Visibility.Collapsed;
    }

    private void FilterPalette(string query)
    {
        var q = query.Trim();
        _visibleEntries = string.IsNullOrEmpty(q)
            ? _paletteEntries.Where(e => e.Section == "NAVEGAÇÃO").ToList()
            : _paletteEntries.Where(e => e.Label.Contains(q, StringComparison.CurrentCultureIgnoreCase)).Take(8).ToList();
        _paletteIndex = 0;
        PaletteSection.Text = string.IsNullOrEmpty(q) ? "NAVEGAÇÃO" : "RESULTADOS";
        RenderPalette();
    }

    private void RenderPalette()
    {
        PaletteList.Children.Clear();
        PaletteEmpty.Visibility = _visibleEntries.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        var ink = (Brush)Application.Current.Resources["FaInkBrush"];
        var muted = (Brush)Application.Current.Resources["FaMutedBrush"];
        for (var i = 0; i < _visibleEntries.Count; i++)
        {
            var entry = _visibleEntries[i];
            var grid = new Grid { ColumnSpacing = 4 };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.Children.Add(new LineIcon { Kind = entry.Icon, Width = 22, Height = 22, Foreground = ink });
            var label = new TextBlock { Text = entry.Label, FontSize = 15, Foreground = ink, VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(label, 1);
            grid.Children.Add(label);
            var hint = new TextBlock { Text = entry.Hint, FontSize = 13, Foreground = muted, VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(hint, 2);
            grid.Children.Add(hint);

            var button = new Button
            {
                Content = grid,
                Style = (Style)RootGrid.Resources["PaletteRowStyle"],
                Background = i == _paletteIndex ? (Brush)Application.Current.Resources["FaDarkBrush"] : new SolidColorBrush(Colors.Transparent),
                IsTabStop = false,
            };
            AutomationPropertiesHelper.SetName(button, entry.Label);
            var captured = entry;
            button.Click += (_, _) => RunPaletteEntry(captured);
            PaletteList.Children.Add(button);
        }
    }

    private void RunPaletteEntry(PaletteEntry entry)
    {
        HidePalette();
        entry.Invoke();
    }

    private void PaletteQuery_TextChanged(object sender, TextChangedEventArgs e) => FilterPalette(PaletteQuery.Text);

    private void PaletteQuery_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        switch (e.Key)
        {
            case Windows.System.VirtualKey.Escape:
                HidePalette();
                e.Handled = true;
                break;
            case Windows.System.VirtualKey.Down:
                if (_visibleEntries.Count > 0) { _paletteIndex = (_paletteIndex + 1) % _visibleEntries.Count; RenderPalette(); }
                e.Handled = true;
                break;
            case Windows.System.VirtualKey.Up:
                if (_visibleEntries.Count > 0) { _paletteIndex = (_paletteIndex - 1 + _visibleEntries.Count) % _visibleEntries.Count; RenderPalette(); }
                e.Handled = true;
                break;
            case Windows.System.VirtualKey.Enter:
                if (_visibleEntries.Count > 0) RunPaletteEntry(_visibleEntries[_paletteIndex]);
                e.Handled = true;
                break;
            case >= Windows.System.VirtualKey.Number1 and <= Windows.System.VirtualKey.Number5 when string.IsNullOrEmpty(PaletteQuery.Text):
                var index = e.Key - Windows.System.VirtualKey.Number1;
                HidePalette();
                Navigate(Destinations[index].Tag);
                e.Handled = true;
                break;
        }
    }

    private void PaletteOverlay_PointerPressed(object sender, PointerRoutedEventArgs e) => HidePalette();

    private void PalettePanel_PointerPressed(object sender, PointerRoutedEventArgs e) => e.Handled = true;

    // ───────────────────────── accelerators ─────────────────────────

    private void NavAccelerator_Invoked(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        args.Handled = true;
        if (!_signedIn) return;
        var tag = sender.Key switch
        {
            Windows.System.VirtualKey.D => "dashboard",
            Windows.System.VirtualKey.T => "transactions",
            Windows.System.VirtualKey.A => "transactions", // the accounts are in the same screen
            Windows.System.VirtualKey.R => "recurring",
            Windows.System.VirtualKey.I => "investments",
            Windows.System.VirtualKey.S => "settings",
            _ => null,
        };
        if (tag != null) Navigate(tag);
    }

    private void LogoutAccelerator_Invoked(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        args.Handled = true;
        if (_signedIn) _ = ConfirmLogoutAsync();
    }

    private void FullScreenAccelerator_Invoked(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        args.Handled = true;
        ToggleFullScreen();
    }

    private async void CommandSearch_Click(object sender, RoutedEventArgs args) => await ShowPaletteAsync();

    private async void OpenCommandPaletteAccelerator_Invoked(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        args.Handled = true;
        await ShowPaletteAsync();
    }

    private void QuickAddAccelerator_Invoked(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        args.Handled = true;
        if (_signedIn) ShowQuickAdd(TopQuickAddButton);
    }

    private void ToggleValuesAccelerator_Invoked(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        args.Handled = true;
        if (!_signedIn) return;
        // Palette Dissolve: the current look cross-fades into the other privacy mode without moving anything.
        MicroFx.PaletteDissolve(RootGrid, () => App.Host.Services.GetRequiredService<DashboardViewModel>().ToggleValuesVisibilityCommand.Execute(null));
    }

    private void ToggleFullScreen()
    {
        var appWindow = AppWindow;
        appWindow.SetPresenter(appWindow.Presenter.Kind == AppWindowPresenterKind.FullScreen
            ? AppWindowPresenterKind.Default
            : AppWindowPresenterKind.FullScreen);
    }
}

internal static class AutomationPropertiesHelper
{
    public static void SetName(UIElement element, string name) =>
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(element, name);

    public static void SetSelected(UIElement element, bool selected) =>
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetItemStatus(element, selected ? "Selecionado" : string.Empty);
}
