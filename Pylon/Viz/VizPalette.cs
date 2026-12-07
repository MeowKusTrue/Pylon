using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Pylon;

public static class VizPalette
{
    const int Size = 48;

    record struct Hsv(double H, double S, double V, double W);

    static Hsv ToHsv(double r, double g, double b, double w = 0)
    {
        double max = Math.Max(r, Math.Max(g, b)), d = max - Math.Min(r, Math.Min(g, b)), h = 0;
        if (d > 0)
        {
            h = (max == r ? (g - b) / d % 6 : max == g ? (b - r) / d + 2 : (r - g) / d + 4) / 6;
            if (h < 0) h += 1;
        }
        return new(h, max > 0 ? d / max : 0, max, w);
    }

    static Color FromHsv(double h, double s, double v)
    {
        byte F(int n)
        {
            var k = (n + h * 6) % 6;
            return (byte)Math.Round(Math.Clamp(v - v * s * Math.Max(0, Math.Min(k, Math.Min(4 - k, 1))), 0, 1) * 255);
        }
        return Color.FromRgb(F(5), F(3), F(1));
    }

    public static Color[] From(Color c) => Finalize([ToHsv(c.R / 255.0, c.G / 255.0, c.B / 255.0)]);

    static Color[] Finalize(List<Hsv> clusters)
    {
        var pick = new List<Hsv>();
        foreach (var c in clusters)
        {
            if (pick.Count == 5) break;
            if (pick.All(p => Math.Min(Math.Abs(p.H - c.H), 1 - Math.Abs(p.H - c.H)) >= 0.055)) pick.Add(c);
        }
        var dom = pick[0];
        for (var k = 1; pick.Count < 5; k++)
        {
            var sign = k % 2 == 1 ? 1 : -1;
            pick.Add(new((dom.H + sign * ((k + 1) / 2) * 0.05 + 1) % 1, dom.S, Math.Min(1, dom.V * (sign > 0 ? 1.12 : 0.82)), 0));
        }
        var norm = pick.Select(c => c with { S = Math.Clamp(c.S * 1.15, 0.45, 0.95), V = Math.Clamp(c.V * 1.1, 0.55, 1) }).ToList();
        var top = norm.Take(3).OrderBy(c => c.V * (1.2 - 0.4 * c.S)).Select((c, i) => FromHsv(c.H, c.S, i == 0 ? c.V * 0.75 : c.V));
        return [.. top, .. norm.OrderBy(c => c.H).Select(c => FromHsv(c.H, c.S, c.V))];
    }

    public static Color[]? Extract(BitmapSource cover)
    {
        var px = new byte[Size * Size * 4];
        try
        {
            var small = new FormatConvertedBitmap(new TransformedBitmap(cover, new ScaleTransform((double)Size / cover.PixelWidth, (double)Size / cover.PixelHeight)), PixelFormats.Bgra32, null, 0);
            small.CopyPixels(new System.Windows.Int32Rect(0, 0, Math.Min(Size, small.PixelWidth), Math.Min(Size, small.PixelHeight)), px, Size * 4, 0);
        }
        catch (Exception e) when (e is NotSupportedException or ArgumentException or InvalidOperationException) { return null; }
        var points = new List<(double R, double G, double B)>();
        for (var i = 0; i < px.Length; i += 4)
        {
            double r = px[i + 2] / 255.0, g = px[i + 1] / 255.0, b = px[i] / 255.0;
            var c = ToHsv(r, g, b);
            if (c.V >= 0.14 && c.S >= 0.16) points.Add((r, g, b));
        }
        if (points.Count < 25) return null;
        static double Dist((double R, double G, double B) a, (double R, double G, double B) b) => (a.R - b.R) * (a.R - b.R) + (a.G - b.G) * (a.G - b.G) + (a.B - b.B) * (a.B - b.B);
        static double Vivid((double R, double G, double B) p) { var c = ToHsv(p.R, p.G, p.B); return c.S * c.V; }
        var centers = new List<(double R, double G, double B)> { points.MaxBy(Vivid) };
        while (centers.Count < 8)
        {
            var far = points[0];
            double farthest = -1;
            foreach (var p in points)
            {
                var m = double.MaxValue;
                foreach (var c in centers) m = Math.Min(m, Dist(c, p));
                if (m > farthest) (farthest, far) = (m, p);
            }
            if (farthest < 1e-4) break;
            centers.Add(far);
        }
        var count = new int[centers.Count];
        for (var it = 0; it < 12; it++)
        {
            var sum = new (double R, double G, double B)[centers.Count];
            Array.Clear(count);
            foreach (var p in points)
            {
                var best = 0;
                var bd = double.MaxValue;
                for (var i = 0; i < centers.Count; i++)
                {
                    var m = Dist(centers[i], p);
                    if (m < bd) (bd, best) = (m, i);
                }
                sum[best] = (sum[best].R + p.R, sum[best].G + p.G, sum[best].B + p.B);
                count[best]++;
            }
            for (var i = 0; i < centers.Count; i++)
                if (count[i] > 0) centers[i] = (sum[i].R / count[i], sum[i].G / count[i], sum[i].B / count[i]);
        }
        var clusters = centers.Select((c, i) => { var h = ToHsv(c.R, c.G, c.B); return h with { W = count[i] * (0.5 + h.S) }; })
            .Where(c => c.W > points.Count * 0.02).OrderByDescending(c => c.W).ToList();
        return clusters.Count > 0 ? Finalize(clusters) : null;
    }
}
