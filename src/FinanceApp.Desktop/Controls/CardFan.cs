using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;

namespace FinanceApp.Desktop.Controls;

/// <summary>One card of the fan. <paramref name="Surface"/> is a variant of <see cref="AccountCard"/>.</summary>
public sealed record FanCard(Guid Id, string Name, string Balance, string Type, string Meta, string Surface,
    ImageSource? Logo, ImageSource? Image, bool IsActive, FlyoutBase Menu);

/// <summary>
/// Accounts as overlapping cards. The first one lies on top at the left, whole; each next one lies under the previous
/// and a little lower, and shows only its right end, with name and balance. Choosing a card brings it to the first place.
/// </summary>
public sealed partial class CardFan : UserControl
{
    private const double MinStep = 108, MaxDescent = 6, TotalDescent = 20, ShadowReach = 26;

    private readonly Canvas _canvas = new() { HorizontalAlignment = HorizontalAlignment.Left };
    private readonly ScrollViewer _scroller;
    private readonly List<Item> _items = [];
    private Guid? _selected;

    private sealed record Item(FanCard Card, Button Button, Grid Content, TextBlock Name, UIElement Label, TextBlock Balance, UIElement Details, Border Shade);

    public CardFan()
    {
        _scroller = new ScrollViewer
        {
            Content = _canvas, HorizontalScrollMode = ScrollMode.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollMode = ScrollMode.Disabled, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled
        };
        Content = _scroller;
        SizeChanged += (_, _) => Arrange(animate: false);
    }

    /// <summary>A card was activated: the page decides what that selects.</summary>
    public event Action<Guid>? CardInvoked;

    public void Show(IReadOnlyList<FanCard> cards, Guid? selected)
    {
        _selected = selected;
        _items.Clear();
        _canvas.Children.Clear();
        foreach (var card in cards)
        {
            var item = Build(card);
            _items.Add(item);
            _canvas.Children.Add(item.Button);
        }
        Arrange(animate: false);
    }

    public void Select(Guid? selected)
    {
        if (_selected == selected) return;
        _selected = selected;
        Arrange(animate: true);
        if (selected is not null) _scroller.ChangeView(0, null, null, disableAnimation: !Motion.AnimationsEnabled);
    }

    private static Brush R(string key) => (Brush)Application.Current.Resources[key];

    private static TextBlock Text(string text, string brush, double size, string font = "FaFontText") => new()
    {
        Text = text, FontSize = size, Foreground = R(brush), FontFamily = (FontFamily)Application.Current.Resources[font], TextTrimming = TextTrimming.CharacterEllipsis
    };

    private Item Build(FanCard card)
    {
        var onPaper = card.Surface == "paper" && card.Image is null;
        var (ink, muted) = onPaper ? ("FaOnPaperBrush", "FaOnPaperMutedBrush") : ("FaInkBrush", "FaMutedBrush");

        var name = Text(card.Name, ink, 15);
        name.FontWeight = Microsoft.UI.Text.FontWeights.SemiBold;
        name.MaxLines = 2;
        var head = new StackPanel { Spacing = 8 };
        if (card.Logo is not null)
            head.Children.Add(new Image { Source = card.Logo, Height = 22, Stretch = Stretch.Uniform, HorizontalAlignment = HorizontalAlignment.Left });
        head.Children.Add(name);

        var label = Text(card.IsActive ? "SALDO" : "INATIVA", muted, 11, "FaFontMono");
        var balance = Text(card.Balance, ink, 24, "FaFontDisplay");
        balance.FontWeight = Microsoft.UI.Text.FontWeights.SemiBold;
        var details = new Grid { Margin = new Thickness(0, 6, 0, 0), ColumnSpacing = 8 };
        details.ColumnDefinitions.Add(new ColumnDefinition());
        details.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        details.Children.Add(Text(card.Type, muted, 13));
        var meta = Text(card.Meta, muted, 12, "FaFontMono");
        Grid.SetColumn(meta, 1);
        details.Children.Add(meta);
        var foot = new StackPanel { VerticalAlignment = VerticalAlignment.Bottom };
        foreach (var line in new UIElement[] { label, balance, details }) foot.Children.Add(line);

        var content = new Grid();
        if (card.Image is not null)
            content.Children.Add(new Border { Background = new SolidColorBrush(Microsoft.UI.ColorHelper.FromArgb(0x99, 0x0C, 0x0D, 0x11)), CornerRadius = new CornerRadius(11), Tag = "scrim" });
        var texts = new Grid();
        texts.Children.Add(head);
        texts.Children.Add(foot);
        content.Children.Add(texts);
        // Shadow that the card on top casts on this one.
        var shade = new Border { CornerRadius = new CornerRadius(11, 0, 0, 11), HorizontalAlignment = HorizontalAlignment.Left, IsHitTestVisible = false };
        content.Children.Add(shade);

        var (surface, edge) = AccountCard.Look(card.Surface);
        var button = new Button
        {
            Style = (Style)Application.Current.Resources["FaButtonBase"], Tag = card.Id, Content = content,
            Background = card.Image is null ? surface : new ImageBrush { ImageSource = card.Image, Stretch = Stretch.UniformToFill },
            BorderBrush = edge, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(12), Padding = new Thickness(0),
            HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Stretch,
            FocusVisualMargin = new Thickness(1), ContextFlyout = card.Menu
        };
        AutomationProperties.SetName(button, $"{card.Name}, {card.Type}, saldo {card.Balance}{(card.IsActive ? "" : ", inativa")}");
        ToolTipService.SetToolTip(button, $"{card.Name} · {card.Balance}");
        button.Click += (_, _) => CardInvoked?.Invoke(card.Id);
        return new Item(card, button, texts, name, label, balance, details, shade);
    }

    /// <summary>Even under the card on top, so that nothing shows through its round corners, then fading out.</summary>
    /// <param name="covered">Share of the width that lies under the card on top.</param>
    private static LinearGradientBrush Shadow(double covered) => new()
    {
        StartPoint = new Windows.Foundation.Point(0, 0), EndPoint = new Windows.Foundation.Point(1, 0),
        GradientStops =
        {
            new GradientStop { Color = Microsoft.UI.ColorHelper.FromArgb(0x8C, 0, 0, 0), Offset = covered },
            new GradientStop { Color = Microsoft.UI.ColorHelper.FromArgb(0, 0, 0, 0), Offset = 1 }
        }
    };

    private void Arrange(bool animate)
    {
        double width = ActualWidth, height = ActualHeight;
        if (width <= 0 || height <= 0 || _items.Count == 0) return;
        var before = animate ? MicroFx.CapturePositions(_canvas) : [];

        // The whole card gives up some width before the others need a scroll bar.
        var card = Math.Clamp(Math.Min(width * .42, width - (_items.Count - 1) * MinStep), 236, 380);
        var step = _items.Count == 1 ? 0 : Math.Clamp((width - card) / (_items.Count - 1), MinStep, card * .74);
        _canvas.Width = card + step * (_items.Count - 1);
        _canvas.Height = Math.Max(0, height - (_canvas.Width > width + 1 ? 14 : 0)); // room for the scroll bar

        // Every card has the same size and lies a little lower than the one before: with a shared bottom line, the
        // straight edge of the card behind would square off the round corner of the one in front.
        var descent = _items.Count == 1 ? 0 : Math.Min(MaxDescent, TotalDescent / (_items.Count - 1));
        var tall = Math.Max(0, _canvas.Height - descent * (_items.Count - 1));
        var low = tall < 124;

        var place = 0;
        foreach (var item in _items.OrderBy(x => x.Card.Id == _selected ? 0 : 1))
        {
            var first = place == 0;
            var chosen = item.Card.Id == _selected;
            item.Button.Width = card;
            item.Button.Height = tall;
            item.Button.TabIndex = place;
            Canvas.SetLeft(item.Button, place * step);
            Canvas.SetTop(item.Button, place * descent);
            Canvas.SetZIndex(item.Button, _items.Count - place);
            // Only the end of a card that lies under another is visible: its text starts there.
            item.Content.Margin = new Thickness(first ? 16 : card - step + 13, first ? 14 : 12, first ? 16 : 6, 13);
            item.Shade.Visibility = first ? Visibility.Collapsed : Visibility.Visible;
            if (!first)
            {
                item.Shade.Width = card - step + ShadowReach;
                item.Shade.Background = Shadow((card - step) / (card - step + ShadowReach));
            }
            item.Name.FontSize = first ? 16 : 14;
            item.Name.TextWrapping = first || low ? TextWrapping.NoWrap : TextWrapping.WrapWholeWords;
            // The big figure says what it is; a low card has no room for the label too.
            item.Label.Visibility = first && item.Card.IsActive && low ? Visibility.Collapsed : Visibility.Visible;
            item.Balance.FontSize = first ? 24 : 14;
            item.Details.Visibility = first && (item.Card.IsActive || !low) ? Visibility.Visible : Visibility.Collapsed;
            item.Button.BorderBrush = chosen ? R("FaPinkBrush") : AccountCard.Look(item.Card.Surface).Edge;
            item.Button.BorderThickness = new Thickness(chosen ? 2 : 1);
            AutomationProperties.SetItemStatus(item.Button, chosen ? "Selecionado" : "");
            place++;
        }
        MicroFx.Flip(_canvas, before, enterNew: false);
    }
}
