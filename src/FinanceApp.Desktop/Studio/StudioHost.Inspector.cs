using Microsoft.UI.Xaml;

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
            if (_inspector.Page(_surface) is { } page) page.ViewChanged += (_, _) => Follow();
        };
        _surface.SizeChanged += (_, _) => Follow();
        _inspector.SizeChanged += (_, _) => Follow();

        void Follow() { if (IsEditing) _inspector.Follow(_surface); }
    }
}
