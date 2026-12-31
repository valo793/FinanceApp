using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace FinanceApp.Desktop.Controls;

public sealed partial class AccountCard : UserControl
{
    private string _variant = "plum";

    public AccountCard()
    {
        InitializeComponent();
        ApplyVariant();
        SizeChanged += (_, e) => ApplyDensity(e.NewSize.Height);
        // Financial card hover: Perspective Tilt + Cursor Spotlight (hover lab), Completo only.
        PointerFx.Attach(this, SpotlightHost, tilt: true, cornerRadius: 23);
    }

    // Short cards (1280×720 strip) keep every line visible by tightening rhythm instead of clipping.
    private void ApplyDensity(double height)
    {
        var compact = height > 0 && height < 240;
        Content.Padding = compact ? new Thickness(20, 16, 20, 14) : new Thickness(24, 24, 24, 22);
        LogoSlot.Height = compact ? 30 : 36;
        TitleText.Margin = new Thickness(0, compact ? 10 : 22, 0, 0);
        TitleText.FontSize = compact ? 17 : 19;
        BalanceText.Margin = new Thickness(0, compact ? 2 : 8, 0, 0);
        BalanceText.FontSize = compact ? 24 : 28;
        FooterRow.Margin = new Thickness(0, compact ? 8 : 22, 0, 0);
    }

    /// <summary>plum | indigo | forest | raised | paper</summary>
    public string Variant
    {
        get => _variant;
        set { _variant = value; ApplyVariant(); }
    }

    public string Title { get => TitleText.Text; set => TitleText.Text = value; }
    public string Balance { get => BalanceText.Text; set => BalanceText.Text = value; }
    public string TypeLabel { get => TypeText.Text; set => TypeText.Text = value; }
    public string Meta { get => MetaText.Text; set => MetaText.Text = value; }

    public ImageSource? Logo
    {
        get => LogoImage.Source;
        set
        {
            LogoImage.Source = value;
            var has = value is not null;
            LogoImage.Visibility = has ? Visibility.Visible : Visibility.Collapsed;
            LogoPlaceholder.Visibility = has ? Visibility.Collapsed : Visibility.Visible;
            ApplyVariant();
        }
    }

    public ImageSource? CardImage
    {
        get => CardImageBrush.ImageSource;
        set
        {
            CardImageBrush.ImageSource = value;
            var has = value is not null;
            CardImageHost.Visibility = has ? Visibility.Visible : Visibility.Collapsed;
            ImageScrim.Visibility = has ? Visibility.Visible : Visibility.Collapsed;
            ApplyVariant();
        }
    }

    /// <summary>Surface and border of a variant, shared with the fan of the Movimentos screen.</summary>
    internal static (Brush Surface, Brush Edge) Look(string variant) => variant switch
    {
        "paper" => (R("FaPaperBrush"), R("FaPaperEdgeBrush")),
        "raised" => (R("FaRaisedBrush"), R("FaRaisedEdgeBrush")),
        "indigo" => (R("FaIndigoCardBrush"), R("FaIndigoEdgeBrush")),
        "forest" => (R("FaForestCardBrush"), R("FaForestEdgeBrush")),
        _ => (R("FaPlumCardBrush"), R("FaPlumEdgeBrush"))
    };

    private static Brush R(string key) => (Brush)Application.Current.Resources[key];

    private void ApplyVariant()
    {
        if (Surface is null) return;
        var hasImage = CardImageBrush.ImageSource is not null;
        var paper = _variant == "paper" && !hasImage;

        (Surface.Background, Surface.BorderBrush) = Look(_variant);

        var ink = paper ? R("FaOnPaperBrush") : R("FaInkBrush");
        var muted = paper ? R("FaOnPaperBrush") : R("FaMutedBrush");
        TitleText.Foreground = ink;
        BalanceText.Foreground = ink;
        CardIcon.Foreground = ink;
        BalanceLabel.Foreground = paper ? R("FaOnPaperBrush") : R("FaMutedBrush");
        TypeText.Foreground = muted;
        MetaText.Foreground = muted;

        // Figma: the logo pill is graphite on plum and paper cards, borderless on the raised card.
        var hasLogo = LogoImage.Source is not null;
        LogoSlot.Background = _variant == "raised" && !hasLogo ? R("FaTransparentBrush") : R("FaRaisedBrush");
        LogoSlot.Padding = _variant == "raised" && !hasLogo ? new Thickness(0) : new Thickness(16, 0, 16, 0);
        LogoPlaceholder.Foreground = paper ? R("FaOnPaperMutedBrush") : R("FaMutedBrush");
    }
}
