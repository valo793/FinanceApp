using FinanceApp.Desktop.Controls.Analytics;
using FinanceApp.Desktop.Studio.Model;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace FinanceApp.Desktop.Studio;

/// <summary>Bodies of widgets that aren't one of the screen's own cards.</summary>
internal static class WidgetBodies
{
    public const string TextKey = "text.content";

    public static FrameworkElement Create(WidgetPlacement widget, WidgetKind kind, StudioHost host) => kind.Id switch
    {
        "text.title" => new TextWidget(widget, TextWidget.Role.Title),
        "text.note" => new TextWidget(widget, TextWidget.Role.Note),
        "text.divider" => new TextWidget(widget, TextWidget.Role.Divider),
        _ => WidgetInstances.Create(widget, kind, host)
    };
}

/// <summary>Title, note or divider: organises the dashboard and has no data.</summary>
internal sealed partial class TextWidget : Grid
{
    public enum Role { Title, Note, Divider }

    public TextWidget(WidgetPlacement widget, Role role)
    {
        Kind = role;
        Text = Parts.Text("", role == Role.Title ? "FaSectionText" : "FaBodyText", role == Role.Title ? 26 : 15, "FaInkBrush");
        Text.TextWrapping = TextWrapping.Wrap;
        Text.VerticalAlignment = VerticalAlignment.Center;
        if (role == Role.Divider)
        {
            Children.Add(new Border { Height = 1, Background = Parts.Brush("FaLineBrush"), VerticalAlignment = VerticalAlignment.Center });
            MinHeight = 8;
        }
        else
        {
            Card = new Border
            {
                Padding = role == Role.Title ? new Thickness(4, 6, 4, 6) : new Thickness(20, 18, 20, 18), CornerRadius = new CornerRadius(22),
                Background = role == Role.Note ? Parts.Brush("FaSurfaceBrush") : Parts.Brush("FaTransparentBrush"), Child = Text
            };
            Children.Add(Card);
        }
        Show(widget);
    }

    public Role Kind { get; }

    public TextBlock Text { get; }

    public Border? Card { get; }

    public void Show(WidgetPlacement widget) => Show(widget.Style);

    public void Show(IReadOnlyDictionary<string, string> style) =>
        Text.Text = style.GetValueOrDefault(WidgetBodies.TextKey) ?? (Kind == Role.Title ? "Nova seção" : "Escreva uma nota no painel de propriedades.");
}
