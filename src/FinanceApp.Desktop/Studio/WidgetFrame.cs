using FinanceApp.Desktop.Controls;
using FinanceApp.Desktop.Controls.Analytics;
using FinanceApp.Desktop.Studio.Model;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;

namespace FinanceApp.Desktop.Studio;

/// <summary>
/// One widget on the canvas: its content and, while the dashboard is unlocked, the editing chrome on top of it
/// (outline, resize handles, name). The chrome takes the pointer, so nothing inside the widget reacts while editing.
/// </summary>
internal sealed partial class WidgetFrame : Grid
{
    private const double HandleSize = 9;

    private readonly Border _outline;
    private readonly Grid _chrome;
    private readonly Border _tag;
    private readonly TextBlock _tagText;
    private readonly List<Handle> _handles = [];
    private readonly Border _hiddenNote;
    private readonly Border _shadow = new() { IsHitTestVisible = false };
    private bool _editing, _selected, _hovered;

    public WidgetFrame(string id, WidgetKind kind, FrameworkElement content)
    {
        Id = id;
        Kind = kind;
        Body = content;
        Children.Add(_shadow);
        Children.Add(content);

        _outline = new Border { CornerRadius = new CornerRadius(22), BorderThickness = new Thickness(1.5), IsHitTestVisible = false };
        _tagText = new TextBlock { Style = Parts.Style("FaMicroText"), Foreground = Parts.Brush("FaBgBrush"), FontWeight = Microsoft.UI.Text.FontWeights.SemiBold };
        _tag = new Border
        {
            Background = Parts.Brush("FaPinkBrush"), CornerRadius = new CornerRadius(7), Padding = new Thickness(8, 2, 8, 3), Margin = new Thickness(14, -11, 0, 0),
            HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Child = _tagText, IsHitTestVisible = false, Visibility = Visibility.Collapsed
        };
        _hiddenNote = new Border
        {
            Background = Parts.Brush("FaSmokeBrush"), CornerRadius = new CornerRadius(22), IsHitTestVisible = false, Visibility = Visibility.Collapsed,
            Child = Parts.Stack(4, Parts.Text("OCULTO", "FaEyebrowText", 13, "FaInkBrush"), Parts.Text("Some quando o dashboard for travado", "FaLabelText", 12))
        };
        Surface = new MoveSurface();
        AutomationProperties.SetName(Surface, $"{kind.Name}: widget do dashboard");
        AutomationProperties.SetHelpText(Surface, "Setas movem, Shift e setas redimensionam, Delete oculta, Ctrl D duplica.");
        ToolTipService.SetToolTip(Surface, $"{kind.Name}\nArraste para mover · alças para redimensionar");
        _chrome = new Grid { Visibility = Visibility.Collapsed };
        _chrome.Children.Add(Surface);
        if (_hiddenNote.Child is StackPanel note)
        {
            note.HorizontalAlignment = HorizontalAlignment.Center;
            note.VerticalAlignment = VerticalAlignment.Center;
            foreach (var line in note.Children.OfType<TextBlock>()) line.HorizontalAlignment = HorizontalAlignment.Center;
        }
        _chrome.Children.Add(_hiddenNote);
        _chrome.Children.Add(_outline);
        foreach (var edges in new[]
                 {
                     ResizeEdges.Left | ResizeEdges.Top, ResizeEdges.Top, ResizeEdges.Right | ResizeEdges.Top, ResizeEdges.Right,
                     ResizeEdges.Right | ResizeEdges.Bottom, ResizeEdges.Bottom, ResizeEdges.Left | ResizeEdges.Bottom, ResizeEdges.Left
                 })
        {
            var handle = new Handle(edges, HandleSize);
            _handles.Add(handle);
            _chrome.Children.Add(handle);
        }
        _chrome.Children.Add(_tag);
        Children.Add(_chrome);

        Surface.PointerEntered += (_, _) => { _hovered = true; Paint(); };
        Surface.PointerExited += (_, _) => { _hovered = false; Paint(); };
        Paint();
    }

    public string Id { get; }

    public WidgetKind Kind { get; }

    public FrameworkElement Body { get; private set; }

    /// <summary>Takes the pointer to move the widget; the host listens to it.</summary>
    public MoveSurface Surface { get; }

    public IReadOnlyList<Handle> Handles => _handles;

    public void SetBody(FrameworkElement body)
    {
        if (ReferenceEquals(body, Body)) return;
        Children.Remove(Body);
        Body = body;
        Children.Insert(1, body);
    }

    /// <summary>Gives the content back, so a card of the screen can return in a new frame.</summary>
    public void Release() => Children.Remove(Body);

    /// <summary>Raised under the pointer while it is dragged.</summary>
    public void Lift(bool up)
    {
        StudioMotion.Shadow(_shadow, (float)_outline.CornerRadius.TopLeft, up);
        StudioMotion.ScaleTo(this, up ? 1.012f : 1f);
    }

    public bool Editing
    {
        get => _editing;
        set
        {
            _editing = value;
            _chrome.Visibility = value ? Visibility.Visible : Visibility.Collapsed;
            if (!value) { _selected = false; _hovered = false; }
            Paint();
        }
    }

    public bool Selected
    {
        get => _selected;
        set { _selected = value; Paint(); }
    }

    /// <summary>Shown greyed while editing, so it can be selected and shown again.</summary>
    public bool ShownHidden
    {
        set => _hiddenNote.Visibility = value ? Visibility.Visible : Visibility.Collapsed;
    }

    public void ShowTag(string? text)
    {
        _tagText.Text = text ?? Kind.Name;
        _tag.Visibility = _editing && (_selected || text is not null) ? Visibility.Visible : Visibility.Collapsed;
    }

    public void SetCornerRadius(CornerRadius radius) => _outline.CornerRadius = _hiddenNote.CornerRadius = radius;

    private readonly Border _ambient = new() { IsHitTestVisible = false };
    private (string? Shadow, double Elevation) _ambientLook;

    /// <summary>The card's own shadow and elevation, set by its properties; under the lift shadow of a drag.</summary>
    public void SetAmbient(string? shadow, double elevation)
    {
        if (_ambientLook == (shadow, elevation)) return;
        _ambientLook = (shadow, elevation);
        if (_ambient.Parent is null) Children.Insert(0, _ambient);
        var (blur, offset, opacity) = shadow switch { "soft" => (22f, 8f, .45f), "strong" => (36f, 16f, .8f), _ => (14f, 4f, elevation > 0 ? .35f : 0f) };
        StudioMotion.Ambient(_ambient, (float)_outline.CornerRadius.TopLeft, blur + (float)elevation * 2, offset + (float)elevation, opacity);
    }

    private void Paint()
    {
        _outline.BorderBrush = Parts.Brush(_selected ? "FaPinkBrush" : _hovered ? "FaSoftBrush" : "FaLineBrush");
        _outline.BorderThickness = new Thickness(_selected ? 1.5 : 1);
        _outline.Opacity = _selected || _hovered ? 1 : .9;
        foreach (var handle in _handles) handle.Visibility = _editing && _selected ? Visibility.Visible : Visibility.Collapsed;
        ShowTag(null);
        AutomationProperties.SetItemStatus(Surface, _selected ? "Selecionado" : "");
    }

    /// <summary>Square handle on a corner or the middle of an edge, with the matching resize cursor.</summary>
    internal sealed partial class Handle : Grid
    {
        public Handle(ResizeEdges edges, double size)
        {
            Edges = edges;
            Width = Height = size + 10;
            Background = Parts.Brush("FaTransparentBrush");
            HorizontalAlignment = edges.HasFlag(ResizeEdges.Left) ? HorizontalAlignment.Left : edges.HasFlag(ResizeEdges.Right) ? HorizontalAlignment.Right : HorizontalAlignment.Center;
            VerticalAlignment = edges.HasFlag(ResizeEdges.Top) ? VerticalAlignment.Top : edges.HasFlag(ResizeEdges.Bottom) ? VerticalAlignment.Bottom : VerticalAlignment.Center;
            Margin = new Thickness(-(size + 10) / 2);
            Children.Add(new Border
            {
                Width = size, Height = size, CornerRadius = new CornerRadius(2.5), Background = Parts.Brush("FaPinkBrush"),
                BorderBrush = Parts.Brush("FaBgBrush"), BorderThickness = new Thickness(1.5)
            });
            ProtectedCursor = InputSystemCursor.Create(edges switch
            {
                ResizeEdges.Left or ResizeEdges.Right => InputSystemCursorShape.SizeWestEast,
                ResizeEdges.Top or ResizeEdges.Bottom => InputSystemCursorShape.SizeNorthSouth,
                ResizeEdges.Left | ResizeEdges.Top or ResizeEdges.Right | ResizeEdges.Bottom => InputSystemCursorShape.SizeNorthwestSoutheast,
                _ => InputSystemCursorShape.SizeNortheastSouthwest
            });
            AutomationProperties.SetAccessibilityView(this, Microsoft.UI.Xaml.Automation.Peers.AccessibilityView.Raw);
        }

        public ResizeEdges Edges { get; }
    }

    /// <summary>The area that moves the widget, with the move cursor.</summary>
    internal sealed partial class MoveSurface : UserControl
    {
        public MoveSurface()
        {
            Content = new Grid { Background = Parts.Brush("FaTransparentBrush") };
            IsTabStop = true;
            UseSystemFocusVisuals = true;
            FocusVisualMargin = new Thickness(-3);
            ProtectedCursor = InputSystemCursor.Create(InputSystemCursorShape.SizeAll);
        }
    }
}
