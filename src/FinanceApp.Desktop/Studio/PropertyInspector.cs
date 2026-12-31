using System.Globalization;
using FinanceApp.Desktop.Controls;
using FinanceApp.Desktop.Controls.Analytics;
using FinanceApp.Desktop.Studio.Model;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;

namespace FinanceApp.Desktop.Studio;

/// <summary>
/// The property panel of the editor. With widgets chosen it shows the groups that apply to them (the last one
/// chosen gives the values; a change goes to all); with none, the properties of the whole dashboard. Every editor
/// writes to the working layout as one step of the history, and a drag of a slider is one step.
/// </summary>
internal sealed partial class PropertyInspector : Grid
{
    public const double PanelWidth = 356;

    private static readonly HashSet<string> Collapsed = [PropertySchema.Look, "Estilos"];
    private static readonly string[] Swatches =
    [
        "token:FaPinkBrush", "token:FaVioletBrush", "token:FaBlueBrush", "token:FaAmberBrush", "token:FaGreenBrush", "token:FaSoftBrush",
        "token:FaInkBrush", "token:FaMutedBrush", "token:FaSurfaceBrush", "token:FaRaisedBrush", "#34C3B5", "#4FA3F7", "#E0A458", "#000000", "#FFFFFF", "#00000000"
    ];

    private readonly StudioHost _host;
    private readonly StackPanel _content = new() { Spacing = 14, Padding = new Thickness(20, 6, 22, 24) };
    private readonly TextBlock _heading = Parts.Text("", "FaSectionText", 18);
    private readonly TextBlock _subheading = Parts.Text("", "FaLabelText", 12.5);
    private readonly ScrollViewer _scroll;
    private readonly List<Action> _refreshers = [];
    private string _structure = "";
    private string _role = "title";
    private bool _painting;

    public PropertyInspector(StudioHost host)
    {
        _host = host;
        Width = PanelWidth;
        VerticalAlignment = VerticalAlignment.Top;
        _subheading.TextWrapping = TextWrapping.Wrap;
        var header = Parts.Stack(3, Parts.Text("PROPRIEDADES", "FaEyebrowText", 10.5, "FaPinkBrush"), _heading, _subheading);
        header.Padding = new Thickness(20, 18, 20, 12);
        _scroll = new ScrollViewer { Content = _content, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        var layout = new Grid();
        layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        layout.RowDefinitions.Add(new RowDefinition());
        layout.Children.Add(header);
        SetRow(_scroll, 1);
        layout.Children.Add(_scroll);
        var card = new Border
        {
            Style = Parts.Style("FaCard"), Padding = new Thickness(0), CornerRadius = new CornerRadius(12), BorderBrush = Parts.Brush("FaEdgeBrush"), BorderThickness = new Thickness(1), Child = layout
        };
        AutomationProperties.SetName(card, "Painel de propriedades");
        Children.Add(card);
        RenderTransform = new TranslateTransform();
    }

    /// <summary>The panel follows the editor: rebuilt when the choice changes, only refreshed when values do.</summary>
    public void Refresh()
    {
        var widget = _host.Selected;
        var kind = widget is null ? null : WidgetCatalog.Find(widget.Kind);
        var resolved = widget is null ? null : StyleCatalog.Resolve(_host.Working, widget);
        var structure = $"{string.Join(",", _host.Selection)}|{kind?.Id}|{_role}|{resolved?.GetValueOrDefault("chart.type")}";
        if (structure != _structure)
        {
            _structure = structure;
            Rebuild(widget, kind);
            return;
        }
        _painting = true;
        try { foreach (var refresh in _refreshers) refresh(); }
        finally { _painting = false; }
    }

    private void Rebuild(WidgetPlacement? widget, WidgetKind? kind)
    {
        _refreshers.Clear();
        _content.Children.Clear();
        _painting = true;
        try
        {
            if (widget is null || kind is null) Dashboard();
            else Widget(widget, kind);
        }
        finally { _painting = false; }
    }

    // ───────────────────────── dashboard ─────────────────────────

    private void Dashboard()
    {
        _heading.Text = "Dashboard";
        _subheading.Text = "Valem para todos os widgets que não definem os seus. Selecione um widget para editar só ele.";
        var theme = Group("Tema", null);
        theme.Children.Add(Row("Tema do dashboard", Combo(StyleCatalog.DashboardThemes.Select(x => new Option(x.Key, x.Value.Name)).ToList(),
            () => _host.Working.Theme, v => _host.SetTheme(v ?? Themes.Default)), null));
        var defs = new[]
        {
            new PropertyDef("chart.palette", "Paleta dos gráficos", EditorKind.Choice) { Options = StyleCatalog.Palettes.Select(x => new Option(x.Key, x.Value.Name)).ToList(), Default = "financeapp" },
            new PropertyDef("card.material", "Material dos cartões", EditorKind.Choice) { Options = PropertySchema.For(WidgetCatalog.Find("text.note")!).First(g => g.Name == PropertySchema.Look).Properties[0].Options },
            new PropertyDef("card.radius", "Arredondamento", EditorKind.Slider) { Min = 0, Max = 40, Unit = "px" },
            new PropertyDef("card.border.color", "Cor da borda", EditorKind.Color),
            new PropertyDef("type.title.font", "Fonte dos títulos", EditorKind.Font) { Options = PropertySchema.Fonts, Default = "text" },
            new PropertyDef("type.title.color", "Cor dos títulos", EditorKind.Color),
        };
        var look = Group("Estilo do dashboard", null);
        foreach (var def in defs)
            look.Children.Add(Property(def, () => _host.Working.Style, () => StyleCatalog.DashboardThemes.GetValueOrDefault(_host.Working.Theme)?.Style ?? Bag.Empty,
                (v, merge) => _host.SetDashboardProperty(def.Key, v, def.Label, merge)));
        var grid = Group("Grade e espaçamento", null);
        grid.Children.Add(Row("Espaço entre widgets", Slider(new PropertyDef("gap", "", EditorKind.Slider) { Min = 0, Max = 40, Unit = "px" },
            () => _host.Working.Gap.ToString(CultureInfo.InvariantCulture), (v, merge) => _host.SetGap((int)(StyleApplier.Parse(v) ?? 16), merge)), null));
        grid.Children.Add(Row("Encaixe na grade", Chips([new("1", "Livre"), new("2", "2"), new("4", "4"), new("8", "8")],
            () => _host.Working.Snap.ToString(CultureInfo.InvariantCulture), v => _host.SetSnap(int.Parse(v ?? "2", CultureInfo.InvariantCulture))), null));
    }

    // ───────────────────────── widget ─────────────────────────

    private void Widget(WidgetPlacement first, WidgetKind kind)
    {
        var count = _host.Selection.Count;
        _heading.Text = count > 1 ? $"{count} widgets" : kind.Name;
        _subheading.Text = count > 1 ? $"Os valores são de “{kind.Name}”; as mudanças valem para todos os escolhidos." : $"{kind.Category} · {kind.Description}";
        string Id() => _host.Selected?.Id ?? first.Id;
        WidgetPlacement Current() => _host.Working.Find(Id()) ?? first;

        _content.Children.Add(Actions());

        var groups = PropertySchema.For(kind).ToList();
        foreach (var group in groups)
        {
            if (group.Name == PropertySchema.Layout)
            {
                var panel = Group(group.Name, "Posição na grade de 48 colunas e comportamento");
                panel.Children.Add(Position(kind, Current));
                Fill(panel, group.Properties, Current, kind);
                Data(kind, Current);
                Presets(kind, Current);
                Typography(kind, Current);
                continue;
            }
            var properties = group.Properties.Where(p => Applies(p, kind, Current)).ToList();
            Fill(Group(group.Name, null), properties, Current, kind);
        }
    }

    private bool Applies(PropertyDef def, WidgetKind kind, Func<WidgetPlacement> current)
    {
        if (!kind.IsChart) return true;
        var bars = StyleCatalog.Resolve(_host.Working, current()).GetValueOrDefault("chart.type") is { } type ? type == "bar" : kind.Shape == WidgetShape.BarChart;
        if (def.Key.StartsWith("bar.", StringComparison.Ordinal)) return bars;
        if (def.Key.StartsWith("line.", StringComparison.Ordinal) || def.Key.StartsWith("marker.", StringComparison.Ordinal) || def.Key.StartsWith("area.", StringComparison.Ordinal)) return !bars;
        return true;
    }

    private void Fill(StackPanel panel, IEnumerable<PropertyDef> properties, Func<WidgetPlacement> current, WidgetKind kind)
    {
        foreach (var def in properties)
            panel.Children.Add(Property(def, () => current().Style, () => StyleCatalog.Inherited(_host.Working, current()),
                (v, merge) => _host.SetProperty(def.Key, v, def.Label, merge), Guess(def, kind)));
    }

    private VariableSizedWrapGrid Actions()
    {
        var row = new VariableSizedWrapGrid { Orientation = Orientation.Horizontal, ItemHeight = 40, ItemWidth = 104, Margin = new Thickness(0, 0, 0, 2) };
        Button Action(string icon, string text, string tip, Action run)
        {
            var content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
            content.Children.Add(new LineIcon { Kind = icon, Width = 14, Height = 14 });
            content.Children.Add(Parts.Text(text, "FaLabelText", 12, "FaInkBrush"));
            var button = new Button { Style = Parts.Style("FaRaisedButton"), Content = content, MinHeight = 30, Height = 30, Padding = new Thickness(9, 0, 10, 0), CornerRadius = new CornerRadius(7), FontWeight = Microsoft.UI.Text.FontWeights.Normal, Margin = new Thickness(0, 0, 4, 4), HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Left };
            AutomationProperties.SetName(button, text);
            ToolTipService.SetToolTip(button, tip);
            button.Click += (_, _) => run();
            return button;
        }
        var paste = Action("brush", "Colar", "Cola a formatação copiada nos widgets escolhidos (Ctrl Shift V)", _host.PasteStyle);
        row.Children.Add(Action("copy", "Copiar", "Copia a formatação deste widget (Ctrl Shift C)", _host.CopyStyle));
        row.Children.Add(paste);
        row.Children.Add(Action("refresh", "Redefinir", "Tira a formatação própria: o widget volta a herdar do dashboard", _host.ResetStyle));
        row.Children.Add(Action("undo", "Original", "Volta o widget ao lugar, tamanho e aparência do padrão do FinanceApp", _host.RestoreWidgets));
        _refreshers.Add(() => paste.IsEnabled = _host.HasCopiedStyle);
        paste.IsEnabled = _host.HasCopiedStyle;
        return row;
    }

    private UIElement Position(WidgetKind kind, Func<WidgetPlacement> current)
    {
        var grid = new Grid { ColumnSpacing = 10, RowSpacing = 6 };
        var labels = new[] { "Coluna", "Linha", "Largura", "Altura" };
        var boxes = new NumberBox[4];
        for (var i = 0; i < 4; i++)
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition());
            var label = Parts.Text(labels[i], "FaLabelText", 11.5, "FaMutedBrush");
            SetColumn(label, i);
            grid.Children.Add(label);
            var box = boxes[i] = new NumberBox
            {
                Minimum = i < 2 ? 0 : 1, Maximum = i == 0 ? StudioGrid.Columns - 1 : i == 2 ? StudioGrid.Columns : 999, SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Hidden,
                MinHeight = 36, Height = 38, FontSize = 13.5, Padding = new Thickness(10, 7, 8, 7), MinWidth = 0,
                BorderBrush = Parts.Brush("FaEdgeBrush"), BorderThickness = new Thickness(1), Background = Parts.Brush("FaBgBrush"), CornerRadius = new CornerRadius(8)
            };
            AutomationProperties.SetName(box, new[] { "Coluna", "Linha", "Largura em colunas", "Altura em unidades" }[i]);
            SetColumn(box, i);
            SetRow(box, 1);
            grid.RowDefinitions.Clear();
            grid.Children.Add(box);
        }
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var note = Parts.Text("", "FaLabelText", 11.5);
        note.TextWrapping = TextWrapping.Wrap;
        void Paint()
        {
            var w = current();
            boxes[0].Value = w.X; boxes[1].Value = w.Y; boxes[2].Value = w.W; boxes[3].Value = w.H;
            note.Text = $"Mínimo {kind.MinW} × {kind.MinH}" + (w.AutoHeight ? " · altura acompanha o conteúdo" : "") + " · 1 coluna = 1/48 da largura, 1 unidade = 8 px";
        }
        foreach (var box in boxes)
            box.ValueChanged += (_, e) =>
            {
                if (_painting || double.IsNaN(e.NewValue)) return;
                var w = current();
                int x = (int)boxes[0].Value, y = (int)boxes[1].Value, width = Math.Max(kind.MinW, (int)boxes[2].Value), height = Math.Max(kind.MinH, (int)boxes[3].Value);
                width = Math.Min(width, StudioGrid.Columns);
                x = Math.Clamp(x, 0, StudioGrid.Columns - width);
                if ((x, y, width, height) == (w.X, w.Y, w.W, w.H)) return;
                _host.Update(w with { X = x, Y = y, W = width, H = height, AutoHeight = w.AutoHeight && height == w.H }, "Posição e tamanho");
            };
        Paint();
        _refreshers.Add(Paint);
        return Parts.Stack(10, grid, note);
    }

    /// <summary>Where the widget's data comes from, and whether it follows the screen's filters.</summary>
    private void Data(WidgetKind kind, Func<WidgetPlacement> current)
    {
        if (kind.Source is null) return;
        var panel = Group("Dados", null);
        var source = Parts.Text($"Dados de {Screens.Name(kind.Source)}, com os mesmos cálculos da tela. Mudar a aparência não faz nenhuma nova consulta.", "FaLabelText", 12);
        source.TextWrapping = TextWrapping.Wrap;
        panel.Children.Add(source);
        if (!_host.IsInstance(current().Id))
        {
            var note = Parts.Text("Este é o card original da tela: segue os filtros da tela. Duplique (Ctrl D) ou adicione outro pela biblioteca para ter filtros próprios.", "FaLabelText", 12);
            note.TextWrapping = TextWrapping.Wrap;
            panel.Children.Add(note);
            return;
        }
        panel.Children.Add(Row("Filtros", Chips([new("global", "Da tela"), new("local", "Próprios")],
            () => WidgetInstances.IsLocal(current()) ? "local" : "global", v => _host.SetScope(v == "local")), null));
        var help = Parts.Text("Com filtros próprios, a barra de filtros aparece no topo do widget e a escolha é salva com o layout.", "FaLabelText", 11.5);
        help.TextWrapping = TextWrapping.Wrap;
        panel.Children.Add(help);
    }

    private void Presets(WidgetKind kind, Func<WidgetPlacement> current)
    {
        var panel = Group("Estilos", "Presets reutilizáveis; os valores próprios do widget continuam valendo por cima");
        void Preset(string key, string label, IReadOnlyDictionary<string, StyleSet> sets)
        {
            var options = new List<Option> { new("", "Nenhum") };
            options.AddRange(sets.Select(x => new Option(x.Key, x.Value.Name)));
            panel.Children.Add(Row(label, Combo(options, () => current().Style.GetValueOrDefault(key) ?? "", v => _host.SetProperty(key, string.IsNullOrEmpty(v) ? null : v, label)), null));
        }
        if (kind.Id != "text.divider") Preset(StyleCatalog.CardPreset, "Cartão", StyleCatalog.CardPresets);
        if (kind.Shape != WidgetShape.Text || kind.Id == "text.title") Preset(StyleCatalog.TypePreset, "Tipografia", StyleCatalog.TypePresets);
        if (kind.IsChart) Preset(StyleCatalog.ChartPreset, "Gráfico", StyleCatalog.ChartPresets);
    }

    private void Typography(WidgetKind kind, Func<WidgetPlacement> current)
    {
        if (kind.Id == "text.divider") return;
        var roles = PropertySchema.Roles(kind.Shape);
        if (roles.All(r => r.Value != _role)) _role = roles[0].Value;
        var panel = Group(PropertySchema.Typography, "Escolha o texto e ajuste família, tamanho, peso, cor e alinhamento");
        if (roles.Count > 1)
            panel.Children.Add(Chips(roles, () => _role, v => { _role = v ?? roles[0].Value; _structure = ""; Refresh(); }, wrap: true));
        Fill(panel, PropertySchema.TextRole(_role), current, kind);
    }

    /// <summary>A starting value for sliders whose design value isn't a single number, close to what the screen draws.</summary>
    private static double? Guess(PropertyDef def, WidgetKind kind) => def.Key switch
    {
        "card.padding" => 20, "card.spacing" => 11, "card.border.width" => 1, "card.radius" => 24,
        "type.title.size" => kind.Shape == WidgetShape.Kpi ? 11 : kind.Id == "text.title" ? 26 : 21,
        "type.value.size" => 30, "type.secondary.size" => 13, "type.subtitle.size" => 12.5, "type.legend.size" => 12.5,
        "type.axis.size" => 11, "type.labels.size" => 11, "type.header.size" => 10.5, "type.aux.size" => 12.5,
        _ => null
    };

    // ───────────────────────── groups and rows ─────────────────────────

    private StackPanel Group(string name, string? help)
    {
        var body = new StackPanel { Spacing = 18, Padding = new Thickness(0, 6, 0, 14) };
        if (help is not null)
        {
            var text = Parts.Text(help, "FaLabelText", 11.5);
            text.TextWrapping = TextWrapping.Wrap;
            body.Children.Add(text);
        }
        var chevron = new LineIcon { Kind = "chevron-down", Width = 14, Height = 14, RenderTransformOrigin = new Windows.Foundation.Point(.5, .5), RenderTransform = new RotateTransform() };
        var title = Parts.Text(name, "FaLabelText", 13.5, "FaInkBrush");
        title.FontWeight = Microsoft.UI.Text.FontWeights.SemiBold;
        var head = new Grid();
        head.ColumnDefinitions.Add(new ColumnDefinition());
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        head.Children.Add(title);
        SetColumn(chevron, 1);
        head.Children.Add(chevron);
        var toggle = new Button
        {
            Style = Parts.Style("FaButtonBase"), Background = Parts.Brush("FaTransparentBrush"), Content = head, HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch, Padding = new Thickness(0, 10, 2, 10), MinHeight = 0, CornerRadius = new CornerRadius(6)
        };
        AutomationProperties.SetName(toggle, name);
        void Show(bool open, bool animate)
        {
            body.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
            ((RotateTransform)chevron.RenderTransform).Angle = open ? 0 : -90;
            AutomationProperties.SetItemStatus(toggle, open ? "Aberto" : "Fechado");
            if (open && animate && Motion.AnimationsEnabled) Motion.EnterFromBelow(body, 6, MotionTokens.Short);
        }
        toggle.Click += (_, _) =>
        {
            var open = body.Visibility == Visibility.Collapsed;
            if (open) Collapsed.Remove(name); else Collapsed.Add(name);
            Show(open, animate: true);
        };
        Show(!Collapsed.Contains(name), animate: false);
        var section = Parts.Stack(0, toggle, body);
        if (_content.Children.Count > 0)
            _content.Children.Add(new Border { Height = 1, Background = Parts.Brush("FaLineBrush"), Margin = new Thickness(0, 4, 0, 4) });
        _content.Children.Add(section);
        return body;
    }

    /// <summary>One property: label, reset to the inherited value, and its editor.</summary>
    private UIElement Property(PropertyDef def, Func<IReadOnlyDictionary<string, string>> own, Func<IReadOnlyDictionary<string, string>> inherited,
        Action<string?, string?> set, double? guess = null)
    {
        string? Value() => own().GetValueOrDefault(def.Key) ?? inherited().GetValueOrDefault(def.Key);
        var reset = new Button
        {
            Style = Parts.Style("FaChipButton"), Content = new LineIcon { Kind = "refresh", Width = 12, Height = 12 }, Padding = new Thickness(4), MinHeight = 0, MinWidth = 0,
            VerticalAlignment = VerticalAlignment.Center
        };
        AutomationProperties.SetName(reset, $"Redefinir {def.Label}");
        ToolTipService.SetToolTip(reset, "Voltar ao valor herdado");
        reset.Click += (_, _) => set(null, null);
        _refreshers.Add(() => reset.Visibility = own().ContainsKey(def.Key) ? Visibility.Visible : Visibility.Collapsed);
        reset.Visibility = own().ContainsKey(def.Key) ? Visibility.Visible : Visibility.Collapsed;

        FrameworkElement editor = def.Editor switch
        {
            EditorKind.Slider => Slider(def, Value, set, guess),
            EditorKind.Toggle => Toggle(def, Value, v => set(v, null)),
            EditorKind.Choice when def.Options.Count <= 3 => Chips(def.Options, () => Value() ?? def.Default, v => set(v, null)),
            EditorKind.Choice or EditorKind.Font when def.Default.Length == 0 =>
                Combo([new Option("", "Como no design"), .. def.Options], () => Value() ?? "", v => set(string.IsNullOrEmpty(v) ? null : v, null)),
            EditorKind.Choice or EditorKind.Font => Combo(def.Options, () => Value() ?? def.Default, v => set(v, null)),
            EditorKind.Color => Color(def, Value, v => set(v, null)),
            _ => Text(def, Value, v => set(v, null)),
        };
        AutomationProperties.SetName(editor, def.Label);
        var row = Row(def.Label, editor, reset, inline: def.Editor == EditorKind.Toggle);
        if (def.Help is { } help) ToolTipService.SetToolTip(row, help);
        return row;
    }

    private static FrameworkElement Row(string label, FrameworkElement editor, UIElement? trailing, bool inline = false)
    {
        var text = Parts.Text(label, "FaLabelText", 12.5);
        text.VerticalAlignment = VerticalAlignment.Center;
        text.TextTrimming = TextTrimming.CharacterEllipsis;
        var head = new Grid { ColumnSpacing = 6 };
        head.ColumnDefinitions.Add(new ColumnDefinition());
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        head.Children.Add(text);
        if (trailing is not null) { SetColumn((FrameworkElement)trailing, 1); head.Children.Add(trailing); }
        if (inline)
        {
            SetColumn(editor, 2);
            head.Children.Add(editor);
            return head;
        }
        return Parts.Stack(8, head, editor);
    }

    // ───────────────────────── editors ─────────────────────────

    private FrameworkElement Slider(PropertyDef def, Func<string?> value, Action<string?, string?> set, double? guess = null)
    {
        var slider = new Slider { Minimum = def.Min, Maximum = def.Max, StepFrequency = def.Step, SmallChange = def.Step, LargeChange = def.Step * 5, IsThumbToolTipEnabled = false };
        var readout = Parts.Text("", "FaLabelText", 12, "FaInkBrush");
        readout.Width = 54;
        readout.TextAlignment = TextAlignment.Right;
        readout.VerticalAlignment = VerticalAlignment.Center;
        var merge = $"slider:{def.Key}:{Guid.NewGuid():N}";
        void Paint()
        {
            var v = StyleApplier.Parse(value()) ?? StyleApplier.Parse(def.Default) ?? guess;
            slider.Value = v ?? (def.Min + def.Max) / 2;
            readout.Text = v is null ? "Design" : Format(slider.Value) + (def.Unit.Length > 0 ? $" {def.Unit}" : "");
        }
        slider.ValueChanged += (_, e) =>
        {
            if (_painting) return;
            readout.Text = Format(e.NewValue) + (def.Unit.Length > 0 ? $" {def.Unit}" : "");
            set(Format(e.NewValue), merge);
        };
        Paint();
        _refreshers.Add(Paint);
        var grid = new Grid { ColumnSpacing = 8 };
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.Children.Add(slider);
        SetColumn(readout, 1);
        grid.Children.Add(readout);
        AutomationProperties.SetName(slider, def.Label);
        return grid;
    }

    private FrameworkElement Toggle(PropertyDef def, Func<string?> value, Action<string?> set)
    {
        var toggle = new ToggleSwitch { OnContent = "", OffContent = "", MinWidth = 0, Margin = new Thickness(0, -4, -8, -4) };
        void Paint() => toggle.IsOn = (value() ?? def.Default) == "true";
        toggle.Toggled += (_, _) => { if (!_painting) set(toggle.IsOn ? "true" : "false"); };
        Paint();
        _refreshers.Add(Paint);
        return toggle;
    }

    private FrameworkElement Chips(IReadOnlyList<Option> options, Func<string?> value, Action<string?> set, bool wrap = false)
    {
        Panel panel = wrap
            ? new VariableSizedWrapGrid { Orientation = Orientation.Horizontal, ItemHeight = 38, ItemWidth = 104 }
            : new Grid { ColumnSpacing = 8 };
        var buttons = new List<(Button Button, string Value)>();
        for (var i = 0; i < options.Count; i++)
        {
            var option = options[i];
            var button = new Button
            {
                Style = Parts.Style("FaChipButton"), Content = option.Label, HorizontalAlignment = HorizontalAlignment.Stretch, MinHeight = 32, Margin = wrap ? new Thickness(0, 0, 6, 6) : new Thickness(0),
                CornerRadius = new CornerRadius(6), BorderThickness = new Thickness(1), BorderBrush = Parts.Brush("FaEdgeBrush")
            };
            AutomationProperties.SetName(button, option.Label);
            button.Click += (_, _) => { if (!_painting) set(option.Value); };
            if (panel is Grid g) { g.ColumnDefinitions.Add(new ColumnDefinition()); SetColumn(button, i); }
            panel.Children.Add(button);
            buttons.Add((button, option.Value));
        }
        void Paint()
        {
            var current = value();
            foreach (var (button, v) in buttons)
            {
                var on = v == current;
                button.Background = Parts.Brush(on ? "FaRaisedBrush" : "FaTransparentBrush");
                button.Foreground = Parts.Brush(on ? "FaInkBrush" : "FaMutedBrush");
                button.BorderBrush = Parts.Brush(on ? "FaPinkBrush" : "FaLineBrush");
                AutomationProperties.SetItemStatus(button, on ? "Selecionado" : "");
            }
        }
        Paint();
        _refreshers.Add(Paint);
        return panel;
    }

    private FrameworkElement Combo(IReadOnlyList<Option> options, Func<string?> value, Action<string?> set)
    {
        var combo = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch, MinHeight = 32, FontSize = 13 };
        foreach (var option in options) combo.Items.Add(new ComboBoxItem { Content = option.Label, Tag = option.Value });
        void Paint() => combo.SelectedItem = combo.Items.OfType<ComboBoxItem>().FirstOrDefault(x => (string)x.Tag == (value() ?? ""));
        combo.SelectionChanged += (_, _) => { if (!_painting && combo.SelectedItem is ComboBoxItem { Tag: string v }) set(v); };
        Paint();
        _refreshers.Add(Paint);
        return combo;
    }

    private FrameworkElement Color(PropertyDef def, Func<string?> value, Action<string?> set)
    {
        var swatches = new VariableSizedWrapGrid { Orientation = Orientation.Horizontal, ItemWidth = 26, ItemHeight = 26, MaximumRowsOrColumns = 8 };
        var buttons = new List<(Border Ring, string Value)>();
        foreach (var color in Swatches)
        {
            var fill = Colors.Brush(color) ?? Parts.Brush("FaTransparentBrush");
            var chip = new Border { Width = 16, Height = 16, CornerRadius = new CornerRadius(4), Background = fill, BorderBrush = Parts.Brush("FaEdgeBrush"), BorderThickness = new Thickness(1) };
            if (color == "#00000000") chip.Child = new Microsoft.UI.Xaml.Shapes.Line { X1 = 2, Y1 = 12, X2 = 12, Y2 = 2, Stroke = Parts.Brush("FaSoftBrush"), StrokeThickness = 1.2 };
            var ring = new Border { CornerRadius = new CornerRadius(6), BorderThickness = new Thickness(1.5), Padding = new Thickness(2), Child = chip };
            var button = new Button { Style = Parts.Style("FaButtonBase"), Background = Parts.Brush("FaTransparentBrush"), Padding = new Thickness(0), MinHeight = 0, MinWidth = 0, Content = ring };
            var name = color.StartsWith("token:", StringComparison.Ordinal) ? color[6..].Replace("Fa", "").Replace("Brush", "") : color == "#00000000" ? "Transparente" : color;
            AutomationProperties.SetName(button, $"Cor {name}");
            ToolTipService.SetToolTip(button, name);
            button.Click += (_, _) => { if (!_painting) set(color); };
            swatches.Children.Add(button);
            buttons.Add((ring, color));
        }
        var hex = new TextBox { PlaceholderText = "#RRGGBB", FontSize = 12.5, Padding = new Thickness(10, 11, 8, 9), Width = 108 };
        AutomationProperties.SetName(hex, $"{def.Label} em hexadecimal");
        var preview = new Border { Width = 22, Height = 22, CornerRadius = new CornerRadius(5), BorderBrush = Parts.Brush("FaEdgeBrush"), BorderThickness = new Thickness(1), VerticalAlignment = VerticalAlignment.Center };
        void Commit()
        {
            if (_painting) return;
            var text = hex.Text.Trim();
            if (text.Length == 0) { set(null); return; }
            if (!text.StartsWith('#')) text = "#" + text;
            if (Colors.Parse(text) is not null) set(text.ToUpperInvariant());
        }
        hex.LostFocus += (_, _) => Commit();
        hex.KeyDown += (_, e) => { if (e.Key == Windows.System.VirtualKey.Enter) { Commit(); e.Handled = true; } };
        void Paint()
        {
            var current = value();
            foreach (var (ring, v) in buttons) ring.BorderBrush = Parts.Brush(v == current ? "FaPinkBrush" : "FaTransparentBrush");
            preview.Background = Colors.Brush(current) ?? Parts.Brush("FaTransparentBrush");
            if (hex.FocusState == FocusState.Unfocused)
                hex.Text = current is null ? "" : current.StartsWith("token:", StringComparison.Ordinal) ? (Colors.Parse(current) is { } c ? Colors.Hex(c) : "") : current;
        }
        Paint();
        _refreshers.Add(Paint);
        var line = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        line.Children.Add(preview);
        line.Children.Add(hex);
        return Parts.Stack(6, swatches, line);
    }

    private FrameworkElement Text(PropertyDef def, Func<string?> value, Action<string?> set)
    {
        var box = new TextBox
        {
            MinHeight = 32, FontSize = 13, Padding = new Thickness(10, 6, 8, 6), PlaceholderText = def.Help ?? "",
            AcceptsReturn = def.Key == WidgetBodiesKeys.Content, TextWrapping = def.Key == WidgetBodiesKeys.Content ? TextWrapping.Wrap : TextWrapping.NoWrap
        };
        void Commit() { if (!_painting) set(box.Text.Length == 0 ? null : box.Text); }
        box.LostFocus += (_, _) => Commit();
        box.KeyDown += (_, e) => { if (e.Key == Windows.System.VirtualKey.Enter && !box.AcceptsReturn) { Commit(); e.Handled = true; } };
        void Paint() { if (box.FocusState == FocusState.Unfocused) box.Text = value() ?? ""; }
        Paint();
        _refreshers.Add(Paint);
        return box;
    }

#if DEBUG
    public void ProbeRole(string role) { _role = role; _structure = ""; Refresh(); }
#endif

    private static string Format(double value) => Math.Round(value, 2).ToString("0.##", CultureInfo.InvariantCulture);

    // ───────────────────────── sticky ─────────────────────────

    private const double MinPanel = 260;

    private ScrollViewer? _page;

    /// <summary>Keeps the panel in view while the page scrolls, inside the area of the widgets. It is never taller than what is visible of that area.</summary>
    public void Follow(FrameworkElement area)
    {
        if (area.XamlRoot is null || RenderTransform is not TranslateTransform move || Page(area) is not { } page) return;
        // The visible part of the workspace: from its top (or the top of the page, once scrolled) to its end or the window's.
        var top = area.TransformToVisual(page).TransformPoint(default).Y;
        var hidden = Math.Clamp(-top, 0, area.ActualHeight);
        MaxHeight = Math.Max(MinPanel, Math.Min(page.ActualHeight - Math.Max(0, top) - ShellLayout.SideMargin(page.ActualWidth) / 2, area.ActualHeight - hidden));
        move.Y = Math.Min(hidden, Math.Max(0, area.ActualHeight - MaxHeight));
    }

    public ScrollViewer? Page(FrameworkElement area) => _page ??= Ancestor<ScrollViewer>(area);

    private static T? Ancestor<T>(DependencyObject start) where T : class
    {
        for (var at = VisualTreeHelper.GetParent(start); at is not null; at = VisualTreeHelper.GetParent(at))
            if (at is T found) return found;
        return null;
    }
}
