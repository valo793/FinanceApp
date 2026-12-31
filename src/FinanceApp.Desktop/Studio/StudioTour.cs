using FinanceApp.Desktop.Controls;
using FinanceApp.Desktop.Controls.Analytics;
using FinanceApp.Desktop.Studio.Model;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;
using Windows.System;

namespace FinanceApp.Desktop.Studio;

/// <summary>One step of the tour: what to light up, what to say, and a change the person can try live (undone when the step ends).</summary>
internal sealed record TourStep(string Title, string Text, Func<FrameworkElement?> Target, Action? Demo = null, string? DemoText = null);

/// <summary>
/// The guided tour of the dashboard studio: the screen dims, one part at a time is lit and a short card explains it.
/// The card and the lit area glide from one step to the next. Where it helps, "Testar" makes the change live on the
/// dashboard so its effect can be seen; it is undone with "Desfazer" or when the step ends.
/// </summary>
internal sealed partial class StudioTour
{
    private static string SeenFile => System.IO.Path.Combine(Services.AppData.Folder, "studio-tour.txt");

    private const double CardWidth = 360;

    private readonly StudioHost _host;
    private readonly IReadOnlyList<TourStep> _steps;
    private readonly Popup _popup = new() { IsLightDismissEnabled = false };
    private readonly Grid _layer = new() { Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent) };
    private readonly Microsoft.UI.Xaml.Shapes.Path _scrim = new() { Fill = new SolidColorBrush(Windows.UI.Color.FromArgb(178, 6, 5, 9)), IsHitTestVisible = false };
    private readonly Border _ring = new() { BorderThickness = new Thickness(2), CornerRadius = new CornerRadius(10), IsHitTestVisible = false, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
    private readonly Border _card;
    private readonly StackPanel _body;
    private readonly TextBlock _count = Parts.Text("", "FaEyebrowText", 11, "FaPinkBrush"), _title = Parts.Text("", "FaSectionText", 20), _text = Parts.Text("", "FaMutedText", 14),
        _demo = Parts.Text("", "FaLabelText", 13, "FaInkBrush");
    private readonly Border _demoBox;
    private readonly Button _back, _next, _try;
    private readonly Microsoft.UI.Dispatching.DispatcherQueueTimer _frames;
    private int _index = -1, _token;
    private bool _demoShown, _placed;
    // What is on screen now, and where it is going: the lit area and the card glide between the two.
    private Rect? _hole;
    private Point _cardAt;
    private double _cardHeight;
    private (Rect? Hole, Point Card, double Height) _from, _to;
    private DateTime _moveStart;
    private int _moveMs;

    private StudioTour(StudioHost host, IReadOnlyList<TourStep> steps)
    {
        _host = host;
        _steps = steps;
        _ring.BorderBrush = Parts.Brush("FaPinkBrush");
        _text.TextWrapping = _demo.TextWrapping = _title.TextWrapping = TextWrapping.Wrap;
        _demoBox = new Border
        {
            Background = Parts.Brush("FaRaisedBrush"), CornerRadius = new CornerRadius(8), Padding = new Thickness(12, 9, 12, 10), Visibility = Visibility.Collapsed,
            Child = Parts.Stack(3, Parts.Text("AO VIVO NO SEU DASHBOARD", "FaEyebrowText", 10, "FaPinkBrush"), _demo)
        };
        _try = new Button { Content = "Testar", Style = Parts.Style("FaRaisedButton"), MinHeight = 32, Height = 32, Padding = new Thickness(14, 0, 14, 0), CornerRadius = new CornerRadius(8), HorizontalAlignment = HorizontalAlignment.Left };
        ToolTipService.SetToolTip(_try, "Faz a mudança no seu dashboard para você ver o efeito. Nada é salvo.");
        _try.Click += (_, _) => ToggleDemo();
        var skip = new Button { Content = "Sair do tutorial", Style = Parts.Style("FaLinkButton"), Padding = new Thickness(0), VerticalAlignment = VerticalAlignment.Center };
        skip.Click += (_, _) => Close();
        _back = new Button { Content = "Voltar", Style = Parts.Style("FaRaisedButton"), MinHeight = 34, Height = 34, Padding = new Thickness(14, 0, 14, 0), CornerRadius = new CornerRadius(8) };
        _back.Click += (_, _) => Go(_index - 1);
        _next = new Button { Content = "Próximo", Style = Parts.Style("FaPrimaryButton"), MinHeight = 34, Height = 34, Padding = new Thickness(18, 0, 18, 0), CornerRadius = new CornerRadius(8) };
        _next.Click += (_, _) => { if (_index == _steps.Count - 1) Close(); else Go(_index + 1); };
        var buttons = new Grid { ColumnSpacing = 8, Margin = new Thickness(0, 6, 0, 0) };
        buttons.ColumnDefinitions.Add(new ColumnDefinition());
        buttons.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        buttons.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        buttons.Children.Add(skip);
        Grid.SetColumn(_back, 1);
        buttons.Children.Add(_back);
        Grid.SetColumn(_next, 2);
        buttons.Children.Add(_next);
        _body = Parts.Stack(10, _count, _title, _text, _try, _demoBox, buttons);
        _card = new Border
        {
            Style = Parts.Style("FaCard"), Width = CardWidth, CornerRadius = new CornerRadius(12), Padding = new Thickness(22, 20, 22, 18), BorderBrush = Parts.Brush("FaEdgeBrush"), BorderThickness = new Thickness(1),
            HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Child = _body, Opacity = 0
        };
        AutomationProperties.SetName(_card, "Tutorial do Dashboard Studio");
        _layer.Children.Add(_scrim);
        _layer.Children.Add(_ring);
        _layer.Children.Add(_card);
        _layer.KeyDown += OnKey;
        _popup.Child = _layer;
        _frames = Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread().CreateTimer();
        _frames.Interval = TimeSpan.FromMilliseconds(15);
        _frames.Tick += (_, _) => Frame();
    }

    public static bool IsOpen { get; private set; }

    private static StudioTour? _current;

    /// <summary>Goes to a step of the open tour (probe), closes it with -1, or presses "Testar" with "try".</summary>
    public static void Step(string arg)
    {
        if (_current is null) return;
        if (arg == "try") _current.ToggleDemo();
        else if (int.TryParse(arg, out var index)) { if (index < 0) _current.Close(); else _current.Go(index); }
    }

    public static bool Seen => System.IO.File.Exists(SeenFile);

    private static void MarkSeen()
    {
        try { System.IO.File.WriteAllText(SeenFile, DateTime.Now.ToString("O")); } catch (System.IO.IOException) { } catch (UnauthorizedAccessException) { }
    }

    /// <summary>The first time someone edits a dashboard: asks whether they want the tutorial, and remembers the answer.</summary>
    public static async Task OfferAsync(StudioHost host)
    {
        if (Seen || IsOpen || host.XamlRoot is null) return;
        MarkSeen();
        if (await DesignedDialog.ConfirmAsync(host.XamlRoot, "DASHBOARD STUDIO", "Quer ver como funciona?",
                "Um tutorial rápido mostra cada parte do editor, com botões para testar as mudanças no seu dashboard. Depois ele fica no botão “?” da barra.", "Ver tutorial"))
            Start(host);
    }

    public static void Start(StudioHost host)
    {
        if (IsOpen || host.XamlRoot is null) return;
        IsOpen = true;
        MarkSeen();
        var tour = _current = new StudioTour(host, Steps(host));
        tour.Open();
    }

    private static IReadOnlyList<TourStep> Steps(StudioHost host)
    {
        var chart = host.Working.Widgets.FirstOrDefault(w => !w.Hidden && WidgetCatalog.Find(w.Kind)?.IsChart == true) ?? host.Working.Widgets.FirstOrDefault(w => !w.Hidden);
        FrameworkElement? Chart() => chart is null ? null : host.FrameOf(chart.Id);
        void Select() { if (chart is not null) host.Select([chart.Id], additive: false); }
        return
        [
            new("Personalizar e travar", "“Personalizar” destrava o dashboard e deixa na tela só o que dá para editar: a barra, a grade e o painel de propriedades. “Concluir” trava de novo e traz o resto da tela de volta.",
                () => host.ToolOf("leave")),
            new("Cada card é um widget", "Clique para escolher. Arraste para mover, puxe as bordas ou cantos para mudar o tamanho. Com o teclado: setas movem, Shift e setas redimensionam, Ctrl D duplica.",
                Chart, () => { Select(); host.TourPreview(l => chart is null ? l : l.Replace(l.Find(chart.Id)! with { W = Math.Max(WidgetCatalog.Find(chart.Kind)!.MinW, l.Find(chart.Id)!.W - 10) })); },
                "O gráfico ficou 10 colunas mais estreito, como se você puxasse a borda direita. Ao seguir, ele volta ao tamanho de antes."),
            new("Grade", "Define de quanto em quanto os widgets andam ao mover ou redimensionar. Os pontos no fundo mostram a grade: quanto maior o passo, mais fácil deixar tudo alinhado.",
                () => host.ToolOf("grid"), () => host.TourPreview(l => l with { Snap = 8 }, pulse: true),
                "A grade passou para 8 unidades: veja os pontos mais espaçados no fundo do dashboard."),
            new("Guias inteligentes", "Ligadas, mostram linhas rosas quando a borda ou o centro de um widget encosta no de outro, e ele encaixa ali. Só aparecem enquanto você arrasta.",
                () => host.ToolOf("guides"), () => { Select(); host.TourGuides(); },
                "Estas linhas tracejadas são as guias do gráfico escolhido: bordas e centro."),
            new("Alinhar e distribuir", "Escolha vários widgets (clique e depois Ctrl+clique nos outros). Alinhar coloca todos na mesma borda ou centro do primeiro; Distribuir deixa o mesmo espaço entre três ou mais.",
                () => host.ToolOf("align")),
            new("Organizar", "Sobe os widgets para fechar os buracos que sobraram depois de mover ou ocultar algo.", () => host.ToolOf("compact")),
            new("Espaço", "A distância entre os widgets, igual para o dashboard inteiro.",
                () => host.ToolOf("gap"), () => host.TourPreview(l => l with { Gap = 36 }),
                "O espaço passou de 16 para 36 px: os cards se afastaram."),
            new("Ocultar", "Tira um widget de vista sem perder nada. Enquanto você edita, ele aparece esmaecido para poder voltar; travado, ele some.",
                () => host.ToolOf("hide"), () => { Select(); if (chart is not null) host.TourPreview(l => l.Replace(l.Find(chart.Id)! with { Hidden = true })); },
                "O gráfico ficou oculto: esmaecido agora, invisível quando o dashboard travar."),
            new("Painel de propriedades", "Mostra o que dá para mudar no widget escolhido: posição, cores, fontes, eixos, legendas e filtros. Sem nada escolhido, muda o dashboard inteiro: tema, paleta e cartões.",
                () => host.InspectorElement, () => host.TourPreview(l => l with { Theme = "papel" }),
                "Este é o tema Papel aplicado ao dashboard. Cada mudança no painel aparece assim, na hora, e pode ser desfeita com Ctrl Z."),
            new("Adicionar", "Abre a biblioteca: cards desta tela que você removeu, textos e títulos, e cards de outras telas, que só entram aqui se você adicionar.", () => host.ToolOf("library")),
            new("Layouts", "Guarde várias versões deste dashboard, dê nomes, escolha a favorita, exporte e importe. O padrão do FinanceApp fica sempre protegido.", () => host.ToolOf("layouts")),
            new("Salvar ou cancelar", "Nada fica valendo até você salvar. Cancelar volta ao último layout salvo; “Padrão” volta ao original. Este tutorial fica no botão “?” da barra.",
                () => host.ToolOf("save")),
        ];
    }

    private void Open()
    {
        _popup.XamlRoot = _host.XamlRoot;
        Size();
        _host.XamlRoot.Changed += OnRootChanged;
        _scrim.Data = Cutout(null);
        _popup.IsOpen = true;
        Go(0);
    }

    private void OnRootChanged(XamlRoot sender, XamlRootChangedEventArgs args)
    {
        Size();
        if (_placed) Settle(animate: false);
    }

    private void Size()
    {
        _layer.Width = _host.XamlRoot.Size.Width;
        _layer.Height = _host.XamlRoot.Size.Height;
    }

    private void OnKey(object sender, KeyRoutedEventArgs e)
    {
        switch (e.Key)
        {
            case VirtualKey.Escape: Close(); break;
            case VirtualKey.Right: if (_index < _steps.Count - 1) Go(_index + 1); break;
            case VirtualKey.Left: if (_index > 0) Go(_index - 1); break;
            default: return;
        }
        e.Handled = true;
    }

    /// <summary>
    /// The card's text fades out, the page scrolls the next part into view, and only once it has stopped moving do
    /// the lit area and the card glide there, so nothing is drawn in a place it is about to leave.
    /// </summary>
    private async void Go(int index)
    {
        if (index < 0 || index >= _steps.Count) return;
        EndDemo();
        var token = ++_token;
        var first = !_placed;
        if (!first) FadeBody(0, MotionTokens.Fast);
        _index = index;
        var step = _steps[index];
        var target = step.Target();
        // A part already on screen: the card glides to it. One that needs the page to scroll: the card and the lit
        // area fade out, the page scrolls, and they come back at the new place (nothing floats over moving content).
        var scrolls = target is not null && !(Bounds(target) is { } seen && seen.Top >= 96 && seen.Bottom <= _layer.Height - 100);
        if (scrolls && !first)
        {
            Fade(_card, 0, Motion.FadesEnabled ? MotionTokens.Fast : 0);
            Fade(_ring, 0, Motion.FadesEnabled ? MotionTokens.Fast : 0);
            await Task.Delay(Motion.FadesEnabled ? MotionTokens.Fast : 0);
            if (token != _token || !IsOpen) return;
            _hole = null;
            _scrim.Data = Cutout(null);
        }
        if (scrolls) target!.StartBringIntoView(new BringIntoViewOptions { VerticalAlignmentRatio = .35, AnimationDesired = Motion.AnimationsEnabled });
        if (!first && !scrolls) await Task.Delay(Motion.AnimationsEnabled ? MotionTokens.Fast : 0);
        if (token != _token || !IsOpen) return;
        _count.Text = $"COMO FUNCIONA · {index + 1} DE {_steps.Count}";
        _title.Text = step.Title;
        _text.Text = step.Text;
        _try.Visibility = step.Demo is null ? Visibility.Collapsed : Visibility.Visible;
        _try.Content = "Testar";
        _demoBox.Visibility = Visibility.Collapsed;
        _back.IsEnabled = index > 0;
        _next.Content = index == _steps.Count - 1 ? "Concluir" : "Próximo";
        AutomationProperties.SetName(_next, (string)_next.Content);
        await Steady(target, token);
        if (token != _token || !IsOpen) return;
        Settle(animate: !first && !scrolls);
        if (first || scrolls)
        {
            _placed = true;
            Fade(_card, 1, Motion.FadesEnabled ? MotionTokens.Short : 0);
            Fade(_ring, 1, Motion.FadesEnabled ? MotionTokens.Short : 0);
            if (Motion.AnimationsEnabled) Motion.EnterFromBelow(_card, 8, MotionTokens.Short);
        }
        FadeBody(1, MotionTokens.Short);
        _next.Focus(FocusState.Programmatic);
    }

    /// <summary>Waits until the part to light stops moving (the page scrolls it into view), at most about 0.8 s.</summary>
    private async Task Steady(FrameworkElement? target, int token)
    {
        Rect? last = null;
        for (var i = 0; i < 20; i++)
        {
            await Task.Delay(40);
            if (token != _token) return;
            var now = Bounds(target);
            if (now is { } a && last is { } b && Math.Abs(a.X - b.X) < .5 && Math.Abs(a.Y - b.Y) < .5 && Math.Abs(a.Height - b.Height) < .5) return;
            if (now is null && i > 1) return;
            last = now;
        }
    }

    private Rect? Bounds(FrameworkElement? target)
    {
        if (target is not { ActualWidth: > 0, ActualHeight: > 0 } || target.XamlRoot != _host.XamlRoot) return null;
        var box = target.TransformToVisual(null).TransformBounds(new Rect(0, 0, target.ActualWidth, target.ActualHeight));
        const double pad = 6;
        var x = Math.Max(4, box.X - pad);
        var y = Math.Max(4, box.Y - pad);
        return new Rect(x, y, Math.Max(1, Math.Min(_layer.Width - 4, box.Right + pad) - x), Math.Max(1, Math.Min(_layer.Height - 4, box.Bottom + pad) - y));
    }

    /// <summary>Where the lit area and the card go for this step; they glide there from where they are.</summary>
    private void Settle(bool animate)
    {
        if (_index < 0) return;
        _frames.Stop();
        var lit = Bounds(_steps[_index].Target());
        _card.Height = double.NaN;
        _card.Measure(new Size(CardWidth, double.PositiveInfinity));
        // DesiredSize counts the margin, which is where the card sits on screen.
        var height = _card.DesiredSize.Height - _card.Margin.Top - _card.Margin.Bottom;
        var at = CardPlace(lit, height);
        _to = (lit, at, height);
        _from = (_hole ?? lit, _placed ? _cardAt : at, _placed && _cardHeight > 0 ? _cardHeight : height);
        _moveMs = animate && Motion.AnimationsEnabled ? MotionTokens.Medium : 0;
        _moveStart = DateTime.UtcNow;
        Frame();
        if (_moveMs > 0) _frames.Start();
    }

    private Point CardPlace(Rect? lit, double cardHeight)
    {
        var width = _layer.Width;
        var height = _layer.Height;
        double left, top;
        if (lit is not { } t) (left, top) = ((width - CardWidth) / 2, (height - cardHeight) / 2);
        else if (t.Bottom + 14 + cardHeight <= height - 12) (left, top) = (t.X, t.Bottom + 14);
        else if (t.Y - 14 - cardHeight >= 12) (left, top) = (t.X, t.Y - 14 - cardHeight);
        else if (t.X - 18 - CardWidth >= 12) (left, top) = (t.X - 18 - CardWidth, t.Y);
        else (left, top) = (t.Right + 18, t.Y);
        return new Point(Math.Clamp(left, 12, Math.Max(12, width - CardWidth - 12)), Math.Clamp(top, 12, Math.Max(12, height - cardHeight - 12)));
    }

    /// <summary>One frame of the glide: the hole in the dark layer, the ring and the card (position and height) move together.</summary>
    private void Frame()
    {
        var t = _moveMs <= 0 ? 1 : Math.Min(1, (DateTime.UtcNow - _moveStart).TotalMilliseconds / _moveMs);
        var e = Motion.EaseValue(t);
        double Mix(double a, double b) => a + (b - a) * e;
        Rect? hole = (_from.Hole, _to.Hole) switch
        {
            ({ } a, { } b) => new Rect(Mix(a.X, b.X), Mix(a.Y, b.Y), Mix(a.Width, b.Width), Mix(a.Height, b.Height)),
            (_, var b) => b
        };
        _hole = hole;
        _scrim.Data = Cutout(hole);
        _ring.Visibility = hole is null ? Visibility.Collapsed : Visibility.Visible;
        if (hole is { } r)
        {
            _ring.Margin = new Thickness(r.X, r.Y, 0, 0);
            _ring.Width = r.Width;
            _ring.Height = r.Height;
        }
        _cardAt = new Point(Mix(_from.Card.X, _to.Card.X), Mix(_from.Card.Y, _to.Card.Y));
        _cardHeight = Mix(_from.Height, _to.Height);
        _card.Margin = new Thickness(_cardAt.X, _cardAt.Y, 0, 0);
        _card.Height = t >= 1 ? double.NaN : _cardHeight;
        if (t >= 1)
        {
            _frames.Stop();
            _cardHeight = _to.Height;
        }
    }

    private Geometry Cutout(Rect? hole)
    {
        var shape = new GeometryGroup { FillRule = FillRule.EvenOdd };
        shape.Children.Add(new RectangleGeometry { Rect = new Rect(0, 0, Math.Max(1, _layer.Width), Math.Max(1, _layer.Height)) });
        if (hole is { } h) shape.Children.Add(new RectangleGeometry { Rect = h });
        return shape;
    }

    /// <summary>"Testar" makes this step's change on the dashboard; pressed again ("Desfazer"), it takes it back.</summary>
    private void ToggleDemo()
    {
        var step = _index >= 0 ? _steps[_index] : null;
        if (step?.Demo is null) return;
        if (_demoShown)
        {
            EndDemo();
            _try.Content = "Testar";
            _demoBox.Visibility = Visibility.Collapsed;
        }
        else
        {
            step.Demo();
            _demoShown = true;
            _try.Content = "Desfazer";
            _demo.Text = step.DemoText ?? "";
            _demoBox.Visibility = step.DemoText is null ? Visibility.Collapsed : Visibility.Visible;
            // Lighter dark layer while the change is shown, so its effect on the dashboard can be seen.
            Fade(_scrim, .42, Motion.AnimationsEnabled ? MotionTokens.Medium : MotionTokens.ReducedFade);
        }
        // The card grows or shrinks with the note; the lit part may have moved with the change.
        if (_placed) _ = SettleSoon(_token);
    }

    private async Task SettleSoon(int token)
    {
        await Task.Delay(Motion.AnimationsEnabled ? 360 : 60);
        if (token == _token && IsOpen) Settle(animate: true);
    }

    private void EndDemo()
    {
        if (!_demoShown) return;
        _demoShown = false;
        Fade(_scrim, 1, Motion.AnimationsEnabled ? MotionTokens.Medium : MotionTokens.ReducedFade);
        _host.TourEnd();
    }

    private void FadeBody(double to, int ms) => Fade(_body, to, Motion.FadesEnabled ? ms : 0);

    private static void Fade(UIElement element, double to, int ms)
    {
        if (ms <= 0) { element.Opacity = to; return; }
        var board = new Microsoft.UI.Xaml.Media.Animation.Storyboard();
        var fade = Motion.EasedTo(to, ms);
        Microsoft.UI.Xaml.Media.Animation.Storyboard.SetTarget(fade, element);
        Microsoft.UI.Xaml.Media.Animation.Storyboard.SetTargetProperty(fade, "Opacity");
        board.Children.Add(fade);
        board.Begin();
    }

    private void Close()
    {
        if (!IsOpen) return;
        EndDemo();
        IsOpen = false;
        _current = null;
        _token++;
        _frames.Stop();
        _host.XamlRoot.Changed -= OnRootChanged;
        _popup.IsOpen = false;
        _host.Focus(FocusState.Programmatic);
    }
}
