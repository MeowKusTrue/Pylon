using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Media3D;
using System.Windows.Media.Imaging;

namespace Pylon;

/// <summary>GPU background of a visualizer scene: a ps_3_0 shader (Shaders/&lt;Id&gt;.ps) fed with constants c0..c9 and a 64x1 band texture on s1.</summary>
public sealed class SceneEffect : ShaderEffect
{
    public const int Texels = 64;
    static readonly Dictionary<string, PixelShader?> Cache = [];
    static readonly DependencyProperty InputProp = RegisterPixelShaderSamplerProperty("Input", typeof(SceneEffect), 0);
    static readonly DependencyProperty BandsProp = RegisterPixelShaderSamplerProperty("Bands", typeof(SceneEffect), 1);
    static readonly DependencyProperty[] Regs = [.. Enumerable.Range(0, 10).Select(i =>
        DependencyProperty.Register("C" + i, typeof(Point4D), typeof(SceneEffect), new UIPropertyMetadata(new Point4D(), PixelShaderConstantCallback(i))))];

    readonly WriteableBitmap _tex = new(Texels, 1, 96, 96, PixelFormats.Bgra32, null);
    readonly byte[] _buf = new byte[Texels * 4];

    public static int Refused;
    static SceneEffect() => PixelShader.InvalidPixelShaderEncountered += (_, _) => { Refused++; ErrorLog.Note("scene shader", "the GPU refused a scene shader"); };

    public static bool Supported => RenderCapability.IsPixelShaderVersionSupported(3, 0)
        && RenderOptions.ProcessRenderMode != System.Windows.Interop.RenderMode.SoftwareOnly && !Settings.Bool("perf.softwareui") && Refused == 0 && RenderCapability.MaxPixelShaderInstructionSlots(3, 0) >= 512;

    static PixelShader? Load(string id)
    {
        if (Cache.TryGetValue(id, out var cached)) return cached;
        PixelShader? ps = null;
        try
        {
            var info = Application.GetResourceStream(new Uri($"pack://application:,,,/Shaders/{id}.ps"));
            if (info != null)
            {
                using var stream = info.Stream;
                ps = new PixelShader();
                ps.SetStreamSource(stream);
            }
            else ErrorLog.Note("scene shader", $"{id}.ps is missing");
        }
        catch (Exception e)
        {
            ps = null;
            ErrorLog.Note("scene shader", $"{id}.ps: {e.Message}");
        }
        Cache[id] = ps;
        return ps;
    }

    public static bool Has(string id) => Supported && Load(id) != null;

    public SceneEffect(string id)
    {
        PixelShader = Load(id);
        for (var k = 0; k < Texels; k++) _buf[k * 4 + 3] = 255;
        SetValue(BandsProp, new ImageBrush(_tex) { Stretch = Stretch.Fill });
        UpdateShaderValue(InputProp);
    }

    public void Set(int reg, double x, double y, double z, double w) => SetValue(Regs[reg], new Point4D(x, y, z, w));

    public void SetBands(double[] levels)
    {
        var last = levels.Length - 1;
        for (var j = 0; j < Texels; j++)
        {
            var p = j * last / (double)(Texels - 1);
            var i = (int)p;
            var v = levels[i] + (levels[Math.Min(last, i + 1)] - levels[i]) * (p - i);
            var b = (byte)(Math.Clamp(v, 0, 1) * 255);
            _buf[j * 4] = _buf[j * 4 + 1] = _buf[j * 4 + 2] = b;
        }
        _tex.WritePixels(new Int32Rect(0, 0, Texels, 1), _buf, Texels * 4, 0);
    }
}
