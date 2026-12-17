using FinanceApp.Desktop.Controls;
using FinanceApp.Desktop.Controls.Analytics;
using FinanceApp.Desktop.Studio.Model;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;

namespace FinanceApp.Desktop.Studio;

/// <summary>
/// The widget library: every kind of widget by category, with a preview, what it shows, its recommended size and
/// where its data comes from. A card of this screen that left the layout comes back as itself; any other card is
/// added as a new widget that can have filters of its own.
/// </summary>
internal sealed partial class WidgetLibrary : Grid
{
    private const string All = "Todos", Here = "Desta tela", Elsewhere = "De outras telas";

    private readonly StudioHost _host;
    private readonly Action _close;
    private readonly StackPanel _categories = new() { Spacing = 2 };
    private readonly VariableSizedWrapGrid _cards = new() { Orientation = Orientation.Horizontal, ItemWidth = 232, ItemHeight = 222 };
    private readonly TextBlock _empty = Parts.Text("", "FaMutedText", 14);
    private string _category = Here;

    public WidgetLibrary(StudioHost host, Action close)
    {
        _host = host;
        _close = close;
        Width = 960;
        Height = 560;
        ColumnSpacing = 18;
        ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(196) });
        ColumnDefinitions.Add(new ColumnDefinition());
        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        RowDefinitions.Add(new RowDefinition());

        var intro = Parts.Text($"Comece pelos cards de {Screens.Name(host.Screen)}. Em “De outras telas” estão os cards das outras abas: eles só entram neste dashboard se você adicionar.", "FaLabelText", 12.5);
        intro.TextWrapping = TextWrapping.Wrap;
        var title = Parts.Stack(3, Parts.Text("DASHBOARD STUDIO", "FaEyebrowText", 11, "FaPinkBrush"), Parts.Text("Biblioteca de widgets", "FaSectionText", 22), intro);
        title.Margin = new Thickness(0, 0, 0, 12);
        SetColumnSpan(title, 2);
        Children.Add(title);

        var left = new ScrollViewer { Content = _categories, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        SetRow(left, 1);
        Children.Add(left);
        _empty.TextWrapping = TextWrapping.Wrap;
        _empty.Visibility = Visibility.Collapsed;
        var right = new ScrollViewer { Content = Parts.Stack(10, _empty, _cards), VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Padding = new Thickness(0, 0, 10, 0) };
        SetRow(right, 1);
        SetColumn(right, 1);
        Children.Add(right);
        AutomationProperties.SetName(this, "Biblioteca de widgets");
        Fill();
    }

    private static IEnumerable<WidgetKind> Kinds => WidgetCatalog.All;

    private void Fill()
    {
        _categories.Children.Clear();
        foreach (var category in new[] { Here, Elsewhere, All }.Concat(WidgetCatalog.Categories))
        {
            var count = Kinds.Count(k => Matches(k, category));
            var on = category == _category;
            var row = new Button
            {
                Style = Parts.Style("FaButtonBase"), HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch,
                Background = Parts.Brush(on ? "FaDarkBrush" : "FaTransparentBrush"), Padding = new Thickness(12, 7, 12, 7), MinHeight = 0, CornerRadius = new CornerRadius(10),
                Content = Parts.Columns(8, (1, Parts.Text(category, "FaLabelText", 13.5, on ? "FaSoftBrush" : "FaInkBrush")), (0, Parts.Text(count.ToString(), "FaLabelText", 12)))
            };
            AutomationProperties.SetName(row, $"{category}, {count} widgets");
            AutomationProperties.SetItemStatus(row, on ? "Selecionada" : "");
            var chosen = category;
            row.Click += (_, _) => { _category = chosen; Fill(); };
            _categories.Children.Add(row);
        }

        _cards.Children.Clear();
        var kinds = Kinds.Where(k => Matches(k, _category))
            .OrderBy(k => k.Source == _host.Screen ? 0 : k.Source is null ? 2 : 1).ThenBy(k => WidgetCatalog.Categories.ToList().IndexOf(k.Category)).ToList();
        _empty.Text = _category == WidgetCatalog.Riscos
            ? "Ainda não há widgets de risco: o FinanceApp não calcula volatilidade nem perdas máximas, e a biblioteca só oferece medidas que existem."
            : "Nenhum widget nesta categoria.";
        _empty.Visibility = kinds.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        foreach (var kind in kinds) _cards.Children.Add(Card(kind));
        if (Motion.AnimationsEnabled) Motion.Stagger(_cards.Children, 18, 6);
    }

    /// <summary>Cards of this screen and texts are "here"; cards of other tabs are "elsewhere".</summary>
    private bool Matches(WidgetKind kind, string category) => category switch
    {
        All => true,
        Here => kind.Source is null || kind.Source == _host.Screen,
        Elsewhere => kind.Source is not null && kind.Source != _host.Screen,
        _ => kind.Category == category
    };

    private FrameworkElement Card(WidgetKind kind)
    {
        var onLayout = _host.Working.Widgets.Any(w => w.Kind == kind.Id);
        var restores = kind.Source == _host.Screen && _host.Working.Find(kind.Id) is null && kind.Shape != WidgetShape.Text;
        var where = kind.Source is null ? "Sem dados · organiza o dashboard" : $"Dados de {Screens.Name(kind.Source)}";
        var name = Parts.Text(kind.Name, "FaBodyText", 14.5, "FaInkBrush");
        name.TextTrimming = TextTrimming.CharacterEllipsis;
        var description = Parts.Text(kind.Description, "FaLabelText", 12);
        description.TextWrapping = TextWrapping.Wrap;
        description.MaxLines = 2;
        description.TextTrimming = TextTrimming.CharacterEllipsis;
        description.Height = 34;
        var meta = Parts.Text($"{where} · {kind.DefaultW}×{kind.DefaultH}", "FaMicroText", 11, "FaMutedBrush");
        meta.TextTrimming = TextTrimming.CharacterEllipsis;
        var action = restores ? "Restaurar" : onLayout ? "Adicionar outro" : "Adicionar";
        var add = new Button
        {
            Content = action, Style = Parts.Style(restores ? "FaPrimaryButton" : "FaRaisedButton"), MinHeight = 28, Height = 28, Padding = new Thickness(12, 0, 12, 0),
            CornerRadius = new CornerRadius(9), FontSize = 12.5, HorizontalAlignment = HorizontalAlignment.Left
        };
        AutomationProperties.SetName(add, $"{action} {kind.Name}");
        ToolTipService.SetToolTip(add, restores ? "Volta o card original da tela ao layout" :
            kind.Source is null ? "Adiciona um elemento de texto" : "Adiciona um widget novo, que pode ter filtros próprios");
        add.Click += (_, _) => { _close(); _host.AddFromLibrary(kind); };
        var preview = new Grid();
        preview.Children.Add(Preview(kind));
        if (kind.Source is not null && kind.Source != _host.Screen)
            preview.Children.Add(new Border
            {
                Background = Parts.Brush("FaRaisedBrush"), CornerRadius = new CornerRadius(7), Padding = new Thickness(7, 2, 7, 3), Margin = new Thickness(6),
                HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top,
                Child = Parts.Text($"De {Screens.Name(kind.Source)}", "FaMicroText", 10.5, "FaInkBrush")
            });
        var stack = Parts.Stack(6, preview, name, description, meta, add);
        var card = new Border
        {
            Background = Parts.Brush("FaSurfaceBrush"), BorderBrush = Parts.Brush(restores ? "FaPinkBrush" : "FaLineBrush"), BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(14), Padding = new Thickness(12), Margin = new Thickness(0, 0, 10, 10), Child = stack
        };
        ToolTipService.SetToolTip(card, $"{kind.Name}\n{kind.Description}\nCategoria: {kind.Category}\nTamanho recomendado: {kind.DefaultW} colunas × {kind.DefaultH * StudioGrid.RowUnit} px; mínimo {kind.MinW}×{kind.MinH}");
        return card;
    }

    /// <summary>A small drawing of the widget's shape, in the theme's colours.</summary>
    private static FrameworkElement Preview(WidgetKind kind)
    {
        const double w = 206, h = 54;
        var canvas = new Canvas { Width = w, Height = h };
        Brush pink = Parts.Brush("FaPinkBrush"), violet = Parts.Brush("FaVioletBrush"), line = Parts.Brush("FaLineBrush"), ink = Parts.Brush("FaMutedBrush");
        void Bar(double x, double y, double width, double height, Brush brush, double radius = 2) =>
            Add(new Rectangle { Width = width, Height = height, Fill = brush, RadiusX = radius, RadiusY = radius }, x, y);
        void Add(FrameworkElement e, double x, double y) { Canvas.SetLeft(e, x); Canvas.SetTop(e, y); canvas.Children.Add(e); }
        switch (kind.Shape)
        {
            case WidgetShape.Kpi:
                Bar(8, 8, 56, 5, ink);
                Add(Parts.Text("R$ 104 mil", "FaSectionText", 20, "FaInkBrush"), 8, 16);
                Bar(8, 45, 90, 4, line);
                break;
            case WidgetShape.LineChart:
                foreach (var (brush, points) in new[] { (pink, new[] { 44.0, 40, 34, 30, 22, 16, 8 }), (violet, new[] { 46.0, 44, 40, 37, 33, 30, 26 }) })
                {
                    var poly = new Polyline { Stroke = brush, StrokeThickness = 2.4, StrokeLineJoin = PenLineJoin.Round };
                    for (var i = 0; i < points.Length; i++) poly.Points.Add(new Windows.Foundation.Point(8 + i * (w - 16) / (points.Length - 1), points[i]));
                    canvas.Children.Add(poly);
                }
                break;
            case WidgetShape.BarChart:
                var heights = new[] { 18.0, 26, 14, 32, 22, 38, 28, 44, 30 };
                for (var i = 0; i < heights.Length; i++) Bar(10 + i * 21, h - 4 - heights[i], 12, heights[i], i % 3 == 2 ? violet : pink);
                break;
            case WidgetShape.Summary:
                for (var i = 0; i < 4; i++) { Bar(8, 6 + i * 12, 80 - i * 8, 5, ink); Bar(w - 58, 6 + i * 12, 50, 5, i % 2 == 0 ? Parts.Brush("FaGreenBrush") : Parts.Brush("FaSoftBrush")); }
                break;
            case WidgetShape.Table:
                for (var i = 0; i < 4; i++)
                {
                    if (i % 2 == 0) Bar(4, 3 + i * 12.5, w - 8, 11, Parts.Brush("FaRaisedBrush"), 4);
                    Bar(12, 6 + i * 12.5, 60, 5, ink);
                    Bar(110, 6 + i * 12.5, 34, 5, i == 0 ? ink : Parts.Brush("FaGreenBrush"));
                    Bar(166, 6 + i * 12.5, 26, 5, line);
                }
                break;
            default:
                if (kind.Id == "text.divider") Bar(8, h / 2, w - 16, 1.5, line);
                else if (kind.Id == "text.title") Add(Parts.Text("Nova seção", "FaSectionText", 22, "FaInkBrush"), 8, 10);
                else for (var i = 0; i < 3; i++) Bar(8, 10 + i * 13, w - 30 - i * 40, 5, ink);
                break;
        }
        return new Border { Background = Parts.Brush("FaBgBrush"), CornerRadius = new CornerRadius(10), Padding = new Thickness(0, 4, 0, 4), Child = canvas };
    }
}
