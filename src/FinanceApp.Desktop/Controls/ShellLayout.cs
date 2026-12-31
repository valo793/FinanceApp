using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace FinanceApp.Desktop.Controls;

/// <summary>
/// Shared page geometry measured from the Figma frames:
///  - 1280×720 → 32 px side margin, 1440×900 → 48 px, 1920×1080 → 64 px.
///  - page header (eyebrow) starts below the floating top bar; the floating dock reserves the bottom band.
/// Applied as an attached property on a page's root panel so every page lines up with the shell chrome.
/// </summary>
public static class ShellLayout
{
    public const double TopReserve = 106;
    public const double BottomReserve = 140;
    public const double CompactTopReserve = 92;
    public const double CompactBottomReserve = 106;

    public static double SideMargin(double width) => width < 1360 ? 32 : width < 1680 ? 48 : 64;
    public static bool IsCompactHeight(double height) => height < 800;

    public static readonly DependencyProperty IsPageRootProperty = DependencyProperty.RegisterAttached(
        "IsPageRoot", typeof(bool), typeof(ShellLayout), new PropertyMetadata(false, OnChanged));

    public static bool GetIsPageRoot(DependencyObject obj) => (bool)obj.GetValue(IsPageRootProperty);
    public static void SetIsPageRoot(DependencyObject obj, bool value) => obj.SetValue(IsPageRootProperty, value);

    /// <summary>Optional: page does not reserve the dock band (login / register).</summary>
    public static readonly DependencyProperty IgnoreDockProperty = DependencyProperty.RegisterAttached(
        "IgnoreDock", typeof(bool), typeof(ShellLayout), new PropertyMetadata(false));

    public static bool GetIgnoreDock(DependencyObject obj) => (bool)obj.GetValue(IgnoreDockProperty);
    public static void SetIgnoreDock(DependencyObject obj, bool value) => obj.SetValue(IgnoreDockProperty, value);

    private static void OnChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is FrameworkElement element && e.NewValue is true)
        {
            element.SizeChanged += (_, args) => Apply(element, args.NewSize);
            element.Loaded += (_, _) => Apply(element, new Windows.Foundation.Size(element.ActualWidth, element.ActualHeight));
        }
    }

    /// <summary>Applies the margins again, after <see cref="IgnoreDockProperty"/> changed.</summary>
    public static void Refresh(FrameworkElement element) => Apply(element, new Windows.Foundation.Size(element.ActualWidth, element.ActualHeight));

    private static void Apply(FrameworkElement element, Windows.Foundation.Size size)
    {
        if (size.Width <= 0) return;
        var side = SideMargin(size.Width);
        var compact = IsCompactHeight(size.Height);
        // 1920×1080 frame: eyebrow at y≈122 and cards end ≈175 px above the bottom edge.
        var tall = size.Height >= 1000;
        var top = compact ? CompactTopReserve : tall ? 114 : TopReserve;
        var bottom = GetIgnoreDock(element) ? side : (compact ? CompactBottomReserve : tall ? 172 : BottomReserve);
        var padding = new Thickness(side, top, side, bottom);
        if (element is Grid { Children: [ScrollViewer { Content: Grid content }, ..] } shell)
        {
            // Scrolling page: the content runs under the dock and leaves its band free at the end.
            shell.Padding = new Thickness(0, top, 0, 0);
            content.Padding = new Thickness(side, 0, side, bottom);
            return;
        }
        if (element is Grid { Children: [ListViewBase list, ..] } listShell)
        {
            // The page is a list with everything else in its header: it scrolls whole and the rows stay virtualised.
            listShell.Padding = new Thickness(0, top, 0, 0);
            list.Padding = new Thickness(side, 0, side, bottom);
            return;
        }
        switch (element)
        {
            case Grid grid: grid.Padding = padding; break;
            case StackPanel panel: panel.Padding = padding; break;
            case Border border: border.Padding = padding; break;
            case Control control: control.Padding = padding; break;
        }
    }
}
