using System.Numerics;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Pylon;

public sealed record VizStyle(string Id, Color[] Colors);

/// <summary>Color styles built from one cover: the choice is stored once, every track gets the colors of its own cover.</summary>
public static class VizStyles
{
    public const string Legacy = "legacy";
    const int Grid = 64;
    const double Grey = 0.035;
    static readonly Color[] WhiteSet = [Color.FromRgb(255, 255, 255), Color.FromRgb(196, 196, 200), Color.FromRgb(120, 120, 126)];
    static readonly VizStyle White = new("white", WhiteSet), Black = new("black", WhiteSet);
    public static readonly VizStyle[] Plain = [White, Black];

    public static event Action? Changed;
    public static VizStyle[] Current { get; private set; } = [];
    public static void Publish(VizStyle[] styles) { Current = styles; Changed?.Invoke(); }

    record struct Rgb(double R, double G, double B);

    static (double H, double S, double V) Hsv(Rgb c)
    {
        double r = c.R / 255, g = c.G / 255, b = c.B / 255, max = Math.Max(r, Math.Max(g, b)), d = max - Math.Min(r, Math.Min(g, b)), h = 0;
        if (d > 0)
        {
            h = max == r ? (g - b) / d % 6 : max == g ? (b - r) / d + 2 : (r - g) / d + 4;
            h = (h * 60 + 360) % 360;
        }
        return (h, max > 0 ? d / max : 0, max);
    }

    static Rgb FromHsv(double h, double s, double v)
    {
        h = (h % 360 + 360) % 360;
        double F(int n)
        {
            var k = (n + h / 60) % 6;
            return Math.Round(255 * v * (1 - s * Math.Max(0, Math.Min(k, Math.Min(4 - k, 1)))));
        }
        return new(F(5), F(3), F(1));
    }

    static double HueDiff(double a, double b) { var d = Math.Abs(a - b) % 360; return Math.Min(d, 360 - d); }

    static (double L, double A, double B) Lab(Rgb c)
    {
        static double Lin(double v) { var x = v / 255; return x <= 0.04045 ? x / 12.92 : Math.Pow((x + 0.055) / 1.055, 2.4); }
        double r = Lin(c.R), g = Lin(c.G), b = Lin(c.B);
        double l = Math.Cbrt(0.4122 * r + 0.5363 * g + 0.0514 * b), m = Math.Cbrt(0.2119 * r + 0.6807 * g + 0.1074 * b), s = Math.Cbrt(0.0883 * r + 0.2817 * g + 0.63 * b);
        return (0.2105 * l + 0.7936 * m - 0.0041 * s, 1.978 * l - 2.4286 * m + 0.4506 * s, 0.0259 * l + 0.7828 * m - 0.8087 * s);
    }

    static double Chroma(Rgb c) { var (_, a, b) = Lab(c); return Math.Sqrt(a * a + b * b); }
    static Rgb Scale(Rgb c, double k) => new(Math.Min(255, Math.Round(c.R * k)), Math.Min(255, Math.Round(c.G * k)), Math.Min(255, Math.Round(c.B * k)));
    static double Top(Rgb c) => Math.Max(c.R, Math.Max(c.G, c.B));
    static Color ToColor(Rgb c) => Color.FromRgb((byte)Math.Clamp(c.R, 0, 255), (byte)Math.Clamp(c.G, 0, 255), (byte)Math.Clamp(c.B, 0, 255));

    sealed class Group { public double R, G, B, N, Weight; public (double L, double A, double B) Lab; }

    static List<(Rgb Rgb, double Share)> Swatches(byte[] px)
    {
        var bins = new Dictionary<int, double[]>();
        for (var i = 0; i < px.Length; i += 4)
        {
            int r = px[i + 2], g = px[i + 1], b = px[i], key = ((r >> 4) << 8) | ((g >> 4) << 4) | (b >> 4);
            if (!bins.TryGetValue(key, out var bin)) bins[key] = bin = new double[4];
            bin[0] += r; bin[1] += g; bin[2] += b; bin[3]++;
        }
        var groups = new List<Group>();
        foreach (var bin in bins.Values.OrderByDescending(b => b[3]))
        {
            double n = bin[3], r = bin[0] / n, g = bin[1] / n, b = bin[2] / n;
            var lab = Lab(new(r, g, b));
            var near = groups.FirstOrDefault(o => Math.Sqrt(Math.Pow((o.Lab.L - lab.L) * 0.55, 2) + Math.Pow((o.Lab.A - lab.A) * 1.6, 2) + Math.Pow((o.Lab.B - lab.B) * 1.6, 2)) < 0.11);
            var w = 0.01 + Math.Pow(Math.Sqrt(lab.A * lab.A + lab.B * lab.B), 2);
            if (near != null)
            {
                near.R += bin[0] * w; near.G += bin[1] * w; near.B += bin[2] * w; near.N += n; near.Weight += n * w;
            }
            else groups.Add(new() { R = bin[0] * w, G = bin[1] * w, B = bin[2] * w, N = n, Weight = n * w, Lab = lab });
        }
        var total = px.Length / 4.0;
        return groups
            .Select(g => (Rgb: new Rgb(Math.Round(g.R / g.Weight), Math.Round(g.G / g.Weight), Math.Round(g.B / g.Weight)), Share: g.N / total))
            .Where(s => s.Share > (Chroma(s.Rgb) > 0.09 ? 0.004 : 0.025))
            .OrderByDescending(s => s.Share * (0.25 + 6 * Chroma(s.Rgb)))
            .Take(10)
            .ToList();
    }

    public static VizStyle[] FromPixels(byte[] px)
    {
        var all = Swatches(px);
        Rgb Lift(Rgb c) { var top = Top(c); return top >= 170 ? c : Scale(c, 170 / Math.Max(top, 1)); }
        var bright = all.Where(s => Lab(s.Rgb).L > 0.3 || Chroma(s.Rgb) > 0.06).ToList();
        var hues = new List<Rgb>();
        foreach (var c in bright.Where(s => Chroma(s.Rgb) > Grey).Select(s => Lift(s.Rgb)))
            if (!hues.Any(o => HueDiff(Hsv(o).H, Hsv(c).H) < 22)) hues.Add(c);
        var mix = bright.Take(6).Select(s => Chroma(s.Rgb) > Grey ? Lift(s.Rgb) : s.Rgb).ToList();
        var top = mix.Count == 0 ? 0 : mix.Max(Top);
        if (top > 0 && top < 200) for (var i = 0; i < mix.Count; i++) mix[i] = Scale(mix[i], 215 / top);
        var cover = mix.Count > 0 ? new[] { new VizStyle("cover", [.. mix.Select(ToColor)]) } : Array.Empty<VizStyle>();
        if (hues.Count == 0) return [.. cover, .. Plain];

        var tones = hues.Take(5).Select(Hsv).ToList();
        var (h, s0, _) = tones[0];
        var sat = Math.Max(s0, 0.45);
        var far = tones.Skip(1).OrderByDescending(t => HueDiff(t.H, h)).ToList();
        var across = far.Count > 0 && HueDiff(far[0].H, h) > 60 ? far[0].H : h + 180;
        static Rgb Tint(double deg, double k, double v) => FromHsv(deg, k, v);
        static VizStyle Style(string id, IEnumerable<Rgb> colors) => new(id, [.. colors.Select(ToColor)]);
        IEnumerable<Rgb> Spread(Func<double, double> k, double v, double step)
        {
            for (var n = 0; n < 5; n++)
            {
                var t = tones[n % tones.Count];
                var extra = n - tones.Count;
                if (extra < 0) yield return Tint(t.H, k(t.S), v);
                else yield return Tint(t.H + new[] { 16, -16, 30, -30 }[extra % 4], k(t.S) * (extra % 2 == 1 ? 0.75 : 1), v - (extra % 2 == 1 ? 0 : step));
            }
        }
        IEnumerable<Rgb> Tonal(double deg, double k) => [Tint(deg, k, 0.92), Tint(deg, k * 0.55, 1), Tint(deg, Math.Min(1, k * 1.15), 0.6), Tint(deg + 8, k * 0.8, 0.8)];
        var list = new List<VizStyle>(cover)
        {
            Style("vivid", Spread(k => Math.Max(0.78, Math.Min(1, k * 1.3)), 1, 0.25)),
            Style("soft", Spread(k => Math.Min(0.42, k * 0.55), 0.96, 0.18)),
            Style("deep", Spread(k => Math.Max(0.7, k), 0.62, 0.2)),
            Style("near", new[] { 0, 18, -18, 36, -36 }.Select(d => Tint(h + d, sat, 0.92))),
            Style("duo", [Tint(h, sat, 0.95), Tint(across, sat, 0.95), Tint(h, sat * 0.5, 1), Tint(across, sat, 0.6)]),
            Style("main", Tonal(h, sat)),
        };
        if (tones.Count > 1) list.Add(Style("second", Tonal(tones[1].H, Math.Max(tones[1].S, 0.45))));
        list.AddRange(Plain);
        return [.. list];
    }

    public static VizStyle[] Extract(BitmapSource cover)
    {
        var px = new byte[Grid * Grid * 4];
        try
        {
            var small = new FormatConvertedBitmap(new TransformedBitmap(cover, new ScaleTransform((double)Grid / cover.PixelWidth, (double)Grid / cover.PixelHeight)), PixelFormats.Bgra32, null, 0);
            small.CopyPixels(new System.Windows.Int32Rect(0, 0, Math.Min(Grid, small.PixelWidth), Math.Min(Grid, small.PixelHeight)), px, Grid * 4, 0);
        }
        catch (Exception e) when (e is NotSupportedException or ArgumentException or InvalidOperationException) { return Plain; }
        return FromPixels(px);
    }

    public static VizStyle Pick(VizStyle[] styles, string id) => styles.FirstOrDefault(s => s.Id == id) ?? styles[0];

    static Color Mul(Color c, double k) { var f = Math.Pow(k, 1 / 2.2); return Color.FromRgb((byte)Math.Round(c.R * f), (byte)Math.Round(c.G * f), (byte)Math.Round(c.B * f)); }

    static Color[] Round(VizStyle s)
    {
        var colors = s.Colors;
        return [.. Enumerable.Range(0, 5).Select(i => colors[i % colors.Length]).OrderBy(c => Hsv(new(c.R, c.G, c.B)).H)];
    }

    /// <summary>Eight sRGB colors in the order <see cref="VizAnalyzer.SetPalette"/> takes: three base tones, then five ring colors sorted by hue.</summary>
    public static Color[] Palette(VizStyle s)
    {
        var colors = s.Colors;
        var light = colors.OrderByDescending(c => Lab(new(c.R, c.G, c.B)).L).First();
        return [Mul(colors[0], 0.3), Mul(colors[1 % colors.Length], 0.75), light, .. Round(s)];
    }

    /// <summary>The five ring colors in linear light, for Aura.</summary>
    public static Vector3[] Ring(VizStyle s) => [.. Round(s).Select(c => new Vector3(MathF.Pow(c.R / 255f, 2.2f), MathF.Pow(c.G / 255f, 2.2f), MathF.Pow(c.B / 255f, 2.2f)))];
}
