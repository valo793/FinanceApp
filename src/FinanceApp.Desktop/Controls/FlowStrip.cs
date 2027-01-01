using System.Globalization;
using FinanceApp.Desktop.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace FinanceApp.Desktop.Controls;

/// <summary>
/// What came in and went out per day (or month), a pair of bars each. Every pair is a button that filters the entries.
/// Heights follow the square root of the amount, so that a day of small expenses still shows beside a salary; the
/// exact figures are in the tooltip.
/// </summary>
public sealed partial class FlowStrip : UserControl
{
    private static readonly CultureInfo PtBr = new("pt-BR");

    private readonly Grid _grid = new() { ColumnSpacing = 1 };
    private readonly List<(Border Income, Border Expenses, EntryFigures.Flow Flow)> _bars = [];

    public FlowStrip()
    {
        Content = _grid;
        SizeChanged += (_, _) => Size();
    }

    public event Action<EntryFigures.Flow>? SlotInvoked;

    private static Brush R(string key) => (Brush)Application.Current.Resources[key];

    /// <param name="flows">Consecutive days, or months.</param>
    /// <param name="selected">First day of the chosen slot.</param>
    /// <param name="money">Writes an amount, already hidden when values are.</param>
    public void Show(IReadOnlyList<EntryFigures.Flow> flows, DateOnly? selected, Func<decimal, string> money)
    {
        _grid.Children.Clear();
        _grid.ColumnDefinitions.Clear();
        _bars.Clear();
        var monthly = flows.Count > 0 && flows[0].From != flows[0].To;
        var every = Math.Max(1, (int)Math.Ceiling(flows.Count / 12d));
        for (var i = 0; i < flows.Count; i++)
        {
            var flow = flows[i];
            var income = Bar("FaGreenBrush");
            var expenses = Bar("FaPinkBrush");
            Grid.SetColumn(expenses, 1);
            var pair = new Grid { ColumnSpacing = 1, VerticalAlignment = VerticalAlignment.Bottom, HorizontalAlignment = HorizontalAlignment.Center };
            pair.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            pair.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            pair.Children.Add(income);
            pair.Children.Add(expenses);
            var labelled = monthly ? i % every == 0 : flow.From.Day == 1 || flow.From.Day % 5 == 0;
            var label = new TextBlock
            {
                Style = (Style)Application.Current.Resources["FaTickText"], FontSize = 11, HorizontalAlignment = HorizontalAlignment.Center,
                Text = !labelled ? "" : monthly ? flow.From.ToString("MMM", PtBr).TrimEnd('.') : flow.From.Day.ToString(PtBr)
            };
            // Wider than its slot: the canvas lets it overflow to both sides instead of cutting it.
            var labelBox = new Canvas { Height = 16, Width = 0, HorizontalAlignment = HorizontalAlignment.Center };
            label.SizeChanged += (_, e) => Canvas.SetLeft(label, -e.NewSize.Width / 2);
            labelBox.Children.Add(label);
            var axis = new Border { Height = 1, Background = R("FaEdgeSideBrush"), Margin = new Thickness(-1, 0, -1, 4) };

            var content = new Grid();
            content.RowDefinitions.Add(new RowDefinition());
            content.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            content.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            Grid.SetRow(axis, 1);
            Grid.SetRow(labelBox, 2);
            content.Children.Add(pair);
            content.Children.Add(axis);
            content.Children.Add(labelBox);

            var chosen = selected == flow.From;
            var button = new Button
            {
                Style = (Style)Application.Current.Resources["FaButtonBase"], Content = content, Background = R(chosen ? "FaDarkBrush" : "FaTransparentBrush"),
                MinWidth = 0, MinHeight = 0, Padding = new Thickness(0), CornerRadius = new CornerRadius(4), HorizontalAlignment = HorizontalAlignment.Stretch,
                VerticalAlignment = VerticalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Stretch,
                FocusVisualMargin = new Thickness(0)
            };
            var when = monthly ? flow.From.ToString("MMMM yyyy", PtBr) : flow.From.ToString("d 'de' MMMM", PtBr);
            var figures = $"entrou {money(flow.Income)}, saiu {money(flow.Expenses)}";
            AutomationProperties.SetName(button, $"{when}: {figures}");
            AutomationProperties.SetItemStatus(button, chosen ? "Selecionado" : "");
            ToolTipService.SetToolTip(button, $"{when}\nEntrou {money(flow.Income)}\nSaiu {money(flow.Expenses)}");
            button.Click += (_, _) => SlotInvoked?.Invoke(flow);
            _grid.ColumnDefinitions.Add(new ColumnDefinition());
            Grid.SetColumn(button, i);
            _grid.Children.Add(button);
            _bars.Add((income, expenses, flow));
        }
        Size();
    }

    private static Border Bar(string brush) => new() { Background = R(brush), CornerRadius = new CornerRadius(2, 2, 0, 0), VerticalAlignment = VerticalAlignment.Bottom };

    private void Size()
    {
        if (_bars.Count == 0 || ActualHeight <= 0) return;
        var room = Math.Max(0, ActualHeight - 23);
        var top = (double)_bars.Max(x => Math.Max(x.Flow.Income, x.Flow.Expenses));
        var width = Math.Clamp(ActualWidth / _bars.Count * .34, 2, 16);
        foreach (var (income, expenses, flow) in _bars)
        {
            income.Width = expenses.Width = width;
            income.Height = Height(flow.Income);
            expenses.Height = Height(flow.Expenses);
        }

        double Height(decimal amount) => amount <= 0 || top <= 0 ? 0 : Math.Max(2, Math.Sqrt((double)amount / top) * room);
    }
}
