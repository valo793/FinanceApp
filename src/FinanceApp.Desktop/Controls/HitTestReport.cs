using System.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;

namespace FinanceApp.Desktop.Controls;

/// <summary>
/// Regression check for "buttons in popups don't respond": for each visible button inside the open popups
/// (dialogs, flyouts), asks XAML which element a pointer at the button's centre would hit and whether that element
/// belongs to the button. UI Automation Invoke skips hit-testing, so only this catches an overlay or a hit-test-blind
/// surface. Read-only: nothing is pressed.
/// </summary>
public static class HitTestReport
{
    public static string Run(XamlRoot? root)
    {
        var sb = new StringBuilder();
        if (root is null) return "no XamlRoot";
        var popups = VisualTreeHelper.GetOpenPopupsForXamlRoot(root);
        sb.AppendLine($"open popups: {popups.Count}");
        var failures = 0;
        var hosts = popups.Select(p => p.Child).OfType<FrameworkElement>().ToList();
        if (hosts.Count == 0 && root.Content is FrameworkElement page) hosts.Add(page); // control check on the page itself
        foreach (var child in hosts)
        {
            foreach (var button in Buttons(child))
            {
                var label = Microsoft.UI.Xaml.Automation.AutomationProperties.GetName(button) is { Length: > 0 } n ? n : button.Content as string ?? button.Name;
                var bounds = button.TransformToVisual(null).TransformBounds(new Windows.Foundation.Rect(0, 0, button.ActualWidth, button.ActualHeight));
                var centre = new Windows.Foundation.Point(bounds.X + bounds.Width / 2, bounds.Y + bounds.Height / 2);
                var top = VisualTreeHelper.FindElementsInHostCoordinates(centre, child, false).FirstOrDefault();
                var ok = top is not null && IsWithin(top, button);
                if (!ok)
                {
                    failures++;
                    // Where does XAML think this button is? Scan the window for points that do hit it.
                    double minX = double.MaxValue, minY = double.MaxValue, maxX = double.MinValue, maxY = double.MinValue;
                    for (var y = 0.0; y < root.Size.Height; y += 8)
                        for (var x = 0.0; x < root.Size.Width; x += 8)
                        {
                            var hit = VisualTreeHelper.FindElementsInHostCoordinates(new Windows.Foundation.Point(x, y), child, false).FirstOrDefault();
                            if (hit is null || !IsWithin(hit, button)) continue;
                            minX = Math.Min(minX, x); minY = Math.Min(minY, y); maxX = Math.Max(maxX, x); maxY = Math.Max(maxY, y);
                        }
                    sb.AppendLine(minX == double.MaxValue ? "     hit nowhere in the window" : $"     hit area ({minX:0},{minY:0})-({maxX:0},{maxY:0}) vs layout ({bounds.X:0},{bounds.Y:0})-({bounds.Right:0},{bounds.Bottom:0})");
                }
                var stack = string.Join(" > ", VisualTreeHelper.FindElementsInHostCoordinates(centre, child, true).Take(4).Select(Describe));
                sb.AppendLine($"{(ok ? "OK  " : "FAIL")} '{label}' at ({centre.X:0},{centre.Y:0}) top={Describe(top)} enabled={button.IsEnabled} hitTestVisible={button.IsHitTestVisible} stack=[{stack}]");
            }
        }
        // Composition state of every element from the dialog content up to the popup root (non-default only).
        foreach (var popup in popups)
        {
            if (popup.Child is not FrameworkElement pc) continue;
            var frame = Find<DialogFrame>(pc);
            for (DependencyObject? d = frame; d is not null; d = VisualTreeHelper.GetParent(d))
            {
                if (d is not UIElement u) continue;
                var v = Microsoft.UI.Xaml.Hosting.ElementCompositionPreview.GetElementVisual(u);
                v.Properties.TryGetVector3("Translation", out var tr);
                var odd = v.Scale != System.Numerics.Vector3.One || v.CenterPoint != System.Numerics.Vector3.Zero || tr != System.Numerics.Vector3.Zero || v.TransformMatrix != System.Numerics.Matrix4x4.Identity || v.RotationAngle != 0 || v.Clip is not null;
                if (odd) sb.AppendLine($"  visual {Describe(u)}: scale={v.Scale} centre={v.CenterPoint} translation={tr} clip={v.Clip?.GetType().Name}");
            }
        }
        sb.AppendLine(failures == 0 ? "RESULT: all buttons are the topmost hit target" : $"RESULT: {failures} button(s) blocked");
        return sb.ToString();
    }

    private static IEnumerable<ButtonBase> Buttons(DependencyObject root)
    {
        var count = VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < count; i++)
        {
            var c = VisualTreeHelper.GetChild(root, i);
            if (c is UIElement { Visibility: Visibility.Collapsed }) continue;
            if (c is ButtonBase { ActualWidth: > 0, ActualHeight: > 0 } b) { yield return b; continue; }
            foreach (var inner in Buttons(c)) yield return inner;
        }
    }

    private static T? Find<T>(DependencyObject root) where T : class
    {
        if (root is T t) return t;
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
            if (Find<T>(VisualTreeHelper.GetChild(root, i)) is { } f) return f;
        return null;
    }

    private static bool IsWithin(DependencyObject? d, DependencyObject target)
    {
        for (; d is not null; d = VisualTreeHelper.GetParent(d))
            if (ReferenceEquals(d, target)) return true;
        return false;
    }

    private static string Describe(UIElement? e) =>
        e is null ? "(nothing)" : $"{e.GetType().Name}{(e is FrameworkElement { Name.Length: > 0 } f ? "#" + f.Name : "")}";
}
