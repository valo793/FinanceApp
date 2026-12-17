using System.Collections.Generic;
using System.Linq;
using FinanceApp.Desktop.Controls;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.Globalization.NumberFormatting;
using Windows.UI;

namespace FinanceApp.Desktop.Pages;

/// <summary>Figma Modal/Nova categoria and Nova fonte (income source). Same public surface as before.</summary>
public sealed partial class AddCategoryDialog : ContentDialog
{
    private static readonly (string Hex, string Name)[] Palette =
    [
        ("#F34E9C", "Rosa"), ("#E8D48C", "Âmbar"), ("#78D9B1", "Verde"),
        ("#82A7F0", "Azul"), ("#B39AF0", "Violeta"), ("#F5B6D6", "Rosa claro")
    ];

    private static readonly string[] Featured = ["food", "home", "star", "trend", "card"];
    private static readonly HashSet<string> NotForCategories =
    [
        "plus", "close", "arrow-right", "chevron-down", "chevron-left", "chevron-right", "check",
        "more", "filter", "refresh", "logout", "upload", "edit", "trash", "search", "keyboard", "settings"
    ];

    private readonly List<(Button Button, string Hex)> _swatches = [];
    private readonly List<(Button Button, string Kind)> _icons = [];
    private Button? _extraIconButton;
    private string _color = Palette[0].Hex;
    private string _icon = "food";
    private bool _expense = true;

    public AddCategoryDialog()
    {
        InitializeComponent();
        Frame.Owner = this;
        BudgetLimitInput.NumberFormatter = new DecimalFormatter(["pt-BR"], "BR") { FractionDigits = 2, IsGrouped = true };
        BuildSwatches();
        BuildIcons();
        Opened += (_, _) => NameInput.Focus(FocusState.Programmatic);
    }

    public string CategoryName => NameInput.Text.Trim();
    public string? CategoryColor => _color;
    public string? CategoryIcon => _icon;

    public bool IsExpense
    {
        get => _expense;
        set
        {
            _expense = value;
            BudgetPanel.Visibility = value ? Visibility.Visible : Visibility.Collapsed;
            Frame.Heading = value ? "Nova categoria" : "Nova fonte";
            Frame.PrimaryText = value ? "Criar categoria" : "Criar fonte";
            NameLabel.Text = value ? "Nome da categoria *" : "Nome *";
            NameInput.PlaceholderText = value ? "Ex.: Alimentação" : "Ex.: Dividendos";
            PreviewKind.Text = value ? "Categoria de despesa" : "Fonte de receita";
            if (!value && _icon == "food") SelectIcon("trend");
            UpdatePreview();
        }
    }

    /// <summary>Opens the dialog on an existing category or source (FI16). Call after <see cref="IsExpense"/>.</summary>
    public void LoadForEdit(FinanceApp.Contracts.Categories.CategoryDto category)
    {
        NameInput.Text = category.Name;
        if (!string.IsNullOrWhiteSpace(category.Color)) SelectColor(category.Color);
        if (category.Icon is { } icon && LineIcon.Kinds.Contains(icon)) SelectIcon(icon);
        if (category.MonthlyBudgetLimit is { } limit) BudgetLimitInput.Value = (double)limit;
        Frame.Heading = _expense ? "Editar categoria" : "Editar fonte";
        Frame.PrimaryText = "Salvar alterações";
        UpdatePreview();
    }

    public decimal? CategoryBudgetLimit =>
        !_expense || double.IsNaN(BudgetLimitInput.Value) || BudgetLimitInput.Value <= 0 ? null : (decimal)BudgetLimitInput.Value;

    // ───────────── Color ─────────────

    private static Color ToColor(string hex) => Color.FromArgb(255,
        System.Convert.ToByte(hex.Substring(1, 2), 16), System.Convert.ToByte(hex.Substring(3, 2), 16), System.Convert.ToByte(hex.Substring(5, 2), 16));

    private void BuildSwatches()
    {
        var style = (Style)Application.Current.Resources["FaButtonBase"];
        foreach (var (hex, name) in Palette)
        {
            var button = new Button
            {
                Style = style,
                Width = 40, Height = 40, Padding = new Thickness(0),
                CornerRadius = new CornerRadius(20),
                Background = new SolidColorBrush(Colors.Transparent),
                BorderThickness = new Thickness(2),
                Content = new Ellipse { Width = 32, Height = 32, Fill = new SolidColorBrush(ToColor(hex)) }
            };
            AutomationProperties.SetName(button, $"Cor {name}");
            ToolTipService.SetToolTip(button, name);
            button.Click += (_, _) => SelectColor(hex);
            _swatches.Add((button, hex));
            Swatches.Children.Add(button);
        }
        SelectColor(_color);
    }

    private void SelectColor(string hex)
    {
        _color = hex;
        var ink = (Brush)Application.Current.Resources["FaInkBrush"];
        foreach (var (button, h) in _swatches)
        {
            var on = h == hex;
            button.BorderBrush = on ? ink : new SolidColorBrush(Colors.Transparent);
            AutomationProperties.SetItemStatus(button, on ? "Selecionada" : string.Empty);
        }
        UpdatePreview();
    }

    // ───────────── Icon ─────────────

    private Button IconButton(string kind)
    {
        var button = new Button
        {
            Style = (Style)Application.Current.Resources["FaButtonBase"],
            Width = 48, Height = 48, Padding = new Thickness(0),
            CornerRadius = new CornerRadius(16),
            Content = new LineIcon { Kind = kind, Width = 22, Height = 22 }
        };
        AutomationProperties.SetName(button, $"Ícone {kind}");
        button.Click += (_, _) => SelectIcon(kind);
        return button;
    }

    private void BuildIcons()
    {
        foreach (var kind in Featured)
        {
            var button = IconButton(kind);
            _icons.Add((button, kind));
            IconGallery.Children.Add(button);
        }

        var more = new Button
        {
            Style = (Style)Application.Current.Resources["FaButtonBase"],
            Width = 48, Height = 48, Padding = new Thickness(0),
            CornerRadius = new CornerRadius(16),
            Background = (Brush)Application.Current.Resources["FaBgBrush"],
            Content = new LineIcon { Kind = "plus", Width = 22, Height = 22 }
        };
        AutomationProperties.SetName(more, "Mais ícones");
        ToolTipService.SetToolTip(more, "Mais ícones");
        var flyout = new Flyout { Placement = Microsoft.UI.Xaml.Controls.Primitives.FlyoutPlacementMode.Bottom };
        var grid = new VariableSizedWrapGrid { Orientation = Orientation.Horizontal, MaximumRowsOrColumns = 6, ItemWidth = 52, ItemHeight = 52 };
        foreach (var kind in LineIcon.Kinds.Where(k => !NotForCategories.Contains(k) && !Featured.Contains(k)))
        {
            var pick = IconButton(kind);
            pick.Background = (Brush)Application.Current.Resources["FaRaisedBrush"];
            pick.Click += (_, _) => flyout.Hide();
            grid.Children.Add(pick);
        }
        flyout.Content = grid;
        more.Flyout = flyout;
        IconGallery.Children.Add(more);
        SelectIcon(_icon);
    }

    private void SelectIcon(string kind)
    {
        _icon = kind;
        // An icon picked from "Mais ícones" takes a slot in the gallery so the selection stays visible.
        if (!Featured.Contains(kind))
        {
            if (_extraIconButton is not null)
            {
                IconGallery.Children.Remove(_extraIconButton);
                _icons.RemoveAll(i => i.Button == _extraIconButton);
            }
            _extraIconButton = IconButton(kind);
            _icons.Add((_extraIconButton, kind));
            IconGallery.Children.Insert(Featured.Length, _extraIconButton);
        }

        var res = Application.Current.Resources;
        foreach (var (button, k) in _icons)
        {
            var on = k == kind;
            button.Background = (Brush)res[on ? "FaPlumFlatBrush" : "FaBgBrush"];
            AutomationProperties.SetItemStatus(button, on ? "Selecionado" : string.Empty);
        }
        UpdatePreview();
    }

    // ───────────── Preview ─────────────

    private void Name_TextChanged(object sender, TextChangedEventArgs e) => UpdatePreview();

    private void UpdatePreview()
    {
        if (PreviewName is null) return;
        var name = NameInput.Text.Trim();
        PreviewName.Text = name.Length > 0 ? name : (_expense ? "Alimentação" : "Dividendos");
        // Figma shows the sample name in full cream until the user types one.
        PreviewName.Opacity = 1;
        PreviewIcon.Kind = _icon;
        PreviewIcon.Foreground = new SolidColorBrush(ToColor(_color));
    }

    private void Frame_PrimaryRequested(object? sender, DialogPrimaryEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(NameInput.Text))
        {
            e.Cancel = true;
            e.Error = _expense ? "Dê um nome à categoria." : "Dê um nome à fonte.";
            NameInput.Focus(FocusState.Programmatic);
        }
    }
}
