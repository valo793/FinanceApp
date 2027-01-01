using System.Collections.Immutable;
using FinanceApp.Desktop.Controls;
using FinanceApp.Desktop.Controls.Analytics;
using FinanceApp.Desktop.Studio.Model;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.System;

namespace FinanceApp.Desktop.Studio;

/// <summary>A card of an analytics screen, as the screen builds it, with the parts its properties apply to.</summary>
/// <param name="Stars">Share of its row in the original design, used for the factory layout.</param>
internal sealed record StudioWidget(string Kind, FrameworkElement Element, double Stars)
{
    public KpiCard? Kpi { get; init; }
    public SectionCard? Section { get; init; }
    public Controls.Charts.ChartSurface? Chart { get; init; }
}

/// <summary>
/// The dashboard studio of one analytics screen: the widgets on their grid, the padlock that unlocks editing,
/// and the editor (selection, move, resize, guides, history). Locked, it is only the layout: every chart, filter
/// and tooltip of the screen works as before and nothing can be moved by accident.
/// </summary>
internal sealed partial class StudioHost : Grid
{
    private static readonly List<WeakReference<StudioHost>> Hosts = [];

    private readonly Dictionary<string, StudioWidget> _builtIn;
    private readonly StudioCanvas _canvas = new();
    private readonly StudioOverlay _overlay;
    private readonly Grid _surface = new();
    private readonly Grid _editBar = new();
    private readonly Button _lock;
    private readonly LockGlyph _glyph = new();
    private readonly TextBlock _lockText = Parts.Text("Personalizar", "FaLabelText", 13, "FaInkBrush");
    private readonly List<string> _selection = [];
    private DashboardLayout _factory, _saved;
    private EditHistory<DashboardLayout> _history;

    public StudioHost(string screen, IReadOnlyList<IReadOnlyList<StudioWidget>> rows)
    {
        Screen = screen;
        _builtIn = rows.SelectMany(x => x).ToDictionary(x => x.Kind);
        _factory = Factory(rows);
        _saved = LoadSaved();
        _history = new EditHistory<DashboardLayout>(_saved);
        _overlay = new StudioOverlay(_canvas, _surface);
        _canvas.Arranged += Follow;

        foreach (var widget in _saved.Widgets) AddFrame(widget);
        _canvas.SetLayout(_saved, animate: false);

        _surface.Children.Add(_overlay.Back);
        _surface.Children.Add(_canvas);
        _surface.Children.Add(_overlay.Front);
        _surface.Background = Parts.Brush("FaTransparentBrush");
        _surface.PointerPressed += (_, e) =>
        {
            if (!IsEditing || e.OriginalSource is not (Grid or StudioCanvas) || _gesture is not null) return;
            if (ReferenceEquals(e.OriginalSource, _surface) || ReferenceEquals(e.OriginalSource, _canvas)) Select([], additive: false);
        };

        RowSpacing = 0;
        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        RowDefinitions.Add(new RowDefinition());
        ColumnDefinitions.Add(new ColumnDefinition());
        ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _editBar.Visibility = Visibility.Collapsed;
        Children.Add(_editBar);
        SetColumnSpan(_editBar, 2);
        SetRow(_surface, 1);
        Children.Add(_surface);

        var content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        _glyph.Foreground = Parts.Brush("FaInkBrush");
        _glyph.VerticalAlignment = VerticalAlignment.Center;
        content.Children.Add(_glyph);
        content.Children.Add(_lockText);
        _lock = new Button
        {
            Style = Parts.Style("FaRaisedButton"), BorderBrush = Parts.Brush("FaEdgeBrush"), BorderThickness = new Thickness(1), FontWeight = Microsoft.UI.Text.FontWeights.Normal,
            MinHeight = 34, Height = 34, Padding = new Thickness(11, 0, 13, 0), CornerRadius = new CornerRadius(8), Content = content
        };
        AutomationProperties.SetName(_lock, "Personalizar dashboard");
        ToolTipService.SetToolTip(_lock, "Desbloqueia o dashboard para mover, redimensionar e personalizar os widgets (Ctrl E)");
        _lock.Click += async (_, _) => await ToggleAsync();
        BuildEditBar();
        BuildInspector();

        KeyDown += OnKeyDown;
        Loaded += (_, _) => Hosts.Add(new WeakReference<StudioHost>(this));
        Unloaded += (_, _) => Hosts.RemoveAll(x => !x.TryGetTarget(out var h) || h == this);
    }

    public string Screen { get; }

    /// <summary>Goes in the filter bar of the screen.</summary>
    public FrameworkElement LockButton => _lock;

    public bool IsEditing { get; private set; }

    public bool IsDirty => IsEditing && !_history.Current.Equivalent(_saved);

    public DashboardLayout Working => _history.Current;

    /// <summary>Cards in their order on screen, for the entrance stagger.</summary>
    public IReadOnlyList<UIElement> Cards =>
        [.. _history.Current.Widgets.Where(x => !x.Hidden).OrderBy(x => x.Y).ThenBy(x => x.X).Select(x => _canvas.Frame(x.Id)).OfType<WidgetFrame>().Select(x => (UIElement)x.Body)];

    public IReadOnlyList<string> Selection => _selection;

    public event Action? Changed;

    // ───────────────────────── layout state ─────────────────────────

    /// <summary>The original design: each row of cards side by side, with their original proportions.</summary>
    private DashboardLayout Factory(IReadOnlyList<IReadOnlyList<StudioWidget>> rows)
    {
        var widgets = ImmutableList.CreateBuilder<WidgetPlacement>();
        var y = 0;
        foreach (var row in rows)
        {
            var total = row.Sum(x => x.Stars);
            var x = 0;
            var height = 0;
            for (var i = 0; i < row.Count; i++)
            {
                var kind = WidgetCatalog.Find(row[i].Kind) ?? throw new InvalidOperationException($"Widget sem registro: {row[i].Kind}");
                var w = i == row.Count - 1 ? StudioGrid.Columns - x : (int)Math.Round(row[i].Stars / total * StudioGrid.Columns);
                widgets.Add(new WidgetPlacement(kind.Id, kind.Id, x, y, w, kind.DefaultH) { AutoHeight = true });
                x += w;
                height = Math.Max(height, kind.DefaultH);
            }
            // A row of the design shares one height.
            for (var i = widgets.Count - row.Count; i < widgets.Count; i++) widgets[i] = widgets[i] with { H = height };
            y += height;
        }
        return new DashboardLayout(DashboardLayout.FactoryId, "Padrão do FinanceApp") { Widgets = widgets.ToImmutable() };
    }

    private void AddFrame(WidgetPlacement widget)
    {
        var kind = WidgetCatalog.Find(widget.Kind)!;
        var body = _builtIn.TryGetValue(widget.Kind, out var card) && widget.Source is null && widget.Id == widget.Kind ? card.Element : CreateBody(widget, kind);
        var frame = new WidgetFrame(widget.Id, kind, body);
        frame.Surface.PointerPressed += (_, e) => OnPress(frame, ResizeEdges.None, e);
        frame.Surface.GotFocus += (_, _) => { if (IsEditing && !_selection.Contains(frame.Id)) Select([frame.Id], additive: false); };
        foreach (var handle in frame.Handles) handle.PointerPressed += (_, e) => OnPress(frame, handle.Edges, e);
        frame.Editing = IsEditing;
        _canvas.Children.Add(frame);
    }

    /// <summary>Body of a widget that isn't one of the screen's own cards. Text elements now; library widgets come from the factory.</summary>
    private FrameworkElement CreateBody(WidgetPlacement widget, WidgetKind kind) =>
        WidgetBodies.Create(widget, kind, this);

    /// <summary>Shows a layout: frames for new widgets, none for removed ones, everything in its place.</summary>
    private void Show(DashboardLayout layout, bool animate)
    {
        var ids = layout.Widgets.Select(x => x.Id).ToHashSet();
        foreach (var frame in _canvas.Children.OfType<WidgetFrame>().Where(x => !ids.Contains(x.Id)).ToList())
        {
            _canvas.Children.Remove(frame);
            frame.Release();
            _applied.Remove(frame.Id);
        }
        foreach (var widget in layout.Widgets.Where(x => _canvas.Frame(x.Id) is null)) AddFrame(widget);
        _selection.RemoveAll(x => !ids.Contains(x));
        foreach (var widget in layout.Widgets)
            if (_canvas.Frame(widget.Id) is { } frame) frame.ShownHidden = IsEditing && widget.Hidden;
        _canvas.ShowHidden = IsEditing;
        _canvas.SetLayout(layout, animate);
        ApplyStyles(rendered: false);
        PaintSelection();
        Changed?.Invoke();
    }

    /// <summary>Records a change of the working layout as one step of the history.</summary>
    private void Commit(DashboardLayout layout, string label, string? merge = null, bool animate = true)
    {
        _history.Push(layout, label, merge);
        Show(layout, animate);
    }

    // ───────────────────────── lock and unlock ─────────────────────────

    public async Task ToggleAsync()
    {
        if (IsEditing) await LockAsync();
        else Unlock();
    }

    public void Unlock()
    {
        if (IsEditing) return;
        IsEditing = true;
        _history.Reset(_saved);
        foreach (var frame in _canvas.Children.OfType<WidgetFrame>()) frame.Editing = true;
        _overlay.ShowGrid(true);
        // The first time someone edits a dashboard, they are asked whether they want the tutorial.
        if (!StudioTour.Seen)
        {
            StudioMotion.After(700, () => { if (IsEditing && XamlRoot is not null) _ = StudioTour.OfferAsync(this); });
        }
        Show(_saved, animate: false);
        _glyph.Set(open: true, animate: true);
        _lockText.Text = "Editando";
        _lock.Background = Parts.Brush("FaDarkBrush");
        _lockText.Foreground = _glyph.Foreground = Parts.Brush("FaSoftBrush");
        AutomationProperties.SetName(_lock, "Bloquear dashboard");
        Reveal(_editBar, true);
        AnnounceEditing();
        // The padlock left with the rest of the screen: the keyboard goes on inside the editor.
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () => { if (IsEditing) { Fit(); _library.Focus(FocusState.Programmatic); } });
    }

    /// <summary>Locks again. With unsaved changes, asks whether to save or discard them first; false when the person keeps editing.</summary>
    public async Task<bool> LockAsync()
    {
        if (!IsEditing) return true;
        if (IsDirty)
        {
            var choice = await AskUnsavedAsync();
            if (choice == Unsaved.KeepEditing) return false;
            if (choice == Unsaved.Save && !await SaveAsync()) return false;
        }
        IsEditing = false;
        _gesture = null;
        _selection.Clear();
        foreach (var frame in _canvas.Children.OfType<WidgetFrame>()) frame.Editing = false;
        _overlay.ShowGrid(false);
        _overlay.Clear();
        _history.Reset(_saved);
        Show(_saved, animate: true);
        _glyph.Set(open: false, animate: true);
        _lockText.Text = "Personalizar";
        _lock.ClearValue(Control.BackgroundProperty);
        _lockText.Foreground = _glyph.Foreground = Parts.Brush("FaInkBrush");
        AutomationProperties.SetName(_lock, "Personalizar dashboard");
        Reveal(_editBar, false);
        _surface.MinHeight = 0;
        AnnounceEditing();
        return true;
    }

    public event Action<bool>? EditingChanged;

    /// <summary>Any studio of the app was unlocked or locked: the window hides what is not part of the editor.</summary>
    public static event Action<bool>? FocusChanged;

    private void AnnounceEditing()
    {
        EditingChanged?.Invoke(IsEditing);
        FocusChanged?.Invoke(IsEditing);
    }

    private enum Unsaved { Save, Discard, KeepEditing }

    private async Task<Unsaved> AskUnsavedAsync()
    {
        if (XamlRoot is null) return Unsaved.Discard;
        var discard = false;
        var text = Parts.Text("Salve para manter o novo layout, ou descarte para voltar ao último layout salvo.", "FaMutedText", 16);
        text.TextWrapping = TextWrapping.Wrap;
        var drop = new Button { Content = "Descartar alterações", Style = Parts.Style("FaLinkButton"), Margin = new Thickness(0, 6, 0, 0) };
        var (dialog, frame) = DesignedDialog.Create(XamlRoot, "DASHBOARD STUDIO", "Há alterações não salvas", "Salvar", Parts.Stack(10, text, drop));
        frame.CancelText = "Continuar editando";
        drop.Click += (_, _) => { discard = true; dialog.Hide(); };
        var result = await Services.ContentDialogExtensions.ShowSafelyAsync(dialog, XamlRoot);
        return discard ? Unsaved.Discard : result == ContentDialogResult.Primary ? Unsaved.Save : Unsaved.KeepEditing;
    }

    /// <summary>Back to the last saved layout, and out of the editor.</summary>
    public void Cancel()
    {
        if (!IsEditing) return;
        _history.Reset(_saved);
        Show(_saved, animate: true);
        _ = LockAsync();
    }

    public void Undo()
    {
        if (!_history.CanUndo) return;
        Show(_history.Undo(), animate: true);
    }

    public void Redo()
    {
        if (!_history.CanRedo) return;
        Show(_history.Redo(), animate: true);
    }

    /// <summary>The factory layout, as a step that can be undone.</summary>
    public void RestoreFactory() => Commit(_factory with { Id = Working.Id, Name = Working.Name }, "Restaurar padrão");

    // ───────────────────────── selection ─────────────────────────

    public void Select(IEnumerable<string> ids, bool additive)
    {
        var list = ids.ToList();
        if (!additive) _selection.Clear();
        foreach (var id in list)
        {
            if (additive && _selection.Remove(id)) continue;
            if (!_selection.Contains(id)) _selection.Add(id);
        }
        PaintSelection();
        Changed?.Invoke();
    }

    private void PaintSelection()
    {
        foreach (var frame in _canvas.Children.OfType<WidgetFrame>()) frame.Selected = IsEditing && _selection.Contains(frame.Id);
    }

    public WidgetPlacement? Selected => _selection.Count == 0 ? null : Working.Find(_selection[^1]);

    // ───────────────────────── commands ─────────────────────────

    // Commands act quietly: the change on the dashboard is the feedback. A tool that cannot act on the selection
    // is disabled in the edit bar instead of explaining itself in a notification.

    public void Align(AlignEdge edge)
    {
        if (_selection.Count < 2) return;
        CommitIfChanged(Working with { Widgets = LayoutEngine.Align(_canvas.Measured().Widgets, _selection, edge) }, "Alinhar");
    }

    public void Distribute(GuideAxis axis)
    {
        if (_selection.Count < 3) return;
        CommitIfChanged(Working with { Widgets = LayoutEngine.Distribute(_canvas.Measured().Widgets, _selection, axis) }, "Distribuir");
    }

    public void Compact() =>
        CommitIfChanged(Working with { Widgets = LayoutEngine.Compact(_canvas.Measured().Widgets) }, "Organizar");

    public void SetSnap(int snap)
    {
        Commit(Working with { Snap = snap }, "Grade", animate: false);
        _overlay.Pulse();
    }

    public void SetGap(int gap, string? merge = null) => Commit(Working with { Gap = gap }, "Espaçamento", merge);

    public bool Guides { get; set; } = true;

    /// <summary>Turns the smart guides on or off, and shows what they look like on the chosen widget.</summary>
    public void ToggleGuides()
    {
        Guides = !Guides;
        if (!Guides) { _overlay.ShowGuides([]); return; }
        TourGuides(1800);
    }

    /// <summary>Shows the guides of the chosen widget (or the first one) for a while.</summary>
    public void TourGuides(int milliseconds = 4000)
    {
        var measured = _canvas.Measured();
        var widget = (Selected is { } s ? measured.Find(s.Id) : null) ?? measured.Widgets.FirstOrDefault(x => !x.Hidden);
        if (widget is not null)
        {
            _overlay.ShowGuides(
            [
                new(GuideAxis.Vertical, widget.X * 2), new(GuideAxis.Vertical, widget.X * 2 + widget.W), new(GuideAxis.Vertical, (widget.X + widget.W) * 2),
                new(GuideAxis.Horizontal, widget.Y * 2), new(GuideAxis.Horizontal, (widget.Y + widget.H) * 2)
            ]);
            StudioMotion.After(milliseconds, () => { if (_gesture is null) _overlay.ShowGuides([]); });
        }
    }

    // ───────────────────────── tutorial ─────────────────────────

    private const string TourLabel = "Tutorial";

    public FrameworkElement? FrameOf(string id) => _canvas.Frame(id) as FrameworkElement;

    public FrameworkElement InspectorElement => _inspector;

    /// <summary>A change shown by the tutorial: one step of the history, taken back by <see cref="TourEnd"/>.</summary>
    public void TourPreview(Func<DashboardLayout, DashboardLayout> change, bool pulse = false)
    {
        var next = change(Working);
        if (next.Equivalent(Working)) return;
        Commit(next with { Widgets = LayoutEngine.Resolve(next.Widgets, []) }, TourLabel);
        if (pulse) _overlay.Pulse();
    }

    public void TourEnd()
    {
        _overlay.ShowGuides([]);
        if (_history.UndoLabel != TourLabel) return;
        Show(_history.Undo(), animate: true);
        _history.DropRedo();
        Changed?.Invoke();
    }

    private void CommitIfChanged(DashboardLayout next, string label)
    {
        if (!next.Equivalent(Working)) Commit(next, label);
    }

    /// <summary>Hides the chosen widgets, or shows them again when they are all hidden. Their data stays as it is.</summary>
    public void ToggleHidden()
    {
        var chosen = _selection.Select(Working.Find).OfType<WidgetPlacement>().ToList();
        if (chosen.Count == 0) return;
        var hide = chosen.Any(x => !x.Hidden);
        Commit(Working.Replace(chosen.Select(x => x with { Hidden = hide })), hide ? "Ocultar" : "Mostrar");
    }

    /// <summary>Takes the chosen widgets out of the layout. Cards of the screen can come back from the library.</summary>
    public void Remove()
    {
        if (_selection.Count == 0) return;
        var ids = _selection.ToHashSet();
        Commit(Working with { Widgets = Working.Widgets.RemoveAll(x => ids.Contains(x.Id)) }, "Remover");
    }

    /// <summary>Updates one widget, for the property inspector.</summary>
    public void Update(WidgetPlacement widget, string label, string? merge = null)
    {
        var next = Working.Replace(widget);
        next = next with { Widgets = LayoutEngine.Resolve(next.Widgets, [widget.Id]) };
        Commit(next, label, merge);
    }

    public void UpdateLayout(DashboardLayout layout, string label, string? merge = null) => Commit(layout, label, merge);

    /// <summary>Adds a widget in the first free place, selected.</summary>
    public void Add(WidgetPlacement widget, string label = "Adicionar")
    {
        var kind = WidgetCatalog.Find(widget.Kind)!;
        var measured = _canvas.Measured();
        var cell = widget.W > 0 ? LayoutEngine.FreeCell(measured.Widgets, Math.Min(widget.W, StudioGrid.Columns), widget.H) : LayoutEngine.FreeCell(measured.Widgets, kind.DefaultW, kind.DefaultH);
        Commit(measured with { Widgets = measured.Widgets.Add(widget.At(cell)) }, label);
        Select([widget.Id], additive: false);
    }

    /// <summary>The screen's own cards that are not on the layout.</summary>
    public IEnumerable<string> MissingBuiltIns => _builtIn.Keys.Where(k => Working.Find(k) is null);

    private static void Toast(string message)
    {
        if (App.Host.Services.GetService(typeof(Services.InfoBarService)) is Services.InfoBarService toasts) toasts.Success(message);
    }

    // ───────────────────────── keyboard ─────────────────────────

    private void OnKeyDown(object sender, KeyRoutedEventArgs e)
    {
        var ctrl = Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Control).HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);
        var shift = Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Shift).HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);
        if (ctrl && e.Key == VirtualKey.E) { _ = ToggleAsync(); e.Handled = true; return; }
        if (!IsEditing || e.OriginalSource is TextBox or NumberBox) return;
        e.Handled = true;
        switch (e.Key)
        {
            case VirtualKey.Z when ctrl && shift: Redo(); break;
            case VirtualKey.Z when ctrl: Undo(); break;
            case VirtualKey.Y when ctrl: Redo(); break;
            case VirtualKey.S when ctrl: _ = SaveAsync(); break;
            case VirtualKey.A when ctrl: Select(Working.Widgets.Select(x => x.Id), additive: false); break;
            case VirtualKey.D when ctrl: Duplicate(); break;
            case VirtualKey.C when ctrl && shift: CopyStyle(); break;
            case VirtualKey.V when ctrl && shift: PasteStyle(); break;
            case VirtualKey.Delete: ToggleHidden(); break;
            case VirtualKey.Escape: if (_selection.Count > 0) Select([], false); else _ = LockAsync(); break;
            case VirtualKey.Left or VirtualKey.Right or VirtualKey.Up or VirtualKey.Down when _selection.Count > 0:
                Nudge(e.Key, shift);
                break;
            default: e.Handled = false; break;
        }
    }

    private void Nudge(VirtualKey key, bool resize)
    {
        var step = Math.Max(1, Working.Snap);
        var (dx, dy) = key switch { VirtualKey.Left => (-step, 0), VirtualKey.Right => (step, 0), VirtualKey.Up => (0, -step), _ => (0, step) };
        var measured = _canvas.Measured();
        var moved = _selection.Select(measured.Find).OfType<WidgetPlacement>().Select(w =>
        {
            var kind = WidgetCatalog.Find(w.Kind)!;
            return resize
                ? w.At(LayoutEngine.Resize(w.Cell, ResizeEdges.Right | ResizeEdges.Bottom, dx, dy, 1, kind.MinW, kind.MinH)) with { AutoHeight = w.AutoHeight && dy == 0 }
                : w.At(LayoutEngine.Move(w.Cell, dx, dy, 1));
        }).ToList();
        var next = measured.Replace(moved);
        Commit(next with { Widgets = LayoutEngine.Resolve(next.Widgets, _selection) }, resize ? "Redimensionar" : "Mover", resize ? "key-resize" : "key-move");
    }

    // ───────────────────────── helpers ─────────────────────────

    private static void Reveal(FrameworkElement element, bool show)
    {
        if (show)
        {
            element.Visibility = Visibility.Visible;
            if (Motion.AnimationsEnabled) Motion.EnterFromBelow(element, 10, MotionTokens.Short);
            else if (Motion.FadesEnabled) MotionFx.FadeIn(element);
            return;
        }
        if (!Motion.FadesEnabled) { element.Visibility = Visibility.Collapsed; return; }
        Motion.ExitThen(element, () => element.Visibility = Visibility.Collapsed, 6, MotionTokens.Fast);
    }

    /// <summary>The studio of the screen on display, for the DEBUG probe.</summary>
    public static StudioHost? Visible =>
        Hosts.Select(x => x.TryGetTarget(out var h) ? h : null).OfType<StudioHost>().FirstOrDefault(h => h.XamlRoot is not null && h.ActualWidth > 0 && IsShown(h));

    private static bool IsShown(FrameworkElement element)
    {
        for (DependencyObject? at = element; at is not null; at = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetParent(at))
            if (at is UIElement { Visibility: Visibility.Collapsed }) return false;
        return true;
    }
}
