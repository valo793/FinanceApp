using FinanceApp.Desktop.Controls;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace FinanceApp.Desktop.Studio;

/// <summary>The property panel beside the widgets while editing.</summary>
internal sealed partial class StudioHost
{
    private PropertyInspector _inspector = null!;

    private void BuildInspector()
    {
        _inspector = new PropertyInspector(this) { Margin = new Thickness(16, 0, 0, 0), Visibility = Visibility.Collapsed };
        SetRow(_inspector, 1);
        SetColumn(_inspector, 1);
        Children.Add(_inspector);
        Changed += () => { if (IsEditing) _inspector.Refresh(); };
        EditingChanged += editing =>
        {
            if (editing) _inspector.Refresh();
            Reveal(_inspector, editing);
            Follow();
        };
        Loaded += (_, _) =>
        {
            if (_inspector.Page(_surface) is not { } page) return;
            page.ViewChanged += (_, _) => Follow();
            page.SizeChanged += (_, _) => Fit();
        };
        _editBar.SizeChanged += (_, _) => Fit();
        _surface.SizeChanged += (_, _) => { Follow(); if (IsEditing) _overlay.Redraw(); };
        _inspector.SizeChanged += (_, _) => Follow();

        void Follow() { if (IsEditing) _inspector.Follow(_surface); }
    }

    private const double MinWorkspace = 320;

    /// <summary>
    /// While editing, the workspace (dot grid) fills the window and the property panel is never taller than it, so
    /// both end on the same line however few widgets there are.
    /// </summary>
    private void Fit()
    {
        if (!IsEditing || _inspector.Page(_surface) is not { Content: FrameworkElement content } page) return;
        var above = _surface.TransformToVisual(content).TransformPoint(default).Y;
        var room = Math.Max(MinWorkspace, page.ActualHeight - above - ShellLayout.SideMargin(page.ActualWidth) / 2);
        _surface.MinHeight = room;
        _inspector.Follow(_surface);
    }
}
