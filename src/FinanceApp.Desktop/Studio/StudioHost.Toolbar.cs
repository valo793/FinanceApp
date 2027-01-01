using FinanceApp.Desktop.Controls;
using FinanceApp.Desktop.Controls.Analytics;
using FinanceApp.Desktop.Studio.Model;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;

namespace FinanceApp.Desktop.Studio;

/// <summary>The edit bar under the filters: history, grid, arrangement, and save or cancel.</summary>
internal sealed partial class StudioHost
{
    private Button _undo = null!, _redo = null!, _save = null!, _snap = null!, _gap = null!, _guidesButton = null!, _layouts = null!, _library = null!, _align = null!, _distribute = null!, _hide = null!, _leave = null!;
    private TextBlock _status = null!;
    private readonly StackPanel _tools = new() { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center };
    private readonly StackPanel _actions = new() { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center };

    private void BuildEditBar()
    {
        _layouts = Tool("layers", "Layout", "Layouts desta aba: trocar, salvar como novo, renomear, favoritar, excluir, importar e exportar", null);
        var layouts = new MenuFlyout { Placement = FlyoutPlacementMode.BottomEdgeAlignedLeft };
        layouts.Opening += (_, _) => FillLayouts(layouts);
        _layouts.Flyout = layouts;
        var library = Tool("plus", "Adicionar", "Biblioteca de widgets: adicione cards de qualquer tela, textos, ou traga de volta os que saíram", null);
        var libraryFlyout = new Flyout { Placement = FlyoutPlacementMode.BottomEdgeAlignedLeft };
        var presenter = new Style(typeof(FlyoutPresenter)) { BasedOn = Parts.Style("FaFlyoutPresenterStyle") };
        presenter.Setters.Add(new Setter(FrameworkElement.MaxWidthProperty, 1200d));
        presenter.Setters.Add(new Setter(FrameworkElement.MaxHeightProperty, 900d));
        libraryFlyout.FlyoutPresenterStyle = presenter;
        libraryFlyout.Opening += (_, _) => libraryFlyout.Content = new WidgetLibrary(this, libraryFlyout.Hide);
        library.Flyout = libraryFlyout;
        _library = library;
        _undo = Tool("undo", null, "Desfazer (Ctrl Z)", Undo);
        _redo = Tool("redo", null, "Refazer (Ctrl Y)", Redo);
        _snap = Tool("grid", "Grade", "Passo de encaixe ao mover e redimensionar", null);
        _snap.Flyout = Menu(("Livre (1 unidade)", () => SetSnap(1)), ("2 unidades", () => SetSnap(2)), ("4 unidades", () => SetSnap(4)), ("8 unidades", () => SetSnap(8)));
        _guidesButton = Tool("align", "Guias", "Guias inteligentes: encaixa nas bordas e centros dos outros widgets", () => { ToggleGuides(); Paint(); });
        var align = Tool("align", "Alinhar", "Alinha os widgets escolhidos pelo primeiro selecionado (Ctrl ou Shift para escolher vários)", null);
        align.Flyout = Menu(("Bordas esquerdas", () => Align(AlignEdge.Left)), ("Centros horizontais", () => Align(AlignEdge.CenterX)), ("Bordas direitas", () => Align(AlignEdge.Right)),
            ("Topos", () => Align(AlignEdge.Top)), ("Centros verticais", () => Align(AlignEdge.CenterY)), ("Bases", () => Align(AlignEdge.Bottom)));
        var distribute = Tool("distribute", "Distribuir", "Espaça três ou mais widgets por igual", null);
        distribute.Flyout = Menu(("Na horizontal", () => Distribute(GuideAxis.Vertical)), ("Na vertical", () => Distribute(GuideAxis.Horizontal)));
        (_align, _distribute) = (align, distribute);
        var compact = Tool("layers", "Organizar", "Sobe os widgets para fechar os espaços vazios", Compact);
        _gap = Tool("sliders", "Espaço", "Espaçamento entre os widgets", null);
        _gap.Flyout = Menu(("8 px", () => SetGap(8)), ("12 px", () => SetGap(12)), ("16 px (padrão)", () => SetGap(16)), ("20 px", () => SetGap(20)), ("24 px", () => SetGap(24)), ("32 px", () => SetGap(32)));
        var hide = _hide = Tool("eye-off", "Ocultar", "Oculta ou mostra os widgets escolhidos, sem apagar dados (Delete)", ToggleHidden);
        var help = Tool(null, "?", "Como funciona: tutorial guiado do Dashboard Studio", () => StudioTour.Start(this));
        AutomationProperties.SetName(help, "Como funciona");
        foreach (var item in new UIElement[] { _layouts, library, Separator(), _undo, _redo, Separator(), _snap, _guidesButton, align, distribute, compact, _gap, Separator(), hide, help })
            _tools.Children.Add(item);
        _tourTargets["layouts"] = _layouts;
        _tourTargets["library"] = library;
        _tourTargets["grid"] = _snap;
        _tourTargets["guides"] = _guidesButton;
        _tourTargets["align"] = align;
        _tourTargets["compact"] = compact;
        _tourTargets["gap"] = _gap;
        _tourTargets["hide"] = hide;

        _status = Parts.Text("", "FaLabelText", 12.5);
        _status.VerticalAlignment = VerticalAlignment.Center;
        var restore = Tool("refresh", "Padrão", "Restaurar padrão: volta ao layout original do FinanceApp; dá para desfazer", RestoreFactory);
        AutomationProperties.SetName(restore, "Restaurar padrão");
        _leave = Tool(null, "Concluir", "Sai da edição (Esc)", Cancel);
        _save = new Button { Content = "Salvar", Style = Parts.Style("FaPrimaryButton"), MinHeight = 34, Height = 34, Padding = new Thickness(18, 0, 18, 0), CornerRadius = new CornerRadius(8) };
        _save.Click += async (_, _) => await SaveAsync();
        ToolTipService.SetToolTip(_save, "Salva o layout (Ctrl S)");
        foreach (var item in new UIElement[] { _status, restore, _leave, _save }) _actions.Children.Add(item);
        _tourTargets["save"] = _actions;
        _tourTargets["leave"] = _leave;

        var row = new Grid { ColumnSpacing = 12 };
        row.ColumnDefinitions.Add(new ColumnDefinition());
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        row.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var scroll = new ScrollViewer
        {
            Content = _tools, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
            HorizontalScrollMode = ScrollMode.Enabled, VerticalScrollMode = ScrollMode.Disabled
        };
        row.Children.Add(scroll);
        SetColumn(_actions, 1);
        row.Children.Add(_actions);
        var bar = new Border
        {
            Style = Parts.Style("FaCard"), CornerRadius = new CornerRadius(10), Padding = new Thickness(12, 9, 12, 9), Margin = new Thickness(0, 0, 0, Parts.ColumnGap),
            Child = row
        };
        AutomationProperties.SetName(bar, "Barra de edição do dashboard");
        _editBar.Children.Add(bar);
        // Narrow windows: the tools keep only their icons (names and tooltips stay) instead of being cut off.
        var labels = _tools.Children.OfType<Button>().Where(b => b != _layouts)
            .Select(b => b.Content as StackPanel).OfType<StackPanel>()
            .Where(p => p.Children.Count == 2 && p.Children[0].Visibility == Visibility.Visible).Select(p => p.Children[1]).ToList();
        // The bar stays on one line when dropping the names of the arrangement tools is enough. Labels teach what each
        // tool does, so the others go last: before that the save buttons move to a line of their own.
        var arrangement = new[] { align, distribute, compact }.Select(b => ((StackPanel)b.Content).Children[1]).ToList();
        var fitted = double.NaN;
        row.SizeChanged += (_, e) =>
        {
            var width = e.NewSize.Width;
            if (Math.Abs(width - fitted) < 1) return;
            fitted = width;
            foreach (var label in labels) label.Visibility = Visibility.Visible;
            var infinite = new Windows.Foundation.Size(double.PositiveInfinity, double.PositiveInfinity);
            _tools.Measure(infinite);
            _actions.Measure(infinite);
            var tools = _tools.DesiredSize.Width;
            bool Fits() => tools + row.ColumnSpacing + _actions.DesiredSize.Width <= width + 1;
            if (!Fits())
            {
                foreach (var label in arrangement) label.Visibility = Visibility.Collapsed;
                _tools.Measure(infinite);
                var shorter = _tools.DesiredSize.Width;
                if (shorter + row.ColumnSpacing + _actions.DesiredSize.Width <= width + 1) tools = shorter;
                else foreach (var label in arrangement) label.Visibility = Visibility.Visible;
            }
            var oneLine = Fits();
            row.RowSpacing = oneLine ? 0 : 8;
            SetRow(_actions, oneLine ? 0 : 1);
            SetColumn(_actions, oneLine ? 1 : 0);
            SetColumnSpan(_actions, oneLine ? 1 : 2);
            SetColumnSpan(scroll, oneLine ? 1 : 2);
            _actions.HorizontalAlignment = HorizontalAlignment.Right;
            if (!oneLine && tools > width + 1)
                foreach (var label in labels) label.Visibility = Visibility.Collapsed;
        };
        Changed += Paint;
        Paint();
    }

    private void Paint()
    {
        _undo.IsEnabled = _history.CanUndo;
        _redo.IsEnabled = _history.CanRedo;
        ToolTipService.SetToolTip(_undo, _history.UndoLabel is { } u ? $"Desfazer: {u} (Ctrl Z)" : "Nada para desfazer");
        ToolTipService.SetToolTip(_redo, _history.RedoLabel is { } r ? $"Refazer: {r} (Ctrl Y)" : "Nada para refazer");
        Label(_layouts, (Working.Id == FavoriteId ? "★ " : "") + Working.Name);
        Label(_snap, Working.Snap <= 1 ? "Grade livre" : $"Grade {Working.Snap}");
        Label(_gap, $"Espaço {Working.Gap}");
        _guidesButton.Foreground = Parts.Brush(Guides ? "FaSoftBrush" : "FaMutedBrush");
        AutomationProperties.SetItemStatus(_guidesButton, Guides ? "Ativas" : "Desligadas");
        _status.Text = IsDirty ? "Não salvo" : IsEditing ? "Salvo" : "";
        ToolTipService.SetToolTip(_status, IsDirty ? "Há alterações que ainda não foram salvas" : "Tudo salvo");
        _status.Foreground = Parts.Brush(IsDirty ? "FaSoftBrush" : "FaMutedBrush");
        _save.IsEnabled = IsDirty;
        // One way out of the editor: it says whether leaving drops something.
        Label(_leave, IsDirty ? "Cancelar" : "Concluir");
        ToolTipService.SetToolTip(_leave, IsDirty ? "Descarta as alterações desde o último salvamento e sai da edição" : "Sai da edição (Esc)");
        // Usable only when the selection allows it: alinhar needs two widgets, distribuir three, ocultar one.
        _align.IsEnabled = _selection.Count >= 2;
        _distribute.IsEnabled = _selection.Count >= 3;
        _hide.IsEnabled = _selection.Count >= 1;
    }

    private void FillLayouts(MenuFlyout menu)
    {
        menu.Items.Clear();
        foreach (var layout in Layouts)
        {
            var item = new ToggleMenuFlyoutItem
            {
                Text = (layout.Id == FavoriteId ? "★ " : "") + layout.Name + (layout.IsFactory ? " (protegido)" : ""),
                IsChecked = layout.Id == Working.Id
            };
            var id = layout.Id;
            item.Click += async (_, _) => await SwitchAsync(id);
            menu.Items.Add(item);
        }
        menu.Items.Add(new MenuFlyoutSeparator());
        void Add(string text, string icon, Action run, bool enabled = true)
        {
            var item = new MenuFlyoutItem { Text = text, IsEnabled = enabled, Icon = new FontIcon { Glyph = icon } };
            item.Click += (_, _) => run();
            menu.Items.Add(item);
        }
        Add("Salvar como novo layout", "\uE74E", SaveAsNew);
        Add("Renomear…", "\uE8AC", () => _ = RenameAsync(), !Working.IsFactory);
        Add(Working.Id == FavoriteId ? "Tirar dos favoritos" : "Abrir este layout primeiro (favorito)", "\uE734", ToggleFavorite);
        Add("Excluir…", "\uE74D", () => _ = DeleteAsync(), !Working.IsFactory);
        menu.Items.Add(new MenuFlyoutSeparator());
        Add("Exportar…", "\uEDE1", () => _ = ExportAsync());
        Add("Importar…", "\uE8B5", () => _ = ImportAsync());
    }

    private static void Label(Button button, string text)
    {
        if (button.Content is StackPanel { Children: [_, TextBlock label] }) label.Text = text;
        AutomationProperties.SetName(button, text);
    }

    private readonly Dictionary<string, FrameworkElement> _tourTargets = [];

    /// <summary>A part of the edit bar, for the tutorial.</summary>
    public FrameworkElement? ToolOf(string name) => _tourTargets.GetValueOrDefault(name);

    private static Button Tool(string? icon, string? text, string tip, Action? run)
    {
        var content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 7 };
        content.Children.Add(new LineIcon { Kind = icon, Width = 16, Height = 16, Visibility = icon is null ? Visibility.Collapsed : Visibility.Visible });
        if (text is not null) content.Children.Add(Parts.Text(text, "FaLabelText", 13, "FaInkBrush"));
        var button = new Button
        {
            Style = Parts.Style("FaRaisedButton"), FontWeight = Microsoft.UI.Text.FontWeights.Normal, MinHeight = 34, Height = 34, MinWidth = 34,
            Padding = new Thickness(text is null ? 9 : 11, 0, text is null ? 9 : 12, 0), CornerRadius = new CornerRadius(8), Content = content
        };
        AutomationProperties.SetName(button, text ?? tip.Split(" (")[0]);
        ToolTipService.SetToolTip(button, tip);
        if (run is not null) button.Click += (_, _) => run();
        return button;
    }

    private static MenuFlyout Menu(params (string Text, Action Run)[] items)
    {
        var menu = new MenuFlyout { Placement = FlyoutPlacementMode.BottomEdgeAlignedLeft };
        foreach (var (text, run) in items)
        {
            var item = new MenuFlyoutItem { Text = text };
            item.Click += (_, _) => run();
            menu.Items.Add(item);
        }
        return menu;
    }

    private static Border Separator() => new() { Width = 1, Height = 20, Background = Parts.Brush("FaLineBrush"), Margin = new Thickness(4, 0, 4, 0), VerticalAlignment = VerticalAlignment.Center };
}
