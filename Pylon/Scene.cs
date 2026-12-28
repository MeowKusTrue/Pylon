using System.Numerics;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Pylon;

/// <summary>
/// The full-screen visualizer behind the music view (it replaced libVLC's Goom / scope): Bio (living, overlapping blobs
/// round the cover), Wave (thin bending rings, after Yandex Music's "My Wave"), Bloom (turning petals), in the cover's colors. Kept cheap: at most "ui.scenefps" updates a second
/// while playing (30 in light mode), a quiet "breathing" when paused, nothing while minimized; a few frozen
/// brushes and one geometry per layer, no effects (softness comes from gradients, not blur).
/// </summary>
public class SceneView : FrameworkElement
{
    const int Bands = 48;
    readonly double[] _levels = new double[Bands], _smooth = new double[Bands];
    readonly System.Diagnostics.Stopwatch _clock = System.Diagnostics.Stopwatch.StartNew();
    bool _active, _idle, _hooked, _tapped;
    double _last, _next, _phase, _bass, _mid, _high, _fps = 60;
    Color _a = Colors.Orange, _b = Colors.DeepPink;
    Brush? _fillA, _fillB, _glow, _dot;
    Brush[] _bio = [];
    Pen? _line0, _line1;

    /// <summary>Where the cover is, in this element's coordinates (the styles draw round it); null when it isn't shown.</summary>
    public Func<Rect?>? Cover;

    /// <summary>Where the title is, in this element's coordinates (Plasma dims behind it).</summary>
    public Func<Rect?>? Text;

    /// <summary>Some GPU styles draw the cover themselves: true while the usual cover square should step aside.</summary>
    public Action<bool>? CoverInside;
    public bool ArtStays;

    /// <summary>The cover's most colorful tone (the accent without a cover).</summary>
    public Color Main => _a;

    /// <summary>Panel previews: draw this style whatever the setting says, at most MaxFps, from one shared band reading.</summary>
    public string? ForceStyle;
    public double MaxFps = 240;
    BitmapSource? _src;
    string _colors = "";
    double _gain = 1;
    string StyleNow
    {
        get
        {
            var s = ForceStyle ?? Style;
            return VizSurface.Looks.ContainsKey(s) && (ForceStyle != null || !VizSurface.Supported) ? "Bio" : s;
        }
    }
    bool Shown => ForceStyle != null ? !PowerPolicy.Economy : On;
    public static double Brightness => Math.Clamp(Settings.Num("ui.sceneopacity") / (VizSurface.Looks.ContainsKey(Style) && VizSurface.Supported ? 0.75 : 1), 0.2, 1);
    static double[] _shared = [];
    static long _sharedAt;
    public static long Frames;

    double[] Read()
    {
        if (ForceStyle == null) return AudioTap.Bands(Bands);
        if (Environment.TickCount64 - _sharedAt > 30) { _sharedAt = Environment.TickCount64; _shared = AudioTap.Bands(Bands); }
        return _shared;
    }

    void Load()
    {
        _fps = Math.Clamp(Settings.Num("ui.scenefps"), 15, 240);
        _gain = Math.Clamp(Settings.Num("ui.scenegain"), 0.5, 2);
    }

    public static string Style => Settings.Str("ui.scene") is "Flow" or "Orbits" or "Crown" or "Silk" or "Chrome" or "Ether" or "Haze" or "Helix" or "Particles" or "Beams" or "Pillar" or "Prism" or "Lines" or "Grid" or "Shapes" or "Veil" or "Aurora" or "Rings" or "Orb" or "Strands" or "Crystal" or "Ripple" or "Radial" or "Horizon" or "Liquid" or "Voice" ? "Plasma" : Settings.Str("ui.scene");
    public static bool On => !PowerPolicy.Economy && Style != "Off" && Settings.Find("ui.scene")!.Options.Contains(Style);

    string _quality = "";
    string? _built;
    bool _plasma;
    VizSurface? _viz;
    VizAnalyzer? _analyzer;
    (BitmapSource?, Color) _palette;
    readonly float[] _pcm = new float[VizAnalyzer.N], _side = new float[VizAnalyzer.N];
    string _vec = "";
    readonly SceneMood _mood = new();
    static readonly double[] Quiet = new double[Bands];
    Color _baseA = Colors.Orange, _baseB = Colors.DeepPink;
    int _tint;

    public string MoodState() => _mood.DebugState();
    public string VizState() => _analyzer?.DebugState() ?? "viz off";

    public Func<(bool Word, bool On)?>? Sung;

    protected override int VisualChildrenCount => _viz == null ? 0 : 1;
    protected override Visual GetVisualChild(int index) => _viz ?? throw new ArgumentOutOfRangeException(nameof(index));
    protected override Size MeasureOverride(Size available) { _viz?.Measure(available); return default; }
    protected override Size ArrangeOverride(Size final) { _viz?.Arrange(new Rect(final)); return final; }

    public string DebugState() => $"style={StyleNow} built={_built} plasma={_plasma} viz={VizSurface.Supported} hooked={_hooked} active={_active} vis={IsVisible} size={ActualWidth:0}x{ActualHeight:0} op={Opacity} tier={RenderCapability.Tier >> 16}";

    void Rebuild(string style)
    {
        if (ForceStyle == null) Opacity = Brightness;
        if (VizSurface.Looks.ContainsKey(style))
        {
            (_built, _plasma, _vec) = (style, true, "");
            if (_fillA == null) SetCover(null);
            if (_viz == null)
            {
                _viz = new VizSurface { ArtHidden = () => CoverInside != null && !ArtStays && Settings.Str("ui.scenecover") == "inside", ArtShown = shown => CoverInside?.Invoke(shown) };
                AddVisualChild(_viz);
                InvalidateMeasure();
            }
            _quality = Settings.Str("ui.scenequality");
            _viz.Style = style;
            _viz.Sharp = _quality == "Sharp";
            _viz.Visibility = Visibility.Visible;
            VizColors();
            _viz.Running = true;
            return;
        }
        Release();
        (_built, _vec) = (style, style);
        InvalidateVisual();
    }

    void Release()
    {
        _built = null;
        _plasma = false;
        if (_viz != null) { _viz.Running = false; _viz.Visibility = Visibility.Collapsed; }
    }

    void VizColors()
    {
        if (_viz == null) return;
        var accent = (TryFindResource("Accent") as SolidColorBrush)?.Color ?? Colors.Orange;
        var cover = _colors == "accent" ? null : _src;
        _analyzer ??= new VizAnalyzer();
        var choice = Settings.Str("ui.scenepalette") is { Length: > 0 } c ? c : VizStyles.Legacy;
        if (_palette == (cover, accent) && _choice == choice) return;
        (_palette, _choice) = ((cover, accent), choice);
        var version = ++_paletteVersion;
        if (cover is not { IsFrozen: true })
        {
            Apply(cover == null ? null : VizPalette.Extract(cover), cover == null ? null : VizStyles.Extract(cover), accent, choice);
            return;
        }
        Task.Run(() => (VizPalette.Extract(cover), VizStyles.Extract(cover))).ContinueWith(t =>
        {
            if (version == _paletteVersion) Apply(t.IsCompletedSuccessfully ? t.Result.Item1 : null, t.IsCompletedSuccessfully ? t.Result.Item2 : null, accent, choice);
        }, TaskScheduler.FromCurrentSynchronizationContext());
    }

    string _choice = "";
    Vector3[]? _own;
    int _inv;

    void Apply(Color[]? legacy, VizStyle[]? styles, Color accent, string choice)
    {
        if (ForceStyle == null) VizStyles.Publish(styles ?? []);
        if (styles is { Length: > 0 } && choice != VizStyles.Legacy)
        {
            var style = VizStyles.Pick(styles, choice);
            _analyzer!.SetPalette(VizStyles.Palette(style));
            _own = VizStyles.Ring(style);
            _inv = style.Id == "white" ? -1 : style.Id == "black" ? 1 : 0;
            return;
        }
        (_own, _inv) = (null, 0);
        _analyzer!.SetPalette(legacy ?? VizPalette.From(accent));
    }

    int _paletteVersion;
    VizAura? _aura;

    void Feed(double now, double dt)
    {
        var f = _viz!.Frame;
        if (_active) AudioTap.Read(_pcm, _side);
        else
        {
            Array.Clear(_pcm);
            Array.Clear(_side);
        }
        _analyzer!.Update(_pcm, _side, dt, 1.3 * _gain, _active ? Sung?.Invoke() : null);
        _analyzer.Fill(f);
        (f.Own, f.Inv) = (_own != null, _inv);
        if (StyleNow == "Aura") (_aura ??= new()).Step(f, dt, _active, Motion.Lite, _src, _own);
        (f.Time, f.Gain) = (now % 3600, 1.3 * _gain);
        f.Art = _src;
        f.Cover = Cover?.Invoke();
        f.Text = Text?.Invoke();
        _viz.MaxFps = Motion.Lite ? 30 : _fps;
    }

    public SceneView()
    {
        IsHitTestVisible = false;
        IsVisibleChanged += (_, _) => Sync();
        Motion.AsleepChanged += Sync;
        Loaded += (_, _) => { ThemeManager.Changed -= Tone; ThemeManager.Changed += Tone; PowerPolicy.Changed -= Tone; PowerPolicy.Changed += Tone; Tone(); };
        Unloaded += (_, _) => { ThemeManager.Changed -= Tone; PowerPolicy.Changed -= Tone; };
        Load();
    }

    ResourceDictionary? _night;
    public Action? Toned;

    void Tone()
    {
        if (ForceStyle != null || Parent is not FrameworkElement stage) return;
        var dark = ThemeManager.IsLight && On && VizSurface.Supported && VizSurface.Looks.ContainsKey(Style) && Style != "Aura";
        if (dark == (_night != null)) return;
        if (dark) stage.Resources.MergedDictionaries.Add(_night = new ResourceDictionary { Source = new Uri("pack://application:,,,/Colors.Dark.xaml") });
        else { stage.Resources.MergedDictionaries.Remove(_night); _night = null; }
        Toned?.Invoke();
    }

    /// <summary>For short-lived previews: stop and let go of the static event.</summary>
    public void Detach() { Active = Idle = false; Motion.AsleepChanged -= Sync; }

    public bool Active { get => _active; set { if (_active != value) { _active = value; Sync(); } } }
    public bool Idle { get => _idle; set { if (_idle != value) { _idle = value; Sync(); } } }

    void Sync()
    {
        var shown = IsVisible && !Motion.SleepsFor(this) && Shown;
        var tap = _active && shown;
        if (tap != _tapped)
        {
            _tapped = tap;
            if (tap) AudioTap.Subscribe();
            else AudioTap.Unsubscribe();
        }
        var on = (_active || _idle) && shown;
        if (on == _hooked) { if (!on) InvalidateVisual(); return; }
        _hooked = on;
        if (on) CompositionTarget.Rendering += Tick;
        else
        {
            CompositionTarget.Rendering -= Tick;
            Array.Clear(_levels);
            _bass = 0;
            Release();
            InvalidateVisual();
        }
    }

    /// <summary>The style or the frame rate changed in Settings or the menu.</summary>
    public void Restyle()
    {
        Load();
        if (Settings.Str("ui.scenecolors") != _colors) SetCover(_src);
        else if ((Settings.Str("ui.scenepalette") is { Length: > 0 } c ? c : VizStyles.Legacy) != _choice) VizColors();
        Sync();
        Tone();
        InvalidateVisual();
    }

    /// <summary>Colors from the cover: its most colorful tone and a second, different one; the accent without a cover.</summary>
    public void SetCover(BitmapSource? cover)
    {
        var accent = (TryFindResource("Accent") as SolidColorBrush)?.Color ?? Colors.Orange;
        _src = cover;
        _colors = Settings.Str("ui.scenecolors");
        (_a, _b) = cover == null || _colors == "accent" ? (accent, Shift(accent)) : Palette(cover, accent);
        (_baseA, _baseB, _tint) = (_a, _b, 0);
        Build();
    }

    static Color Tint(Color c, double arousal, double warm)
    {
        double l = 0.3 * c.R + 0.59 * c.G + 0.11 * c.B, s = 0.85 + 0.3 * arousal, k = 0.92 + 0.16 * arousal;
        return Color.FromRgb((byte)Math.Clamp((l + (c.R - l) * s) * k * (1 - warm), 0, 255), (byte)Math.Clamp((l + (c.G - l) * s) * k, 0, 255), (byte)Math.Clamp((l + (c.B - l) * s) * k * (1 + warm), 0, 255));
    }

    void Build()
    {
        var clear = Color.FromArgb(0, _a.R, _a.G, _a.B);
        _fillA = Frozen(new SolidColorBrush(_a));
        _fillB = Frozen(new SolidColorBrush(_b));
        _glow = Frozen(new RadialGradientBrush(Color.FromArgb(140, _a.R, _a.G, _a.B), clear));
        // Bio: outer layers fainter; each fades toward its rim, so the overlaps glow and the edges stay soft without blur
        Color[] tones = [_a, Mix(_a, _b), _b, _a, _b];
        double[] alpha = [0.46, 0.32, 0.24, 0.16, 0.10];
        _bio = [.. tones.Select((c, k) => Frozen(new RadialGradientBrush(new GradientStopCollection
        {
            new(Color.FromArgb((byte)(alpha[k] * 255), c.R, c.G, c.B), 0),
            new(Color.FromArgb((byte)(alpha[k] * 230), c.R, c.G, c.B), 0.7),
            new(Color.FromArgb((byte)(alpha[k] * 160), c.R, c.G, c.B), 1),
        })))];
        _line0 = new Pen(Frozen(new SolidColorBrush(Color.FromArgb(190, Mix(_a, Colors.White).R, Mix(_a, Colors.White).G, Mix(_a, Colors.White).B))), 2);
        _line1 = new Pen(Frozen(new SolidColorBrush(Color.FromArgb(140, _b.R, _b.G, _b.B))), 1.5);
        _line0.Freeze();
        _line1.Freeze();
        _dot = Frozen(new SolidColorBrush(Color.FromArgb(170, Mix(_a, Colors.White).R, Mix(_a, Colors.White).G, Mix(_a, Colors.White).B)));
        _wavePens = [.. Enumerable.Range(0, 14).Select(k =>
        {
            var q = k / 14.0;
            var p = new Pen(Frozen(new SolidColorBrush(WithAlpha(Lerp(_a, _b, q), 0.85 * (1 - q) + 0.08))), 1.8 - q);
            p.Freeze();
            return p;
        })];
        Color[] petals = [_b, Mix(_a, _b), _a];
        double[] petalAlpha = [0.14, 0.2, 0.3];
        _bloomFills = [.. petals.Select((c, j) => Frozen(new RadialGradientBrush(WithAlpha(c, petalAlpha[j] * 1.6), WithAlpha(c, petalAlpha[j] * 0.5))))];
        _bloomPens = [.. petals.Select(c => { var p = new Pen(Frozen(new SolidColorBrush(WithAlpha(Lerp(c, Colors.White, 0.35), 0.55))), 1.4); p.Freeze(); return p; })];
        Color[] drift = [_a, _b, Mix(_a, _b), Lerp(_a, _b, 0.3), Lerp(_b, _a, 0.3)];
        _liquid = [.. drift.Select(c => Frozen(new RadialGradientBrush(WithAlpha(c, 0.55), WithAlpha(c, 0))))];
        VizColors();
        InvalidateVisual();
    }

    static Brush Frozen(Brush b) { b.Freeze(); return b; }
    static Color Lerp(Color a, Color b, double t) => Color.FromRgb((byte)(a.R + (b.R - a.R) * t), (byte)(a.G + (b.G - a.G) * t), (byte)(a.B + (b.B - a.B) * t));
    static Color Mix(Color a, Color b) => Color.FromRgb((byte)((a.R + b.R) / 2), (byte)((a.G + b.G) / 2), (byte)((a.B + b.B) / 2));
    /// <summary>A neighbouring hue (40° on), when the cover has only one color.</summary>
    static Color Shift(Color c)
    {
        double r = c.R / 255.0, g = c.G / 255.0, b = c.B / 255.0, max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b)), d = max - min;
        var h = d == 0 ? 0 : max == r ? (g - b) / d % 6 : max == g ? (b - r) / d + 2 : (r - g) / d + 4;
        h = ((h * 60 + 40) % 360 + 360) % 360 / 60;
        double s = max == 0 ? 0 : d / max, v = max, x = v * s * (1 - Math.Abs(h % 2 - 1)), m = v - v * s;
        var (r1, g1, b1) = (int)h switch { 0 => (v * s, x, 0.0), 1 => (x, v * s, 0.0), 2 => (0.0, v * s, x), 3 => (0.0, x, v * s), 4 => (x, 0.0, v * s), _ => (v * s, 0.0, x) };
        return Color.FromRgb((byte)((r1 + m) * 255), (byte)((g1 + m) * 255), (byte)((b1 + m) * 255));
    }

    /// <summary>The cover at 16×16: the most saturated pixel, and the most saturated one that's a different hue.</summary>
    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<BitmapSource, Tuple<Color, Color, Color>> Palettes = new();

    internal static (Color, Color) Palette(BitmapSource cover, Color fallback)
    {
        if (Palettes.TryGetValue(cover, out var known) && known.Item1 == fallback) return (known.Item2, known.Item3);
        var made = Pick(cover, fallback);
        if (cover.IsFrozen) { Palettes.Remove(cover); Palettes.Add(cover, Tuple.Create(fallback, made.Item1, made.Item2)); }
        return made;
    }

    static (Color, Color) Pick(BitmapSource cover, Color fallback)
    {
        try
        {
            var small = new FormatConvertedBitmap(new TransformedBitmap(cover, new ScaleTransform(16.0 / cover.PixelWidth, 16.0 / cover.PixelHeight)), PixelFormats.Bgra32, null, 0);
            var px = new byte[16 * 16 * 4];
            small.CopyPixels(px, 16 * 4, 0);
            var colors = Enumerable.Range(0, 256).Select(i => Color.FromRgb(px[i * 4 + 2], px[i * 4 + 1], px[i * 4])).ToList();
            static (double H, double S, double V) Hsv(Color c)
            {
                double r = c.R / 255.0, g = c.G / 255.0, b = c.B / 255.0, max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b)), d = max - min;
                var h = d == 0 ? 0 : max == r ? (g - b) / d % 6 : max == g ? (b - r) / d + 2 : (r - g) / d + 4;
                return (h * 60, max == 0 ? 0 : d / max, max);
            }
            double Score(Color c) { var (_, s, v) = Hsv(c); return s * (0.3 + v) * (v > 0.15 ? 1 : 0.1); }
            var first = colors.MaxBy(Score);
            if (Score(first) < 0.08) return (fallback, Shift(fallback)); // a grey cover: the accent reads better
            var hue = Hsv(first).H;
            var second = colors.Where(c => Math.Abs(((Hsv(c).H - hue + 540) % 360) - 180) > 40).DefaultIfEmpty(Shift(first)).MaxBy(Score);
            return (Lift(first), Lift(second));
        }
        catch (Exception e) when (e is NotSupportedException or ArgumentException or InvalidOperationException) { return (fallback, Shift(fallback)); }
    }

    // dark covers still give a visible glow
    static Color Lift(Color c)
    {
        var max = Math.Max(c.R, Math.Max(c.G, c.B));
        if (max >= 170 || max == 0) return c;
        var k = 170.0 / max;
        return Color.FromRgb((byte)Math.Min(255, c.R * k), (byte)Math.Min(255, c.G * k), (byte)Math.Min(255, c.B * k));
    }

    void Tick(object? sender, EventArgs e)
    {
        var now = _clock.Elapsed.TotalSeconds;
        var dt = now - _last;
        var fps = Math.Min(MaxFps, Motion.Lite ? 30 : _fps);
        var step = 1 / fps;
        if (now < _next - 0.001) return;
        _next = now - _next > step ? now + step : _next + step;
        _last = now;
        Frames++;
        dt = Math.Min(dt, 0.25);
        var style = StyleNow;
        if (style != _built) Rebuild(style);
        else if (_plasma && Settings.Str("ui.scenequality") != _quality) Rebuild(style);
        if (_active)
        {
            var bands = Read();
            _mood.Update(bands, now);
            var fall = 0.02 * dt * 60;
            for (var i = 0; i < Bands; i++)
            {
                var v = Math.Min(1, bands[i] * _gain * _mood.Gain);
                _levels[i] = v > _levels[i] ? _levels[i] + (v - _levels[i]) * 0.55 : Math.Max(v, _levels[i] - fall);
            }
        }
        else
        {
            _mood.Update(Quiet, now);
            for (var i = 0; i < Bands; i++) // paused: a slow breathing, levels ease into it
            {
                var x = i / (double)Bands;
                var goal = 0.10 + 0.06 * Math.Sin(now * 1.1 + x * 6) + 0.04 * Math.Sin(now * 0.6 - x * 11);
                _levels[i] += (goal - _levels[i]) * Math.Min(1, dt * 2.5);
            }
        }
        var bass = (_levels[0] + _levels[1] + _levels[2] + _levels[3]) / 4;
        _bass += (bass - _bass) * Math.Min(1, dt * (bass > _bass ? 12 : 3));
        _phase += dt * (0.25 + 1.2 * _bass) * (0.5 + _mood.Tempo);
        double mid = 0, high = 0;
        for (var i = 6; i < 22; i++) mid += _levels[i] / 16;
        for (var i = 22; i < Bands; i++) high += _levels[i] / (Bands - 22);
        _mid += (mid - _mid) * Math.Min(1, dt * 4);
        _high += (high - _high) * Math.Min(1, dt * 4);
        for (var i = 0; i < Bands; i++) // neighbours averaged: rims swell in waves, not spikes
            _smooth[i] = (_levels[Math.Max(0, i - 2)] + 2 * _levels[Math.Max(0, i - 1)] + 3 * _levels[i] + 2 * _levels[Math.Min(Bands - 1, i + 1)] + _levels[Math.Min(Bands - 1, i + 2)]) / 9;
        if (_fillA != null)
        {
            double sat = Math.Round(_mood.Arousal * 4), wm = Math.Round((_mood.Bright - 0.5) * 8);
            var tint = _plasma ? 0 : 1 + (int)sat * 16 + (int)wm + 4;
            if (tint != _tint)
            {
                _tint = tint;
                (_a, _b) = tint == 0 ? (_baseA, _baseB) : (Tint(_baseA, sat / 4, wm / 8 * 0.16), Tint(_baseB, sat / 4, wm / 8 * 0.16));
                Build();
            }
        }
        if (_vec == "Bio") MoveMotes(dt);
        if (_plasma) Feed(now, dt);
        else InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        if (!_hooked || ActualWidth <= 0 || !Shown) return;
        if (_fillA == null) SetCover(null);
        if (_plasma) return;
        double w = ActualWidth, h = ActualHeight;
        switch (_vec)
        {
            case "Bio": Bio(dc, w, h); break;
            case "Wave": Wave(dc, w, h); break;
            case "Bloom": Bloom(dc, w, h); break;
            case "Liquid": Liquid(dc, w, h); break;
        }
    }

    // ───────── Bio ─────────

    struct Mote { public double Angle, Dist, Speed, Size; }
    readonly Mote[] _motes = new Mote[26];
    readonly Random _rnd = new(7);
    readonly List<Point> _rim = new(97);

    /// <summary>Specks drifting out from the blob, faster when the music is busy; each starts again near the middle.</summary>
    void MoveMotes(double dt)
    {
        for (var i = 0; i < _motes.Length; i++)
        {
            ref var m = ref _motes[i];
            m.Dist += dt * m.Speed * (0.06 + 0.35 * (_mid + _bass)) * (0.5 + _mood.Tempo);
            if (m.Speed > 0 && m.Dist < 1) continue;
            m = new Mote { Angle = _rnd.NextDouble() * 2 * Math.PI, Dist = m.Speed == 0 ? _rnd.NextDouble() : 0, Speed = 0.5 + _rnd.NextDouble(), Size = 1.2 + _rnd.NextDouble() * 2.2 };
        }
    }

    /// <summary>
    /// Five overlapping, slowly morphing blobs round the cover (outer ones larger and fainter), turning against each other;
    /// the bass swells them all, mids and highs ruffle their rims, and the spectrum runs along the rim (bass at the top,
    /// mirrored left and right). Two thin outlines and drifting specks on top, a wide glow behind.
    /// </summary>
    void Bio(DrawingContext dc, double w, double h)
    {
        var (c, r0) = Center(w, h);
        var glow = r0 * (1.7 + 0.5 * _bass);
        dc.DrawEllipse(_glow, null, c, glow, glow);
        for (var k = _bio.Length - 1; k >= 0; k--)
            dc.DrawGeometry(_bio[k], null, Blob(c, r0 * (1 + 0.11 * k) * (1 + (0.12 - 0.015 * k) * _bass), k, 1));
        dc.DrawGeometry(null, _line0, Blob(c, r0 * 1.06 * (1 + 0.1 * _bass), 7, 1.4));
        dc.DrawGeometry(null, _line1, Blob(c, r0 * 1.3 * (1 + 0.08 * _bass), 9, 1.2));
        foreach (var m in _motes)
        {
            var d = r0 * (1.05 + m.Dist * 1.7);
            dc.DrawEllipse(_dot, null, new Point(c.X + Math.Cos(m.Angle) * d, c.Y + Math.Sin(m.Angle) * d), m.Size * (1 - m.Dist), m.Size * (1 - m.Dist));
        }
    }

    /// <summary>The cover's middle and a base radius just past its edge; the stage's middle when the cover isn't shown.</summary>
    (Point C, double R0) Center(double w, double h) => Cover?.Invoke() is { } r
        ? (new Point(r.X + r.Width / 2, r.Y + r.Height / 2), Math.Max(r.Width, r.Height) * 0.56)
        : (new Point(w / 2, h / 2), Math.Min(w, h) * 0.2);

    /// <summary>One closed blob: a circle whose radius waves over the angle (three slow harmonics plus the spectrum).</summary>
    Geometry Blob(Point c, double radius, int k, double ruffle)
    {
        double t = _phase, dir = k % 2 == 0 ? 1 : -1;
        double a3 = (0.045 + 0.06 * _mid) * ruffle, a5 = (0.03 + 0.05 * _high) * ruffle, a2 = 0.035 * ruffle, spec = 0.11 / (1 + 0.25 * k);
        return Rim(c, radius, (th, band) => 1 + a3 * Math.Sin(3 * th + dir * t * 0.9 + k * 1.3) + a5 * Math.Sin(5 * th - dir * t * 1.3 + k * 0.7)
            + a2 * Math.Sin(2 * th + t * 0.5 + k * 2.1) + spec * _smooth[band]);
    }

    /// <summary>
    /// A closed outline round <paramref name="c"/>: radius × shape(angle from the top, clockwise; the spectrum band at that
    /// angle, bass at the top, mirrored left and right). n points of straight lines are smooth at the sizes drawn here.
    /// </summary>
    Geometry Rim(Point c, double radius, Func<double, int, double> shape, int n = 96)
    {
        _rim.Clear();
        for (var i = 0; i < n; i++)
        {
            var th = 2 * Math.PI * i / n;
            var f = i / (double)n;
            var rr = radius * shape(th, (int)((f < 0.5 ? f * 2 : (1 - f) * 2) * (Bands - 1)));
            var ang = th - Math.PI / 2;
            _rim.Add(new Point(c.X + Math.Cos(ang) * rr, c.Y + Math.Sin(ang) * rr));
        }
        var geo = new StreamGeometry();
        using (var g = geo.Open())
        {
            g.BeginFigure(_rim[0], true, true);
            g.PolyLineTo(_rim, true, true); // stroked: the outlines (Wave, Bloom, Bio) need it; fills ignore it
        }
        geo.Freeze();
        return geo;
    }

    // ───────── Wave, Bloom ─────────

    Pen[] _wavePens = [];
    Brush[] _bloomFills = [];
    Pen[] _bloomPens = [];

    /// <summary>
    /// Like Yandex Music's "My Wave" (their article: bass sets how deep the color fills, mids how much the wave bends):
    /// fourteen thin rings round the cover, bent by the mids and turning both ways, over a fill that deepens with the bass.
    /// </summary>
    void Wave(DrawingContext dc, double w, double h)
    {
        var (c, r0) = Center(w, h);
        var fill = new RadialGradientBrush(new GradientStopCollection
        {
            new(WithAlpha(_a, 0.15 + 0.55 * _bass), 0),
            new(WithAlpha(Mix(_a, _b), 0.12 + 0.25 * _bass), 0.35 + 0.4 * _bass),
            new(WithAlpha(_b, 0), 1),
        });
        fill.Freeze();
        var fr = r0 * (1.25 + 0.7 * _bass);
        dc.DrawEllipse(fill, null, c, fr, fr);
        for (var k = 0; k < _wavePens.Length; k++)
        {
            double q = k / (double)_wavePens.Length, dir = k % 2 == 0 ? 1 : -1, kk = k;
            double amp = (0.015 + 0.11 * _mid) * (1 - q * 0.45), rot = _phase * (0.35 + 0.06 * k) * dir;
            dc.DrawGeometry(null, _wavePens[k], Rim(c, r0 * (0.95 + q * 1.05) * (1 + 0.06 * _bass * (1 - q)),
                (th, band) => 1 + amp * Math.Sin(4 * th + rot + kk * 0.45) + amp * 0.6 * Math.Sin(7 * th - rot * 1.3 + kk) + 0.06 * _smooth[band] * (1 - q), 128));
        }
    }

    /// <summary>Three layers of petals (11, 8, 6), turning against each other; highs, mids and bass open them in turn.</summary>
    void Bloom(DrawingContext dc, double w, double h)
    {
        var (c, r0) = Center(w, h);
        (int N, double Scale)[] layers = [(11, 1.55), (8, 1.32), (6, 1.12)];
        for (var j = 0; j < layers.Length; j++)
        {
            var (n, scale) = layers[j];
            double amp = 0.06 + 0.22 * (j == 0 ? _high : j == 1 ? _mid : _bass), rot = _phase * (0.25 + 0.1 * j) * (j % 2 == 0 ? 1 : -1);
            var geo = Rim(c, r0 * scale * (1 + 0.14 * _bass),
                (th, band) => 1 - amp + amp * Math.Pow(Math.Abs(Math.Cos(n * th / 2 + rot)), 1.5) + 0.05 * _smooth[band], 160);
            dc.DrawGeometry(_bloomFills[j], _bloomPens[j], geo);
        }
    }

    static Color WithAlpha(Color c, double a) => Color.FromArgb((byte)Math.Clamp(a * 255, 0, 255), c.R, c.G, c.B);

    Brush[] _liquid = [];

    /// <summary>Five large soft blobs drifting on slow orbits (the lyrics window's "Blobs" background); the bass swells them.</summary>
    void Liquid(DrawingContext dc, double w, double h)
    {
        var (c, r0) = Center(w, h);
        for (var k = 0; k < _liquid.Length; k++)
        {
            var ang = _phase * (0.18 + 0.05 * k) * (k % 2 == 0 ? 1 : -1) + k * 2 * Math.PI / _liquid.Length;
            var p = new Point(c.X + Math.Cos(ang) * r0 * (0.6 + 0.15 * k), c.Y + Math.Sin(ang * 1.3 + k) * r0 * (0.5 + 0.1 * k));
            var r = r0 * (1.4 + 0.15 * k) * (1 + 0.35 * _bass);
            dc.DrawEllipse(_liquid[k], null, p, r, r);
        }
    }

#if DEBUG
    /// <summary>A fixed pattern instead of captured sound (snapshot tests have no audio to capture).</summary>
    public void DebugFill()
    {
        for (var i = 0; i < Bands; i++) _levels[i] = 0.25 + 0.55 * Math.Abs(Math.Sin(i * 0.21 + 1.1)) * (1 - i / (double)Bands * 0.5);
        Array.Copy(_levels, _smooth, Bands);
        (_bass, _mid, _high) = (0.6, 0.45, 0.3);
        _phase = 1.7;
        MoveMotes(0);
        CompositionTarget.Rendering -= Tick;
        _hooked = true;
        InvalidateVisual();
    }
#endif
}
