using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Pylon;

/// <summary>
/// Synced lyrics that move like Spicy Lyrics (the same model as the spicy-translate preview, reimplemented, no code copied):
/// - every word rides three springs (scale, lift, glow) whose goals follow curves over the word's progress, and a soft
///   gradient sweeps through it;
/// - a syllable of 1 s or more is sung letter by letter: the sung letter swells, its neighbours a little less;
/// - a gap of 3 s or more between lines shows three breathing dots;
/// - other lines are dimmed and blurred by their distance from the current one; hovering one brings it back;
/// - the page glides to keep the current line in the middle, the wheel scrolls freely for a while, a click seeks.
/// </summary>
public class LyricsView : Grid
{
    /// <summary>Damped spring (frequency in Hz, damping ratio &lt; 1), solved exactly per step, so any frame time is stable.</summary>
    sealed class Sp(double p, double f, double d)
    {
        public double P = p, V, G = p;

        public double Step(double dt)
        {
            double w = f * 2 * Math.PI, wd = w * Math.Sqrt(1 - d * d), o = P - G, e = Math.Exp(-d * w * dt), cs = Math.Cos(wd * dt), sn = Math.Sin(wd * dt);
            P = G + e * (o * cs + (V + d * w * o) / wd * sn);
            V = e * (V * cs - (w * w * o + d * w * V) / wd * sn);
            return P;
        }
    }

    /// <summary>A word, a letter of a long syllable, or an interlude dot.</summary>
    sealed class Part
    {
        public required FrameworkElement El;
        public double A, B;
        public GradientStop? E0, EM, E1;      // fill: sung, the edge (Bloom's colored rim, Shimmer's glint), not yet; null on a letter container
        public readonly ScaleTransform Scale = new(1, 1);
        public readonly TranslateTransform Lift = new();
        public readonly RotateTransform Turn = new();
        public bool Glint;                    // Shimmer: the edge stop is lit up for the glint
        public Color Dim;                     // the not-yet color, restored after a glint
        public Sp? S, Y, G, O, X;
        public double Pos = double.NaN;       // Spicy: where it sits in a word of several syllables, -1 (left end) … 1 (right end); NaN: a single-syllable word
        public Part[]? Letters;
        public bool Dot, Plain, Vert;
        public double Gp = double.NaN, Sc = double.NaN, Ly = double.NaN, Op = double.NaN, Gb = double.NaN, Go = double.NaN, Lx = double.NaN; // last written
    }

    sealed class LineView
    {
        public LyricLine? Line;             // null: interlude dots
        public required Border Root;
        public required BlurEffect Blur;
        public ScaleTransform? Zoom;        // Focus: lines other than the current one step back
        public readonly List<Part> Parts = [];
        public ScaleTransform? DotGroup;
        public TextBlock? Tr;
        public double A, B;
        public int State = -1;              // 0 not yet, 1 being sung, 2 sung
        public bool Hover, Hidden;
        public int Painted = -1;            // the state an off-screen line was last settled in (-1: paint every frame)
    }

    // goals over a word's progress (0 = not sung, 1 = sung); lifts are in font sizes
    static readonly Func<double, double>
        CScale = Curve((0, 1), (0.7, 1.0505), (1, 1)), CLift = Curve((0, 0.01), (0.9, -1 / 60.0), (1, 0)), CGlow = Curve((0, 0), (0.15, 1), (0.6, 1), (1, 0)),
        LScale = Curve((0, 0.95), (0.7, 1.175), (1, 1)), LLift = Curve((0, 0.01), (0.9, -1 / 56.0), (1, 0)),
        DScale = Curve((0, 0.75), (0.7, 1.05), (1, 1)), DLift = Curve((0, 0), (0.9, -0.12), (1, 0)), DGlow = Curve((0, 0), (0.6, 1), (1, 1)), DOp = Curve((0, 0.35), (0.6, 1), (1, 1)),
        JScale = Curve((0, 1), (0.15, 1.1), (0.6, 1.02), (1, 1)), JLift = Curve((0, 0), (0.15, -0.14), (0.6, -0.03), (1, 0));

    const double LetterMin = 1, LetterEarly = 0.25, GapDots = 3, DotPad = 0.55, DotHide = 0.5, BlurStep = 1.6, Look = 0.3, Lead = 0.1, Spread = 0.035;
    static readonly Spring Leave = new(0.6, 1.0);
    const double Sung = 0.85, Unsung = 0.5, BgSung = 0.6, BgUnsung = 0.3; // fill alphas

    readonly StackPanel _stack = new();
    readonly TranslateTransform _scroll = new();
    readonly TextBlock _message = new() { FontSize = 18, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center };
    readonly List<LineView> _lines = [];
    readonly Stopwatch _clock = Stopwatch.StartNew();
    LyricsDoc? _doc;
    LineView? _target;
    int _blurFor = -2;
    bool _hooked;
    internal bool DebugHooked => _hooked;
    double _lastFrame, _ls = 34;
    DateTime _manualUntil;
    Color _fg = Colors.White, _glow = Colors.White;
    bool _glowOk = true;
    Color _tone = Colors.White, _edgeTone = Colors.Orange; // the sung color (the text's, or the cover's made readable); Bloom's rim and glows
    FontFamily? _font;
    BitmapSource? _cover;
    double _mid, _edge = 0.2; // where the fill's edge stop and its fade end sit past the sung point (in word widths)
    int _lineNo;

    /// <summary>Playback position in seconds (interpolated by the host between libVLC time updates).</summary>
    public Func<double>? Clock;
    public Func<double>? Length;

    /// <summary>The user clicked a line: seek here (seconds).</summary>
    public event Action<double>? Seek;

    static string AlignName => Settings.Str("lyrics.align");

    static HorizontalAlignment Side(bool opposite) =>
        AlignName == "Center" ? HorizontalAlignment.Center : opposite == (AlignName != "Right") ? HorizontalAlignment.Right : HorizontalAlignment.Left;

    static TextAlignment TextSide(bool opposite) =>
        AlignName == "Center" ? TextAlignment.Center : opposite == (AlignName != "Right") ? TextAlignment.Right : TextAlignment.Left;

    static Point Origin(bool opposite) => new(AlignName == "Center" ? 0.5 : opposite == (AlignName != "Right") ? 1 : 0, 0.5);

    void ApplyAlign()
    {
        _message.HorizontalAlignment = _loading.HorizontalAlignment = _messageActions.HorizontalAlignment = Side(false);
        _message.TextAlignment = TextSide(false);
    }

    /// <summary>Forces the text colour (the host sits on a light or see-through background); null = the theme's.</summary>
    public Color? Fg;

    Brush? _plate;
    public Brush? Plate { get => _plate; set { if (_plate == value) return; _plate = value; Restyle(); } }

    public double LineHeight => (_ls > 0 ? _ls : FontFor(ActualWidth > 0 ? ActualWidth : 600)) * (1.1818 + 0.24) + (_plate != null ? 10 : 0);

    Color? _accent;
    public Color? Accent { get => _accent; set { if (_accent == value) return; _accent = value; Recolor(); } }

    double _bottom, _bottomGoal;
    /// <summary>Space at the bottom kept free of lines (eased in per frame, no layout pass).</summary>
    public double Bottom { get => _bottomGoal; set { _bottomGoal = Math.Max(0, value); if (!_hooked) _bottom = _bottomGoal; } }

    /// <summary>The view now shows other lyrics or another message.</summary>
    public event Action? Shown;

    internal Action? RetryAction { get; private set; }

    /// <summary>The text of the line under the pointer, if any.</summary>
    public string? LineAtMouse => _lines.FirstOrDefault(l => l.Line != null && l.Root.IsMouseOver)?.Line?.Text;

    double _inset;
    /// <summary>Space at the top that something floats over (a header): lines are centred below it.</summary>
    public double Inset { get => _inset; set { if (_inset == value) return; _inset = value; Canvas.SetTop(_stack, value); _target = null; } }

    public LyricsView()
    {
        ClipToBounds = true;
        TextOptions.SetTextFormattingMode(this, TextFormattingMode.Ideal);
        TextOptions.SetTextRenderingMode(this, TextRenderingMode.Grayscale);
        TextOptions.SetTextHintingMode(this, TextHintingMode.Animated);
        _stack.RenderTransform = _scroll;
        // the window rounds layout to whole pixels: a line is arranged exactly as wide as it measured, so rounding it down
        // pushed its last word into a second row that the line's height (measured with one row) never counted
        _stack.UseLayoutRounding = false;
        // on a Canvas the stack keeps its full height; arranged by a Grid it was cut to the visible height *before*
        // scrolling, so every line further down came out empty
        var canvas = new Canvas();
        canvas.Children.Add(_stack);
        Children.Add(canvas);
        Children.Add(_message);
        Children.Add(LoadingPanel());
        Children.Add(Scrollbar());
        _message.SetResourceReference(TextBlock.ForegroundProperty, "FgA3");
        _message.Margin = new Thickness(12, 0, 12, 0);
        ApplyAlign();
        IsVisibleChanged += (_, _) => Hook();
        _roll.Tick += (_, _) => Roll(_clock.Elapsed.TotalSeconds);
        // static events: a closed Spotify lyrics window must not stay subscribed (and rebuilt on every theme change)
        Loaded += (_, _) =>
        {
            Motion.AsleepChanged -= Hook; Motion.AsleepChanged += Hook;
            ThemeManager.Changed -= Restyle; ThemeManager.Changed += Restyle;
            Settings.Changed -= OnSetting; Settings.Changed += OnSetting;
        };
        Unloaded += (_, _) => { Motion.AsleepChanged -= Hook; ThemeManager.Changed -= Restyle; Settings.Changed -= OnSetting; };
        Background = Brushes.Transparent; // the wheel works over the gaps between lines too
        // No OpacityMask for the edge fade: WPF maps it over the content's bounds, which scroll, so it slid along and
        // hid most lines. Each line fades by its own on-screen position instead (see Update).
        SizeChanged += (_, e) =>
        {
            _stack.Width = Math.Max(0, ActualWidth - 16);
            Canvas.SetLeft(_stack, 8);
            _target = null;
            // type follows the column width: at once for the first real size, else once the size settles (a sliding side
            // panel resizes this every frame, and each rebuild makes every line again)
            if (_doc == null || Math.Abs(FontFor(ActualWidth) - _ls) <= 1.5) return;
            _refit.Stop();
            if (e.PreviousSize.Width == 0) Show(_doc);
            else _refit.Start();
        };
        _refit.Tick += (_, _) => { _refit.Stop(); if (_doc != null && Math.Abs(FontFor(ActualWidth) - _ls) > 1.5) Show(_doc); };
    }

    readonly DispatcherTimer _refit = new() { Interval = TimeSpan.FromMilliseconds(250) };

    readonly StackPanel _loading = new() { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Width = 260, Visibility = Visibility.Collapsed };
    readonly TextBlock _loadingText = new() { FontSize = 13, Margin = new Thickness(2, 14, 0, 0) };
    readonly TranslateTransform _shine = new(-1, 0);
    readonly GradientStop _shDim0 = new(Colors.Transparent, 0.3), _shLit = new(Colors.Transparent, 0.5), _shDim1 = new(Colors.Transparent, 0.7);
    bool _shining;

    StackPanel LoadingPanel()
    {
        var sheen = new LinearGradientBrush(new GradientStopCollection { _shDim0, _shLit, _shDim1 }, new Point(0, 0), new Point(1, 0)) { RelativeTransform = _shine };
        foreach (var w in new[] { 220.0, 168, 246 })
            _loading.Children.Add(new Border { Width = w, Height = 18, CornerRadius = new CornerRadius(9), Margin = new Thickness(0, 7, 0, 7), HorizontalAlignment = HorizontalAlignment.Left, Background = sheen });
        _loadingText.SetResourceReference(TextBlock.ForegroundProperty, "FgA3");
        _loading.Children.Add(_loadingText);
        return _loading;
    }

    // ───────── scrollbar: a slim thumb like the app's others; shows on hover and while scrolling, can be dragged ─────────

    readonly Border _bar = new() { Width = 4, CornerRadius = new CornerRadius(3), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 0, 4, 0), Opacity = 0, Cursor = Cursors.Arrow };
    readonly TranslateTransform _barY = new();
    readonly DispatcherTimer _barHide = new() { Interval = TimeSpan.FromSeconds(1.2) };
    readonly DispatcherTimer _roll = new(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(33) };
    double _dragFrom = double.NaN, _dragScroll;

    Border Scrollbar()
    {
        _bar.RenderTransform = _barY;
        _bar.SetResourceReference(Border.BackgroundProperty, "FgA3");
        _scroll.Changed += (_, _) => PlaceBar(); // follows the springs without a frame hook of its own
        SizeChanged += (_, _) => PlaceBar();
        _stack.SizeChanged += (_, _) => PlaceBar();
        MouseEnter += (_, _) => ShowBar(true);
        MouseLeave += (_, _) => { if (double.IsNaN(_dragFrom)) ShowBar(false); };
        _barHide.Tick += (_, _) => { _barHide.Stop(); if (!IsMouseOver && double.IsNaN(_dragFrom)) ShowBar(false); };
        _bar.MouseEnter += (_, _) => Motion.Animate(_bar, WidthProperty, 8, Spring.Snappy);
        _bar.MouseLeave += (_, _) => { if (double.IsNaN(_dragFrom)) Motion.Animate(_bar, WidthProperty, 4, Spring.Snappy); };
        _bar.MouseLeftButtonDown += (_, e) => { _dragFrom = e.GetPosition(this).Y; _dragScroll = _scroll.Y; _bar.CaptureMouse(); e.Handled = true; };
        _bar.MouseMove += (_, e) =>
        {
            if (double.IsNaN(_dragFrom)) return;
            double content = _stack.ActualHeight, view = ActualHeight, travel = view - _bar.Height;
            if (travel <= 0) return;
            _manualUntil = DateTime.Now.AddSeconds(3); // reading ahead, as with the wheel
            Motion.Set(_scroll, TranslateTransform.YProperty, Math.Clamp(_dragScroll - (e.GetPosition(this).Y - _dragFrom) * (content - view) / travel, -(content - view), 0));
        };
        _bar.MouseLeftButtonUp += (_, e) =>
        {
            _dragFrom = double.NaN;
            _bar.ReleaseMouseCapture();
            if (!_bar.IsMouseOver) Motion.Animate(_bar, WidthProperty, 4, Spring.Snappy);
            if (!IsMouseOver) ShowBar(false);
            e.Handled = true;
        };
        return _bar;
    }

    void ShowBar(bool on) => Motion.Animate(_bar, OpacityProperty, on && _doc != null && _stack.ActualHeight > ActualHeight ? 0.75 : 0, Spring.Smooth);

    void PlaceBar()
    {
        double content = _stack.ActualHeight, view = ActualHeight;
        if (content <= view || view <= 0) return;
        _bar.Height = Math.Max(32, view * view / content);
        var y = Math.Clamp(-_scroll.Y, 0, content - view) / (content - view) * (view - _bar.Height);
        if (Math.Abs(_barY.Y - y) > 0.5) _barY.Y = y;
    }

    /// <summary>The line being sung at <paramref name="t"/> (or just sung) and the one after it, for the miniplayer.</summary>
    public (LyricLine? Now, string? Next) LinesAt(double t)
    {
        if (_doc is not { Synced: true } doc) return (null, null);
        var lines = doc.Lines;
        var i = Array.FindLastIndex(lines, l => l.Start <= t + Lead);
        var now = i >= 0 && t < Math.Max(lines[i].End, lines[i].Start + 2) + 1.5 ? lines[i] : null;
        var next = i + 1 < lines.Length ? lines[i + 1].Text : null;
        return (now, next);
    }

    public bool HasLyrics => _doc != null;

    public (bool Word, bool On)? Singing()
    {
        if (_doc is not { Synced: true } doc || Clock == null || !IsVisible) return null;
        var t = Clock();
        bool words = false, on = false;
        foreach (var line in doc.Lines)
        {
            words |= line.Words.Length > 0;
            if (t < line.Start || t >= line.End) continue;
            if (line.Words.Length == 0) on = true;
            foreach (var s in line.Words) on |= t >= s.Start && t < s.End;
            foreach (var s in line.Background) on |= t >= s.Start && t < s.End;
        }
        return (words, on);
    }
    internal LyricsDoc? Doc => _doc;
    internal string Message => _message.Text;

    /// <summary>Light mode switched: the blur of every line is worked out again on the next frame.</summary>
    public void Reblur() => _blurFor = -2;

    /// <summary>
    /// Animation style: Spicy (springs, glow, blur); Focus (the current line in front, the others back and blurred); the word
    /// styles Jump, Wave, Rise, Neon, Bloom, Shimmer, Bounce, Cascade, Aurora, Typewriter, Swing and Ripple (transforms and the
    /// fill only, no effect per word; Neon and Bloom glow once per line); Karaoke (fill only) or Line by line.
    /// </summary>
    string _style = "Spicy";
    bool Light => Motion.Lite || _style is not ("Spicy" or "Focus");
    bool Slow => Motion.Lite || _style is "Karaoke" or "Line by line"; // 30 updates a second are enough for a plain fill
    bool Lettered => _style is "Wave" or "Cascade" or "Typewriter"; // every word as letters, not only long notes

    /// <summary>The style, font or color setting changed: the lines are built again.</summary>
    public void Restyle()
    {
        ApplyAlign();
        if (_doc != null) Show(_doc);
        else if (_loading.Visibility == Visibility.Visible) TintShimmer();
    }

    // every lyrics view (the pane, the remote, the Spotify lyrics window) follows the settings. "lyrics.font" itself is
    // only the settings row: the font a style uses is "lyrics.font.<style>", which the player writes from it
    void OnSetting(string key)
    {
        if (key == "lyrics.color") Recolor();
        else if (key is "*" or "lyrics.style" or "lyrics.align" or "lyrics.translation" || key.StartsWith("lyrics.font.")) Restyle();
    }

    /// <summary>The song's cover: with "From the cover" the sung words take its color.</summary>
    public void SetCover(BitmapSource? cover)
    {
        _cover = cover;
        if (_doc != null && _accent == null && Settings.Str("lyrics.color") == "From the cover") Recolor();
    }

    void Tones()
    {
        var fg = Fg ?? (TryFindResource("FgA0") is SolidColorBrush b ? b.Color : Colors.White);
        var accent = TryFindResource("Accent") is SolidColorBrush ac ? ac.Color : Colors.Orange;
        var (main, other) = _cover != null ? SceneView.Palette(_cover, accent) : (accent, accent);
        var dark = Luminance(fg) > 0.5;
        var fromCover = Settings.Str("lyrics.color") == "From the cover";
        _tone = _accent is { } tint ? Readable(tint, dark) : fromCover ? Readable(main, dark) : fg;
        _edgeTone = _accent != null ? _tone : Readable(fromCover ? other : main, dark);
        _fg = _accent != null ? Mix(fg, _tone, 0.5) : fg;
        _glow = _accent != null || fromCover ? _tone : fg;
        _glowOk = dark;
    }

    /// <summary>Only the colors changed (text color, accent, cover): the lines keep their place and are painted again.</summary>
    public void Recolor()
    {
        if (_doc == null || _style == "Aurora" || _style != Settings.Str("lyrics.style")) { Restyle(); return; }
        Tones();
        foreach (var lv in _lines)
        {
            foreach (var p in lv.Parts)
            {
                Tint(p);
                if (p.Letters != null) foreach (var l in p.Letters) Tint(l);
            }
            if (lv.Tr != null) lv.Tr.Foreground = new SolidColorBrush(WithAlpha(0.6));
        }
        if (_neon?.Root.Child.Effect is DropShadowEffect n) n.Color = _style == "Bloom" ? _edgeTone : _accent ?? (TryFindResource("Accent") is SolidColorBrush a ? a.Color : Colors.Orange);
    }

    void Tint(Part p)
    {
        if (p.E0 == null) return;
        p.E0.Color = Color.FromArgb(p.E0.Color.A, _tone.R, _tone.G, _tone.B);
        p.Dim = p.Dot ? p.E0.Color : Color.FromArgb(p.Dim.A, _fg.R, _fg.G, _fg.B);
        if (p.Glint) { p.EM!.Color = WithAlpha(1); p.E1!.Color = p.E0.Color; }
        else { p.EM!.Color = _style == "Bloom" ? _edgeTone : p.E0.Color; p.E1!.Color = p.Dim; }
        if (p.El.Effect is DropShadowEffect g) g.Color = _glow;
        p.Go = double.NaN;
    }

    static bool Rtl(string? s)
    {
        if (s == null) return false;
        foreach (var c in s)
        {
            if (c is >= '֐' and <= 'ࣿ' or >= 'יִ' and <= '﷿' or >= 'ﹰ' and <= 'ﻼ') return true;
            if (char.IsLetter(c)) return false;
        }
        return false;
    }

    /// <summary>The font chosen for this style (each style keeps its own); null: the app's.</summary>
    static FontFamily? FontOf(string style) =>
        Settings.Str("lyrics.font." + style) is { Length: > 0 } f && f != "Default" ? new FontFamily(f) : null;

    /// <summary>
    /// A color with its lightness moved until it stands out from the background by 7:1 (dark backgrounds get a light tone,
    /// light ones a dark tone), so a dark or pale cover still gives readable words.
    /// </summary>
    public static Color Readable(Color c, bool darkBackground)
    {
        var bg = darkBackground ? 0.012 : 0.9; // the luminance of Pylon's dark / light backgrounds
        var (h, s, l) = Hsl(c);
        for (var k = 0; k < 60; k++)
        {
            var x = FromHsl(h, s, l);
            var y = Luminance(x);
            if ((Math.Max(y, bg) + 0.05) / (Math.Min(y, bg) + 0.05) >= 7) return x;
            l = Math.Clamp(l + (darkBackground ? 0.02 : -0.02), 0, 1);
        }
        return darkBackground ? Colors.White : Colors.Black;
    }

    static double Luminance(Color c)
    {
        static double Lin(byte v) { var x = v / 255.0; return x <= 0.03928 ? x / 12.92 : Math.Pow((x + 0.055) / 1.055, 2.4); }
        return 0.2126 * Lin(c.R) + 0.7152 * Lin(c.G) + 0.0722 * Lin(c.B);
    }

    static (double H, double S, double L) Hsl(Color c)
    {
        double r = c.R / 255.0, g = c.G / 255.0, b = c.B / 255.0, max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b)), l = (max + min) / 2, d = max - min;
        if (d == 0) return (0, 0, l);
        var h = max == r ? (g - b) / d % 6 : max == g ? (b - r) / d + 2 : (r - g) / d + 4;
        return ((h * 60 + 360) % 360, d / (1 - Math.Abs(2 * l - 1)), l);
    }

    static Color FromHsl(double h, double s, double l)
    {
        double c = (1 - Math.Abs(2 * l - 1)) * s, x = c * (1 - Math.Abs(h / 60 % 2 - 1)), m = l - c / 2;
        var (r, g, b) = h < 60 ? (c, x, 0.0) : h < 120 ? (x, c, 0.0) : h < 180 ? (0.0, c, x) : h < 240 ? (0.0, x, c) : h < 300 ? (x, 0.0, c) : (c, 0.0, x);
        return Color.FromRgb((byte)Math.Round((r + m) * 255), (byte)Math.Round((g + m) * 255), (byte)Math.Round((b + m) * 255));
    }

    static double FontFor(double width) => Math.Clamp(width * 0.07, 30, 56);

    readonly StackPanel _messageActions = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center,
        VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(12, 12, 12, 24) };

    public void MessageActions(Action retry, Action search)
    {
        if (!Children.Contains(_messageActions)) Children.Add(_messageActions);
        _messageActions.Children.Clear();
        foreach (var (label, run) in new (string, Action)[] { ("Retry", retry), ("Find Lyrics", search) })
        {
            var button = new Button { Content = L.T(label), Margin = new Thickness(4), Padding = new Thickness(12, 8, 12, 8) };
            button.SetResourceReference(StyleProperty, "SecondaryButton");
            button.Click += (_, _) => run();
            _messageActions.Children.Add(button);
        }
        _messageActions.Visibility = Visibility.Visible;
        RetryAction = retry;
        Shown?.Invoke();
    }

    public void ShowMessage(string text)
    {
        _messageActions.Visibility = Visibility.Collapsed;
        RetryAction = null;
        _doc = null;
        _lines.Clear();
        _stack.Children.Clear();
        _message.Text = text;
        var loading = text == L.T("Looking for lyrics…");
        _message.Visibility = loading ? Visibility.Collapsed : Visibility.Visible;
        _loading.Visibility = loading ? Visibility.Visible : Visibility.Collapsed;
        if (loading)
        {
            TintShimmer();
            _loadingText.Text = text;
        }
        Hook();
        Shown?.Invoke();
    }

    void TintShimmer()
    {
        var c = Fg ?? (TryFindResource("FgA0") is SolidColorBrush b ? b.Color : Colors.White);
        _shDim0.Color = _shDim1.Color = Color.FromArgb(26, c.R, c.G, c.B);
        _shLit.Color = Color.FromArgb(80, c.R, c.G, c.B);
    }

    public void Show(LyricsDoc doc)
    {
        _messageActions.Visibility = Visibility.Collapsed;
        RetryAction = null;
        _doc = doc;
        _refit.Stop();
        _snap = true;
        _neon = null;
        _style = Settings.Str("lyrics.style");
        _lines.Clear();
        _stack.Children.Clear();
        _message.Visibility = Visibility.Collapsed;
        _loading.Visibility = Visibility.Collapsed;
        // the sung color: the text's own, or the cover's main tone made readable; Bloom's rim and the glows: the cover's
        // other tone (its main one when the words keep the text color), else the accent
        Tones();
        _font = FontOf(_style);
        (_mid, _edge) = _style switch { "Bloom" => (0.14, 0.34), "Focus" => (0.0, 0.6), _ => (0.0, 0.2) };
        _lineNo = 0;
        _ls = FontFor(ActualWidth > 0 ? ActualWidth : 600);

        _stack.Children.Add(new Border { Height = 40 });
        double prevEnd = 0;
        foreach (var line in doc.Lines)
        {
            var (a, z) = Range(line);
            if (doc.Synced && a - prevEnd >= GapDots) Add(Dots(prevEnd, a, line.Opposite, Rtl(line.Text)));
            Add(Build(line, doc.Synced, a, z));
            prevEnd = Math.Max(prevEnd, z);
        }
        var credit = new TextBlock { FontSize = 13, Margin = new Thickness(12, 28, 12, 0), TextWrapping = TextWrapping.Wrap };
        credit.SetResourceReference(TextBlock.ForegroundProperty, "FgA3");
        credit.Inlines.Add(new System.Windows.Documents.Run(L.T("Lyrics:") + " "));
        var parts = doc.Credits ?? [(doc.Source, null)];
        for (var k = 0; k < parts.Count; k++)
        {
            if (k > 0) credit.Inlines.Add(new System.Windows.Documents.Run("  ·  "));
            var (text, url) = parts[k];
            if (url == null) { credit.Inlines.Add(new System.Windows.Documents.Run(text)); continue; }
            // the provider asks for its name and the uploader / maker to be shown and linked wherever the lyrics are
            var link = new System.Windows.Documents.Hyperlink(new System.Windows.Documents.Run(text)) { NavigateUri = new Uri(url), Cursor = Cursors.Hand };
            link.SetResourceReference(System.Windows.Documents.TextElement.ForegroundProperty, "FgA2");
            link.RequestNavigate += (_, e) => { Process.Start(new ProcessStartInfo(e.Uri.AbsoluteUri) { UseShellExecute = true }); e.Handled = true; };
            credit.Inlines.Add(link);
        }
        _stack.Children.Add(credit);
        _stack.Children.Add(new Border { Height = 400 }); // room to scroll the last line up
        Motion.Set(_scroll, TranslateTransform.YProperty, 0);
        _target = null;
        _blurFor = -2;
        Hook();
        if (doc.Synced) { _lastFrame = double.NaN; Update(); _lastFrame = double.NaN; }
        else foreach (var lv in _lines) { lv.Root.Opacity = 0.9; foreach (var p in lv.Parts) { Fill(p, 1); if (p.Letters != null) foreach (var l in p.Letters) Fill(l, 1); } }
        Shown?.Invoke();

        void Add(LineView lv) { _lines.Add(lv); _stack.Children.Add(lv.Root); }
    }

    static Color Mix(Color a, Color b, double k) =>
        Color.FromRgb((byte)(a.R + (b.R - a.R) * k), (byte)(a.G + (b.G - a.G) * k), (byte)(a.B + (b.B - a.B) * k));

    /// <summary>A line's time span: its own, widened by any word (background vocals may run past it).</summary>
    static (double A, double B) Range(LyricLine l)
    {
        var words = l.Words.Concat(l.Background).ToArray();
        return words.Length == 0 ? (l.Start, l.End) : (Math.Min(l.Start, words.Min(w => w.Start)), Math.Max(l.End, words.Max(w => w.End)));
    }

    double IdleZoom => _style == "Focus" ? 0.9 : 0.95;

    LineView Shell(Panel content, bool opposite, bool rtl, Action click)
    {
        var blur = new BlurEffect { Radius = 0, RenderingBias = RenderingBias.Performance };
        var root = new Border
        {
            Child = content, Padding = _plate != null ? new Thickness(_ls * 0.3, _ls * 0.12 + 3, _ls * 0.3, _ls * 0.12 + 3) : new Thickness(12, _ls * 0.12, 12, _ls * 0.12), Background = _plate ?? Brushes.Transparent,
            CornerRadius = new CornerRadius(_plate != null ? 10 : 0), Margin = new Thickness(0, _plate != null ? 2 : 0, 0, _plate != null ? 2 : 0),
            HorizontalAlignment = Side(opposite),
        };
        if (rtl) root.FlowDirection = FlowDirection.RightToLeft;
        var lv = new LineView { Root = root, Blur = blur };
        if (_style is "Focus" or "Spicy" && _doc?.Synced == true)
        {
            lv.Zoom = new ScaleTransform(IdleZoom, IdleZoom);
            root.RenderTransformOrigin = Origin(opposite);
            root.RenderTransform = lv.Zoom;
        }
        if (_doc?.Synced == true)
        {
            root.Cursor = Cursors.Hand;
            root.Effect = blur;
            root.MouseEnter += (_, _) => { lv.Hover = true; _blurFor = -2; lv.State = -1; };
            root.MouseLeave += (_, _) => { lv.Hover = false; _blurFor = -2; lv.State = -1; };
            root.MouseLeftButtonUp += (_, e) => { _manualUntil = DateTime.MinValue; click(); e.Handled = true; };
        }
        return lv;
    }

    LineView Build(LyricLine line, bool synced, double a, double z)
    {
        var align = Side(line.Opposite);
        var panel = new StackPanel { HorizontalAlignment = align };
        var rtl = Rtl(line.Text);
        var lv = Shell(panel, line.Opposite, rtl, () => Seek?.Invoke(line.Start));
        _lineNo++;
        lv.Line = line;
        lv.A = a;
        lv.B = z;
        if (line.Words.Length > 0 || line.Background.Length > 0)
        {
            if (line.Words.Length > 0)
            {
                var (ga, ge) = _style == "Spicy" ? (0.94, 0.5) : (Sung, Unsung);
                panel.Children.Add(Words(line.Words, _ls, FontWeights.Bold, ga, ge, align, lv, rtl));
            }
            if (line.Background.Length > 0)
            {
                // background vocals: smaller and fainter, word by word like the lead (also when they are the whole line)
                var bg = Words(line.Background, _ls * 0.75, FontWeights.SemiBold, BgSung, BgUnsung, align, lv, rtl);
                if (line.Words.Length > 0) bg.Margin = new Thickness(0, -_ls * 0.1, 0, 0);
                panel.Children.Add(bg);
            }
        }
        else
        {
            // line-synced (LRC) or unsynced: the whole line lights up when it starts
            var p = Text(line.Text, _ls, FontWeights.Bold, Sung, Unsung);
            ((TextBlock)p.El).TextWrapping = TextWrapping.Wrap;
            ((TextBlock)p.El).TextAlignment = TextSide(line.Opposite);
            p.A = p.B = line.Start;
            p.Plain = true;
            if (synced && _style == "Spicy")
            {
                p.B = line.End;
                p.Vert = true;
                var gb = (LinearGradientBrush)((TextBlock)p.El).Foreground;
                gb.StartPoint = new Point(0, 0);
                gb.EndPoint = new Point(0, 1);
            }
            panel.Children.Add(p.El);
            lv.Parts.Add(p);
        }
        if (line.Translation != null && Settings.Bool("lyrics.translation"))
        {
            var flip = Rtl(line.Translation) != rtl;
            panel.Children.Add(lv.Tr = new TextBlock
            {
                Text = line.Translation, FontSize = _ls * 0.5, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap, FontFamily = _font ?? System.Windows.Documents.TextElement.GetFontFamily(this),
                Foreground = new SolidColorBrush(WithAlpha(0.6)), Margin = new Thickness(0, _ls * 0.08, 0, 0),
                TextAlignment = TextSide(line.Opposite != flip),
            });
            if (flip) lv.Tr.FlowDirection = rtl ? FlowDirection.LeftToRight : FlowDirection.RightToLeft;
        }
        return lv;
    }

    RowWrap Words(Syllable[] words, double size, FontWeight weight, double ga, double ge, HorizontalAlignment align, LineView lv, bool rtl)
    {
        var wrap = new RowWrap { HorizontalAlignment = align, Align = align };
        int total = 0, before = 0; // the word (a run of joined syllables) this one belongs to: its letters, and those ahead of this syllable
        RowWrap? group = null;
        for (var i = 0; i < words.Length; i++)
        {
            var s = words[i];
            if (i == 0 || !words[i - 1].Joined)
            {
                total = 0;
                before = 0;
                for (var j = i; j < words.Length; j++) { total += words[j].Text.Length; if (!words[j].Joined) break; }
                group = s.Joined ? new RowWrap { Align = align } : null;
                if (group != null) wrap.Children.Add(group);
            }
            var split = _style == "Spicy" && total > words[i].Text.Length;
            var tail = s.Joined ? "" : " ";
            Part w;
            var isLong = s.End - s.Start >= LetterMin;
            // Aurora: the sung color drifts along the line, word by word, and a little from line to line
            Color? hue = _style == "Aurora" ? Shift(_edgeTone, (22 * i + 14 * _lineNo) % 90 - 45) : null; // within 45° of the cover's tone
            if ((isLong || Lettered) && s.Text.Length > 0 && !rtl)
            {
                // long syllable (or any word in Wave): the letters share its time, a long one ending a little early
                var row = new StackPanel { Orientation = Orientation.Horizontal };
                double b = isLong ? s.End - LetterEarly : s.End, step = (b - s.Start) / s.Text.Length;
                var letters = s.Text.Select((ch, k) =>
                {
                    var l = Text(ch.ToString(), size, weight, ga, ge, hue);
                    if (split) l.Pos = 2 * (before + k + 0.5) / total - 1;
                    l.A = s.Start + k * step;
                    l.B = s.Start + (k + 1) * step;
                    row.Children.Add(l.El);
                    return l;
                }).ToArray();
                if (tail.Length > 0) row.Children.Add(new TextBlock { Text = tail, FontSize = size, FontWeight = weight, FontFamily = _font ?? System.Windows.Documents.TextElement.GetFontFamily(this) });
                w = new Part { El = row, A = s.Start, B = b, Letters = letters };
                Transforms(w);
            }
            else
            {
                w = Text(s.Text + tail, size, weight, ga, ge, hue);
                w.A = s.Start;
                w.B = s.End;
                if (split) w.Pos = 2 * (before + s.Text.Length / 2.0) / total - 1;
            }
            before += s.Text.Length;
            (group?.Children ?? wrap.Children).Add(w.El);
            lv.Parts.Add(w);
        }
        return wrap;
    }

    /// <summary>
    /// A word or letter: sung color left of the fill point, the edge stop (Bloom's colored rim; otherwise the sung color
    /// itself), then the not-yet color.
    /// </summary>
    Part Text(string text, double size, FontWeight weight, double ga, double ge, Color? sung = null)
    {
        var tone = sung ?? _tone;
        var e0 = new GradientStop(Color.FromArgb((byte)(ga * 255), tone.R, tone.G, tone.B), -_edge);
        var em = new GradientStop(_style == "Bloom" ? _edgeTone : e0.Color, -_edge + _mid);
        var e1 = new GradientStop(WithAlpha(ge), 0);
        var tb = new TextBlock
        {
            Text = text, FontSize = size, FontWeight = weight, LineHeight = size * 1.1818, LineStackingStrategy = LineStackingStrategy.BlockLineHeight,
            Foreground = new LinearGradientBrush(new GradientStopCollection { e0, em, e1 }, new Point(0, 0), new Point(1, 0)),
        };
        if (_font != null) tb.FontFamily = _font;
        var p = new Part { El = tb, E0 = e0, EM = em, E1 = e1, Dim = e1.Color };
        Transforms(p);
        return p;
    }

    static void Transforms(Part p)
    {
        p.El.RenderTransformOrigin = new Point(0.5, 0.5);
        p.El.RenderTransform = new TransformGroup { Children = { p.Scale, p.Turn, p.Lift } };
    }

    Color WithAlpha(double a) => Color.FromArgb((byte)(a * 255), _fg.R, _fg.G, _fg.B);

    /// <summary>The same color turned around the color wheel, as readable as before.</summary>
    Color Shift(Color c, double degrees)
    {
        var (h, s, l) = Hsl(c);
        return Readable(FromHsl(((h + degrees) % 360 + 360) % 360, Math.Max(s, 0.55), l), Luminance(_fg) > 0.5);
    }

    /// <summary>Three dots filling a long gap, each taking a third of it; they shrink away just before the singing resumes.</summary>
    LineView Dots(double a, double b, bool opposite, bool rtl)
    {
        var group = new StackPanel { Orientation = Orientation.Horizontal, RenderTransformOrigin = Origin(opposite) };
        var scale = new ScaleTransform(1, 1);
        group.RenderTransform = scale;
        var lv = Shell(group, opposite, rtl, () => Seek?.Invoke(a));
        lv.A = a;
        lv.B = b;
        lv.DotGroup = scale;
        lv.Root.Visibility = Visibility.Collapsed;
        double T = b - a;
        double[] ends = [a + T / 3 - DotPad / 3, a + 2 * T / 3 - 2 * DotPad / 3, b - DotPad];
        for (var k = 0; k < 3; k++)
        {
            var dot = Text("•", _ls * 1.3, FontWeights.Bold, Sung, Sung);
            dot.E1!.Color = dot.Dim = dot.E0!.Color;
            dot.El.Margin = new Thickness(0, 0, _ls * 0.12, 0);
            ((TextBlock)dot.El).LineHeight = _ls * 0.9;
            dot.A = k == 0 ? a : ends[k - 1];
            dot.B = ends[k];
            dot.Dot = true;
            group.Children.Add(dot.El);
            lv.Parts.Add(dot);
        }
        return lv;
    }

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        if (_doc == null) return;
        // reading ahead: scroll freely, the view returns to the singer after a few seconds
        _manualUntil = DateTime.Now.AddSeconds(3);
        ShowBar(true);
        _barHide.Stop();
        _barHide.Start();
        var max = Math.Max(0, _stack.ActualHeight - (ActualHeight - _inset));
        Motion.Animate(_scroll, TranslateTransform.YProperty, Math.Clamp(_scroll.Y + e.Delta * 0.8, -max, (ActualHeight - _inset) / 2), Spring.Snappy);
        e.Handled = true;
    }

    void Hook()
    {
        var shine = _loading.Visibility == Visibility.Visible && IsVisible && Motion.Enabled && !Motion.SleepsFor(this);
        if (shine != _shining)
        {
            _shining = shine;
            _shine.BeginAnimation(TranslateTransform.XProperty, shine ? new DoubleAnimation(-1, 1, TimeSpan.FromSeconds(1.6)) { RepeatBehavior = RepeatBehavior.Forever, EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut } } : null);
        }
        var roll = IsVisible && _doc is { Synced: false } && Clock != null && Length != null && !Motion.SleepsFor(this);
        if (roll != _roll.IsEnabled) { _lastFrame = double.NaN; _roll.IsEnabled = roll; }
        var on = IsVisible && _doc is { Synced: true } && !Motion.SleepsFor(this);
        if (on == _hooked) return;
        _hooked = on;
        _lastFrame = double.NaN;
        if (on) { _snap = true; _target = null; _bottom = _bottomGoal; CompositionTarget.Rendering += Tick; }
        else CompositionTarget.Rendering -= Tick;
    }

    // 60 updates a second look the same as 180 and cost a third: Rendering fires at the monitor's rate
    void Tick(object? sender, EventArgs e)
    {
        var rt = ((RenderingEventArgs)e).RenderingTime.TotalSeconds;
        if (rt == _lastRt) return;
        _lastRt = rt;
        if (rt - _lastFrame < (Slow ? 1 / 31.0 : 1 / 62.0) * 0.75) return;
        Update(rt);
    }

    void Roll(double now)
    {
        var dt = double.IsNaN(_lastFrame) ? 0 : Math.Min(0.25, now - _lastFrame);
        _lastFrame = now;
        var length = Length?.Invoke() ?? 0;
        if (length <= 0 || Clock == null || _bar.IsMouseCaptured || DateTime.Now < _manualUntil) return;
        var max = Math.Max(0, _stack.ActualHeight - 400 - (ActualHeight - _inset));
        var goal = -max * Math.Clamp((Clock() / length - 0.05) / 0.88, 0, 1);
        if (Math.Abs(goal - _scroll.Y) < 0.05) return;
        Motion.Set(_scroll, TranslateTransform.YProperty, _scroll.Y + (goal - _scroll.Y) * (1 - Math.Exp(-dt / 0.3)));
    }

    double _lastRt = -1;

#if DEBUG
    internal void DebugFrame() => Update();
#endif

    public string DebugState() => $"bar={_bar.Opacity:0.00}/{_bar.Height:0}@{_barY.Y:0} target={_lines.IndexOf(_target!)} scrollY={_scroll.Y:0} height={ActualHeight:0} stack={_stack.ActualHeight:0} lines={_lines.Count} " +
        string.Join(" ", _lines.Take(16).Select((l, i) => $"{i}:{VisualTreeHelper.GetOffset(l.Root).Y:0} st={l.State} op={l.Root.Opacity:0.00}/{l.Root.Child.Opacity:0.00} blur={l.Blur.Radius:0.0}"));

    bool _snap; // the next placement jumps instead of gliding (fresh lyrics, or rebuilt for a new width)

    void Update(double now = double.NaN)
    {
        if (_doc == null || Clock == null) return;
        var t = Clock() + Lead;
        if (double.IsNaN(now)) now = _clock.Elapsed.TotalSeconds;
        var dt = double.IsNaN(_lastFrame) ? 0.016 : Math.Clamp(now - _lastFrame, 0, 0.25);
        _lastFrame = now;
        if (_bottom != _bottomGoal) _bottom = _snap || Math.Abs(_bottomGoal - _bottom) < 0.5 ? _bottomGoal : _bottom + (_bottomGoal - _bottom) * (1 - Math.Exp(-dt / 0.075));
        var h = ActualHeight - _bottom;
        var fadeBy = Math.Clamp(h / 2, 24, 70);

        // the line being sung (the first one, if lines overlap), else the last one started
        var cur = _lines.FindIndex(l => t >= l.A && t < l.B);
        if (cur < 0) cur = _lines.FindLastIndex(l => l.A <= t);

        for (var i = 0; i < _lines.Count; i++)
        {
            var lv = _lines[i];
            var state = t < lv.A ? 0 : t >= lv.B ? 2 : 1;
            if (lv.DotGroup != null)
            {
                lv.Root.Visibility = state == 1 ? Visibility.Visible : Visibility.Collapsed; // collapsed unless it's their turn
                var hide = state == 1 && t > lv.B - DotHide;
                if (hide != lv.Hidden)
                {
                    lv.Hidden = hide;
                    Motion.Animate(lv.DotGroup, ScaleTransform.ScaleXProperty, hide ? 0 : 1, hide ? Spring.Snappy : Spring.Smooth);
                    Motion.Animate(lv.DotGroup, ScaleTransform.ScaleYProperty, hide ? 0 : 1, hide ? Spring.Snappy : Spring.Smooth);
                }
            }
            if (state != lv.State)
            {
                if (state == 1 || lv.State == 1) _blurFor = -2;
                lv.State = state;
                var near = state == 1 || lv.Hover;
                Motion.Animate(lv.Root, OpacityProperty, near ? 1 : _style == "Focus" ? 0.32 : state == 2 ? 0.28 : 0.55, near || state != 2 ? Spring.Snappy : Leave);
                if (lv.Zoom != null) // Focus, Spicy: the current line steps forward, the rest back
                {
                    Motion.Animate(lv.Zoom, ScaleTransform.ScaleXProperty, near ? 1 : IdleZoom, near || state != 2 ? Spring.Smooth : Leave);
                    Motion.Animate(lv.Zoom, ScaleTransform.ScaleYProperty, near ? 1 : IdleZoom, near || state != 2 ? Spring.Smooth : Leave);
                }
            }

            // soft fade near the top and bottom edges. The line's place is read from layout every frame (a field read):
            // positions cached "after layout" went stale. When the first line was the collapsed intro dots (never arranged),
            // every line stayed at 0 after a rebuild and the fade hid them all
            var y = VisualTreeHelper.GetOffset(lv.Root).Y + _scroll.Y + _inset;
            var edge = Math.Clamp(Math.Min(y + lv.Root.ActualHeight, h - y) / fadeBy, 0, 1);
            var fade = edge * edge * (3 - 2 * edge);
            if (Math.Abs(lv.Root.Child.Opacity - fade) > 0.005) lv.Root.Child.Opacity = fade;

            var visible = y + lv.Root.ActualHeight > -200 && y < h + 200;
            // off-screen lines are settled once per state change, not repainted every frame
            if (visible) lv.Painted = -1;
            else if (lv.Painted == state) continue;
            else lv.Painted = state;
            foreach (var p in lv.Parts) Paint(p, t, dt, state == 1, visible);
        }

        if (cur != _blurFor)
        {
            _blurFor = cur;
            for (var k = 0; k < _lines.Count; k++)
            {
                var d = Math.Abs(k - cur);
                var line = _lines[k];
                var r = line.Hover || cur < 0 || d == 0 || line.State == 1 || Motion.Lite ? 0 : _style is "Spicy" or "Focus" ? Math.Min(BlurStep * d + (k < cur ? 0.6 : 0), 7) : Math.Min(0.8 * d, 3);
                // an attached effect renders the line off-screen every frame even at radius 0: only lines that are blurred
                // (or still un-blurring) carry it, and far lines are faint anyway
                if (d > 8)
                {
                    line.Root.Effect = null;
                    Motion.Set(line.Blur, BlurEffect.RadiusProperty, r);
                    continue;
                }
                if (d > 3 && !line.Hover && Math.Abs(line.Blur.Radius - r) <= 2)
                {
                    Motion.Set(line.Blur, BlurEffect.RadiusProperty, r);
                    line.Root.Effect = r > 0 ? line.Blur : null;
                    continue;
                }
                if (r > 0 || line.Blur.Radius > 0.05) line.Root.Effect = line.Blur;
                if (Math.Abs(line.Blur.Radius - r) > 0.05)
                    Motion.Animate(line.Blur, BlurEffect.RadiusProperty, r, Spring.Smooth, done: r == 0 ? () => { if (line.Blur.Radius < 0.05) line.Root.Effect = null; } : null);
                else if (r == 0) line.Root.Effect = null;
            }
            if (_style is "Neon" or "Bloom") Neon(cur >= 0 && _lines[cur].Line != null ? _lines[cur] : null);
        }

        // follow the song: the line about to be sung (slightly early), or the interlude dots, in the middle
        if (DateTime.Now < _manualUntil) return;
        var dots = cur >= 0 && _lines[cur].DotGroup != null && _lines[cur].State == 1 ? _lines[cur] : null;
        var next = dots ?? _lines.LastOrDefault(l => l.Line != null && l.A <= t + Look) ?? _lines.FirstOrDefault(l => l.Line != null);
        if (next == null || !next.Root.IsArrangeValid || next.Root.ActualHeight <= 0 || h <= 0) return;
        // lines sung together (a duet, overlapping timestamps): the middle of all of them, as long as they fit
        double top = VisualTreeHelper.GetOffset(next.Root).Y, bottom = top + next.Root.ActualHeight, view = h - _inset;
        if (dots == null)
            foreach (var o in _lines)
            {
                if (o == next || o.Line == null || o.State != 1 || Math.Min(o.B, next.B) - Math.Max(o.A, next.A) < 0.75 || !o.Root.IsArrangeValid) continue;
                var oy = VisualTreeHelper.GetOffset(o.Root).Y;
                var (t2, b2) = (Math.Min(top, oy), Math.Max(bottom, oy + o.Root.ActualHeight));
                if (b2 - t2 <= view) (top, bottom) = (t2, b2);
            }
        var goal = -((top + bottom) / 2 - view / 2);
        if (next != _target || _manualUntil != DateTime.MinValue || Math.Abs(goal - _goal) > 1)
        {
            _target = next;
            _manualUntil = DateTime.MinValue;
            _goal = goal;
            if (_snap) Motion.Set(_scroll, TranslateTransform.YProperty, _goal); // no swoop down from the top of the song
            else if (_style != "Spicy") Motion.Animate(_scroll, TranslateTransform.YProperty, _goal, Spring.Smooth);
            _snap = false;
        }
        if (_style != "Spicy" || Math.Abs(_goal - _scroll.Y) < 0.05) return;
        // Spicy: an exponential approach, a fixed share of the way each frame whatever the frame rate
        Motion.Set(_scroll, TranslateTransform.YProperty, _scroll.Y + (_goal - _scroll.Y) * (1 - Math.Exp(-dt * 1000 / 200)));
    }

    double _goal;

    LineView? _neon;

    /// <summary>Neon (and Bloom): one soft glow on the current line's text (one effect for the line, not one per word).</summary>
    void Neon(LineView? lv)
    {
        if (lv == _neon) return;
        if (_neon?.Root.Child is { Effect: DropShadowEffect old } was)
            Motion.Animate(old, DropShadowEffect.OpacityProperty, 0, Spring.Smooth, done: () => { if (old.Opacity < 0.01) was.Effect = null; });
        _neon = lv;
        if (lv == null || Motion.Lite) return;
        if (lv.Root.Child.Effect is not DropShadowEffect glow)
            lv.Root.Child.Effect = glow = new DropShadowEffect
            {
                ShadowDepth = 0, BlurRadius = _ls * 0.5, Opacity = 0, RenderingBias = RenderingBias.Performance,
                Color = _style == "Bloom" ? _edgeTone : _accent ?? (TryFindResource("Accent") is SolidColorBrush a ? a.Color : Colors.Orange),
            };
        Motion.Animate(glow, DropShadowEffect.OpacityProperty, _style == "Bloom" ? 0.55 : 0.85, Spring.Smooth);
    }

    static int StateOf(double t, double a, double b) => t < a ? 0 : t >= b ? 2 : 1;
    static double Prog(double t, double a, double b) => t <= a ? 0 : t >= b ? 1 : (t - a) / (b - a);
    double Lit(double t, double a, double b) => t < a ? -_edge : t >= b ? 1 : -_edge + (1 + _edge) * (t - a) / (b - a); // karaoke fill edge

    /// <summary>One frame of a word / letter / dot. Off-screen ones jump to where they belong instead of animating.</summary>
    void Paint(Part w, double t, double dt, bool active, bool visible)
    {
        int st = StateOf(t, w.A, w.B);
        double p = Prog(t, w.A, w.B), q = st == 1 ? p : st / 2.0; // rest = curve(0), sung = curve(1)
        if (w.Plain)
        {
            if (!w.Vert) { Fill(w, st == 0 ? -_edge : 1); return; }
            var pg = Springs(w, 1, 0, st == 1 ? 1 : 0, null, visible ? dt : 10, SpicyK).g;
            Fill(w, -VertEdge + (1 + VertEdge) * p, VertEdge);
            Glow(w, 6 + 6 * pg, active ? Math.Min(pg * 0.6, 1) : 0);
            return;
        }
        if (!visible) dt = 10; // settles at once
        if (w.Dot)
        {
            var (s, y, g, o) = Springs(w, DScale(q), DLift(q), DGlow(q), DOp(q), dt, DotK);
            Move(w, s, y * _ls);
            if (Changed(ref w.Op, o, 1e-3)) w.El.Opacity = o;
            Glow(w, 4 + 6 * g, g * 0.9);
            return;
        }
        if (_style != "Spicy")
        {
            // the other styles: at most one transform per word (per letter in Wave), no effects. Karaoke and Neon only
            // sweep the fill (Neon's glow is one per line); Line by line lights the whole line as it starts
            double? whole = null;
            switch (_style)
            {
                case "Line by line": whole = active || st == 2 ? 1 : -_edge; break;
                case "Bloom": // a colored rim runs through the word, which breathes a little while it's sung
                    var bl = Springs(w, st == 1 ? 1.045 : 1, 0, 0, null, dt, BloomK);
                    Move(w, bl.s, 0);
                    break;
                case "Bounce": // the word flashes in whole, hops, stretches up and springs back
                    var hit = st == 1 && t - w.A < 0.12;
                    var po = Springs(w, hit ? 0.9 : 1, hit ? -0.12 : 0, hit ? 1.18 : 1, null, dt, PopK);
                    if (Changed(ref w.Sc, po.s, 1e-3)) w.Scale.ScaleX = po.s;
                    if (Changed(ref w.Gb, po.g, 1e-3)) w.Scale.ScaleY = po.g; // the glow cache is free: these styles have none
                    if (Changed(ref w.Ly, po.y * _ls, 0.02)) w.Lift.Y = po.y * _ls;
                    whole = st == 0 ? -_edge : 1;
                    break;
                case "Swing": // the word tips as it's sung and swings back upright
                    var sw = Springs(w, 1, st == 1 ? -0.05 : 0, st == 1 && p < 0.35 ? -6 : 0, null, dt, SwingK);
                    Move(w, 1, sw.y * _ls);
                    if (Changed(ref w.Go, sw.g, 0.05)) w.Turn.Angle = sw.g;
                    break;
                case "Ripple": // a swell travels along the line with the singing, a word or two wide
                    double mid = (w.A + w.B) / 2, bump = Math.Exp(-Math.Pow((t - mid) / Math.Max(0.28, (w.B - w.A) / 2), 2));
                    Move(w, 1 + 0.09 * bump, -0.06 * bump * _ls);
                    break;
                case "Aurora": // each word in its own shade of the cover, lifted while it's sung
                    var au = Springs(w, 1, st == 1 ? -0.05 : 0, 0, null, dt, BloomK);
                    Move(w, 1, au.y * _ls);
                    break;
                case "Shimmer" when st == 2 && t - w.B < 0.7 && visible: // once sung, a glint passes over it
                    var band = -0.3 + 1.6 * (t - w.B) / 0.7;
                    if (w.Letters == null) Glint(w, band);
                    else for (var k = 0; k < w.Letters.Length; k++) Glint(w.Letters[k], band * w.Letters.Length - k);
                    return;
                case "Cascade" or "Typewriter" when w.Letters is { } cl: // letters rise into place / appear one by one
                    var type = _style == "Typewriter";
                    foreach (var l in cl)
                    {
                        var up = t >= l.A;
                        // Typewriter: on the line being sung, letters wait small and nearly invisible, then pop in
                        var c = Springs(l, up || !type || !active ? 1 : 0.6, up || type ? 0 : 0.22, 0, up ? 1 : type && active ? 0.06 : 0.3, visible ? dt : 10, type ? TypeK : CascadeK);
                        Move(l, c.s, c.y * _ls);
                        if (Changed(ref l.Op, c.o, 1e-3)) l.El.Opacity = Math.Clamp(c.o, 0, 1);
                        Fill(l, up ? 1 : -_edge);
                    }
                    return;
                case "Jump": // the word hops and grows a little as it's sung, and lands with a bounce
                    var j = Springs(w, JScale(q), JLift(q), 0, null, dt, JumpK);
                    Move(w, j.s, j.y * _ls);
                    break;
                case "Rise": // words float up from below and out of transparency, lit whole
                    var r = Springs(w, 1, st == 0 ? 0.22 : 0, 0, st == 0 ? 0.35 : 1, dt, RiseK);
                    Move(w, 1, r.y * _ls);
                    if (Changed(ref w.Op, r.o, 1e-3)) w.El.Opacity = Math.Clamp(r.o, 0, 1);
                    whole = st == 0 ? -0.2 : 1;
                    break;
                case "Wave" when w.Letters is { } ls: // a bump runs through the letters while the word is sung
                    const double W = 1.2;
                    var x = -2 * W + p * (ls.Length - 1 + 4 * W);
                    for (var k = 0; k < ls.Length; k++)
                        Move(ls[k], 1, st == 1 ? -0.1 * _ls * Math.Exp(-Math.Pow((k - x) / W, 2)) : 0);
                    break;
            }
            if (w.Letters == null) { Unglint(w); Fill(w, whole ?? Lit(t, w.A, w.B)); }
            else foreach (var l in w.Letters) { Unglint(l); Fill(l, whole ?? Lit(t, l.A, l.B)); }
            return;
        }
        var v = Springs(w, CScale(q), CLift(q), CGlow(q), null, dt, SpicyK);
        Move(w, v.s, v.y * _ls);
        if (w.Letters == null)
        {
            Push(w, st == 1, dt);
            Fill(w, st == 0 ? -0.2 : st == 2 ? 1 : -0.2 + 1.2 * p);
            Glow(w, 6 + 6 * v.g, active ? Math.Min(v.g * 0.6, 1) : 0);
            return;
        }
        var letters = w.Letters;
        var act = st == 1 ? Array.FindIndex(letters, l => t >= l.A && t < l.B) : -1;
        var ap = act >= 0 ? Prog(t, letters[act].A, letters[act].B) : 0;
        var ramp = Math.Clamp(w.B - w.A + LetterEarly - LetterMin, 0, 1); // the glow of a long word grows in from 1 s to full at 2 s
        for (var k = 0; k < letters.Length; k++)
        {
            var l = letters[k];
            var ls = StateOf(t, l.A, l.B);
            double s = LScale(0), y = LLift(0), g = CGlow(0), gp = -0.2;
            if (st == 2) { s = LScale(1); y = LLift(1); g = CGlow(1); gp = 1; }
            else if (st == 1)
            {
                if (act >= 0)
                {
                    // the sung letter swells, its neighbours follow with a steep falloff
                    double d = Math.Abs(k - act), f = 1 / (1 + Math.Pow(d, 2.8)), gf = 1 / (1 + d * 0.9);
                    s += (LScale(ap) - s) * f;
                    y += (LLift(ap) - y) * f;
                    g += (CGlow(ap) - g) * gf;
                }
                if (ls == 0) { s = LScale(0); y = LLift(0); g = CGlow(0); }
                else if (ls == 2 && act < 0) g = CGlow(0.2);
                gp = ls == 0 ? -0.2 : ls == 2 ? 1 : k == act ? -0.2 + 1.2 * Math.Sin(ap * Math.PI / 2) : -0.2;
            }
            var lv = Springs(l, s, y, g, null, visible ? dt : 10, SpicyK);
            Fill(l, gp);
            Move(l, lv.s, lv.y * _ls);
            Push(l, st == 1, visible ? dt : 10);
            Glow(l, 4 + 8 * lv.g * ramp, active ? Math.Min(lv.g * 0.8 * ramp, 1) : 0);
        }
    }

    /// <summary>Syllables of a split word: the active one pushes away from the word's middle (its left half to the left, its right half to the right) and springs back.</summary>
    static void Push(Part p, bool on, double dt)
    {
        if (double.IsNaN(p.Pos)) return;
        p.X ??= new Sp(0, 1.45, 0.4);
        p.X.G = on ? p.Pos * Spread * ((TextBlock)p.El).FontSize : 0;
        var x = p.X.Step(dt);
        if (Changed(ref p.Lx, x, 0.02)) p.Lift.X = x;
    }

    // springs (frequency Hz, damping ratio) for scale, lift, glow and opacity
    static readonly (double F, double D)[] SpicyK = [(0.88, 0.64), (1.45, 0.4), (1.18, 0.56), (1, 0.5)], DotK = [(0.7, 0.6), (1.25, 0.4), (1, 0.5), (1, 0.5)],
        JumpK = [(1.3, 0.35), (1.8, 0.3), (1, 0.5), (1, 0.5)], RiseK = [(1, 0.9), (1.2, 0.8), (1, 0.5), (1.1, 0.95)],
        BloomK = [(1.1, 0.5), (1.3, 0.55), (1, 0.5), (1, 0.5)], PopK = [(2.2, 0.3), (1.9, 0.35), (2.2, 0.3), (1, 0.5)],
        SwingK = [(1, 0.5), (1.4, 0.45), (1.6, 0.3), (1, 0.5)], CascadeK = [(1, 0.5), (1.6, 0.45), (1, 0.5), (1.4, 0.9)],
        TypeK = [(2.4, 0.55), (1, 0.5), (1, 0.5), (3, 0.9)];

    /// <summary>Shimmer's glint: the edge stop lights up and slides over the sung word.</summary>
    void Glint(Part p, double at)
    {
        if (p.E0 == null) return;
        if (!p.Glint) { p.Glint = true; p.EM!.Color = WithAlpha(1); p.E1!.Color = p.E0.Color; }
        p.Gp = double.NaN; // the plain fill sets its offsets again afterwards
        p.E0.Offset = at - 0.25;
        p.EM!.Offset = at;
        p.E1!.Offset = at + 0.25;
    }

    static void Unglint(Part p)
    {
        if (!p.Glint) return;
        p.Glint = false;
        p.EM!.Color = p.E0!.Color;
        p.E1!.Color = p.Dim;
        p.Gp = double.NaN;
    }

    static (double s, double y, double g, double o) Springs(Part p, double s, double y, double g, double? o, double dt, (double F, double D)[] k)
    {
        if (p.S == null) // start where it belongs: no jump after a rebuild
        {
            p.S = new Sp(s, k[0].F, k[0].D);
            p.Y = new Sp(y, k[1].F, k[1].D);
            p.G = new Sp(g, k[2].F, k[2].D);
            if (o is { } o0) p.O = new Sp(o0, k[3].F, k[3].D);
        }
        p.S.G = s; p.Y!.G = y; p.G!.G = g;
        if (p.O != null && o is { } og) p.O.G = og;
        return (p.S.Step(dt), p.Y.Step(dt), p.G.Step(dt), p.O?.Step(dt) ?? 1);
    }

    static bool Changed(ref double last, double v, double eps)
    {
        if (!double.IsNaN(last) && Math.Abs(last - v) <= eps) return false;
        last = v;
        return true;
    }

    static void Move(Part p, double scale, double lift)
    {
        if (Changed(ref p.Sc, scale, 1e-3)) { p.Scale.ScaleX = scale; p.Scale.ScaleY = scale; }
        if (Changed(ref p.Ly, lift, 0.02)) p.Lift.Y = lift;
    }

    /// <summary>Sung color left of <paramref name="gp"/>, the dim one from the edge width further on (gp −edge … 1 across the word).</summary>
    void Fill(Part p, double gp, double? edge = null)
    {
        if (p.E0 == null || !Changed(ref p.Gp, gp, 0.0005)) return;
        p.E0.Offset = gp;
        p.EM!.Offset = gp + (edge == null ? _mid : 0);
        p.E1!.Offset = gp + (edge ?? _edge);
    }

    const double VertEdge = 0.36;

    void Glow(Part p, double radius, double opacity)
    {
        radius *= 1.4;
        opacity = Math.Min(1, opacity * 1.5);
        if (!Changed(ref p.Go, opacity, 0.01) & !Changed(ref p.Gb, radius, 1.0)) return;
        if (opacity < 0.02 || Light || !_glowOk) { p.El.Effect = null; return; } // a glow is a shadow effect per word: the light styles skip it
        if (p.El.Effect is not DropShadowEffect glow)
            p.El.Effect = glow = new DropShadowEffect { ShadowDepth = 0, Color = _glow, RenderingBias = RenderingBias.Performance };
        glow.BlurRadius = radius * 1.5;
        glow.Opacity = opacity;
    }

    /// <summary>Natural cubic spline through the points (x ascending).</summary>
    static Func<double, double> Curve(params (double X, double Y)[] pts)
    {
        int n = pts.Length;
        double[] x = [.. pts.Select(p => p.X)], y = [.. pts.Select(p => p.Y)], m = new double[n], c = new double[n], d = new double[n];
        var h = new double[n - 1];
        for (var i = 0; i < n - 1; i++) h[i] = x[i + 1] - x[i];
        for (var i = 1; i < n - 1; i++) // tridiagonal solve for the second derivatives
        {
            double a = h[i - 1], b = 2 * (h[i - 1] + h[i]) - a * c[i - 1], r = 6 * ((y[i + 1] - y[i]) / h[i] - (y[i] - y[i - 1]) / h[i - 1]) - a * d[i - 1];
            c[i] = h[i] / b;
            d[i] = r / b;
        }
        for (var i = n - 2; i > 0; i--) m[i] = d[i] - c[i] * m[i + 1];
        return t =>
        {
            var i = 0;
            while (i < n - 2 && t > x[i + 1]) i++;
            double a = x[i + 1] - t, b = t - x[i], w = h[i];
            return (m[i] * a * a * a + m[i + 1] * b * b * b) / (6 * w) + (y[i] / w - m[i] * w / 6) * a + (y[i + 1] / w - m[i + 1] * w / 6) * b;
        };
    }
}

/// <summary>A WrapPanel whose rows sit left, centred or right, like wrapped text (WrapPanel keeps every row left).</summary>
sealed class RowWrap : Panel
{
    public HorizontalAlignment Align { get; set; }

    protected override Size MeasureOverride(Size available)
    {
        double width = 0, height = 0, rowW = 0, rowH = 0;
        foreach (UIElement c in InternalChildren)
        {
            c.Measure(new Size(available.Width, double.PositiveInfinity));
            var d = c.DesiredSize;
            if (rowW > 0 && rowW + d.Width > available.Width) { width = Math.Max(width, rowW); height += rowH; rowW = rowH = 0; }
            rowW += d.Width;
            rowH = Math.Max(rowH, d.Height);
        }
        return new Size(Math.Max(width, rowW), height + rowH);
    }

    protected override Size ArrangeOverride(Size final)
    {
        var kids = InternalChildren.Cast<UIElement>().ToList();
        double y = 0;
        for (var i = 0; i < kids.Count;)
        {
            int j = i;
            double rowW = 0, rowH = 0;
            while (j < kids.Count && (j == i || rowW + kids[j].DesiredSize.Width <= final.Width))
            {
                rowW += kids[j].DesiredSize.Width;
                rowH = Math.Max(rowH, kids[j].DesiredSize.Height);
                j++;
            }
            var x = Align == HorizontalAlignment.Center ? (final.Width - rowW) / 2 : Align == HorizontalAlignment.Right ? final.Width - rowW : 0;
            for (; i < j; i++)
            {
                kids[i].Arrange(new Rect(x, y, kids[i].DesiredSize.Width, rowH));
                x += kids[i].DesiredSize.Width;
            }
            y += rowH;
        }
        return final;
    }
}
