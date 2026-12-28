using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Numerics;

namespace Pylon;

public sealed class VizAura
{
    static readonly (double From, string Hex)[] Hues =
    [
        (2, "#F53700"), (20, "#F56E00"), (45, "#FFD500"), (65, "#34C03E"), (150, "#00C789"), (165, "#00C7A6"),
        (180, "#00B2CC"), (190, "#5C8E9B"), (205, "#4F6C9B"), (220, "#0C41E8"), (235, "#160CE8"), (250, "#5035C0"),
        (260, "#7C35C0"), (270, "#BB1ADB"), (300, "#DB1A7D"), (330, "#F5007C"), (340, "#F5002E"),
    ];
    static readonly Vector3[] Rest = new[] { "#ADC6FF", "#1E4FA8", "#3B4663", "#6F86C4", "#1E4FA8" }.Select(Lin).ToArray();
    const double DefaultMain = 220.0, DefaultOther = 268.0;

    double _flow = 40, _rest = 1, _low, _mid, _high;
    readonly Vector3[] _pal = [.. Rest];
    Vector3[] _track = [.. Rest];
    BitmapSource? _cover;
    int _version;
    bool _coverSet;

    static Vector3 Lin(string hex)
    {
        float C(int i) => MathF.Pow(Convert.ToInt32(hex.Substring(i, 2), 16) / 255f, 2.2f);
        return new(C(1), C(3), C(5));
    }

    static Vector3 Tone(double h, double k)
    {
        var hit = Hues.LastOrDefault(x => x.From <= h);
        var c = Lin(hit.Hex ?? Hues[^1].Hex);
        var top = Math.Max(c.X, Math.Max(c.Y, c.Z));
        float F(float v)
        {
            var x = (float)(0.012 + 0.988 * v / top);
            return k < 0 ? (float)(x * (1 + k)) : (float)(x + (1 - x) * k);
        }
        return new(F(c.X), F(c.Y), F(c.Z));
    }

    static (double H, double S, double V) Hsv(double r, double g, double b)
    {
        double max = Math.Max(r, Math.Max(g, b)), d = max - Math.Min(r, Math.Min(g, b)), h = 0;
        if (d > 0)
        {
            h = max == r ? (g - b) / d % 6 : max == g ? (b - r) / d + 2 : (r - g) / d + 4;
            h = (h * 60 + 360) % 360;
        }
        return (h, max > 0 ? d / max : 0, max);
    }

    static double HueDiff(double a, double b) { var d = Math.Abs(a - b) % 360; return Math.Min(d, 360 - d); }

    static Vector3[] Colors(double main, double other, bool mono)
    {
        double a = main, b = mono ? (a + 12) % 360 : other;
        return [Tone(a, 0), Tone(a, -0.25), Tone(b, -0.2), Tone(a, 0.03), Tone(b, -0.35)];
    }

    static Vector3[] FromCover(BitmapSource cover)
    {
        const int size = 16;
        var px = new byte[size * size * 4];
        try
        {
            var small = new FormatConvertedBitmap(new TransformedBitmap(cover, new ScaleTransform((double)size / cover.PixelWidth, (double)size / cover.PixelHeight)), PixelFormats.Bgra32, null, 0);
            small.CopyPixels(new System.Windows.Int32Rect(0, 0, Math.Min(size, small.PixelWidth), Math.Min(size, small.PixelHeight)), px, size * 4, 0);
        }
        catch (Exception e) when (e is NotSupportedException or ArgumentException or InvalidOperationException) { return Colors(DefaultMain, DefaultOther, false); }
        var list = new List<(double H, double Ink, double Score, double S)>();
        for (var i = 0; i < px.Length; i += 4)
        {
            var (h, s, v) = Hsv(px[i + 2] / 255.0, px[i + 1] / 255.0, px[i] / 255.0);
            list.Add((h, s * v, s * (0.3 + v) * (v > 0.15 ? 1 : 0.1), s));
        }
        var main = list.MaxBy(p => p.Score);
        if (main.S < 0.15) return Colors(DefaultMain, DefaultOther, false);
        (double H, double Ink, double Score, double S)? other = null;
        var best = -1.0;
        foreach (var p in list)
            if (HueDiff(p.H, main.H) > 40 && p.Score > best) (best, other) = (p.Score, p);
        double Ink(IEnumerable<(double H, double Ink, double Score, double S)> l) => l.Sum(p => p.Ink);
        var mono = other == null || Ink(list.Where(p => HueDiff(p.H, other.Value.H) < 25)) < Ink(list) * 0.08;
        return Colors(main.H, other?.H ?? (main.H + 40) % 360, mono);
    }

    void SetCover(BitmapSource? cover)
    {
        _cover = cover;
        var version = ++_version;
        if (cover == null) { _track = Colors(DefaultMain, DefaultOther, false); return; }
        if (!cover.IsFrozen) { _track = FromCover(cover); return; }
        Task.Run(() => FromCover(cover)).ContinueWith(t =>
        {
            if (version == _version && t.IsCompletedSuccessfully) _track = t.Result;
        }, TaskScheduler.FromCurrentSynchronizationContext());
    }

    const double React = 1.12;

    public void Step(VizFrame f, double dt, bool playing, bool still, BitmapSource? cover, Vector3[]? own = null)
    {
        if (!_coverSet || !ReferenceEquals(cover, _cover)) { _coverSet = true; SetCover(cover); }
        var k = (float)(1 - Math.Exp(-dt / 0.22));
        var want = own ?? (playing ? _track : Rest);
        for (var i = 0; i < 5; i++) _pal[i] += (want[i] - _pal[i]) * k;
        _rest += ((playing ? 0 : 1) - _rest) * k;
        _flow += dt * (0.34 * _rest + (1 - _rest) * (0.6 + 0.3 * f.Level)) * (still ? 0.25 : 1);
        var damp = (1 - _rest) * (still ? 0.3 : 1);
        _low = Math.Max(Math.Min(1, f.Bass * React) * damp, _low - 0.5 * dt);
        _mid = Math.Max(Math.Min(1, f.Mid * React) * damp, _mid - 0.5 * dt);
        _high = Math.Max(Math.Min(1, f.High * React) * damp, _high - 0.5 * dt);
        (f.Flow, f.Bass, f.Mid, f.High, f.Calm) = (_flow, _low, _mid, _high, _rest);
        for (var i = 0; i < 5; i++) f.Ring[i] = _pal[i];
        if (still) for (var i = 0; i < VizFrame.Bands; i++) f.P[i] *= 0.2;
    }
}
