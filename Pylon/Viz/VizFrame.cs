using System.Numerics;
using System.Windows;
using System.Windows.Media.Imaging;

namespace Pylon;

/// <summary>Everything one visualizer frame needs: the prototype's shader inputs, pre-smoothed on the CPU. Bands: 0 30-60, 1 60-120, 2 120-250, 3 250-500, 4 0.5-1k, 5 1-2k, 6 2-5k, 7 5-12k Hz. Colors are linear RGB. Rects are in the surface's DIPs.</summary>
public sealed class VizFrame
{
    public const int Bands = 8;
    public double Time, Flow, Gain = 1.3;
    public double Bass, Mid, High, Level;
    public double Kick, Pulse, Centroid, Calm;
    public double Attack, Speed, ChromaHue, ChromaStrength;
    public double Snare, Clap, Voice;
    public bool Own;
    public int Inv;
    public readonly double[] H = new double[Bands], P = new double[Bands], BF = new double[Bands];
    public readonly double[] Var = new double[4];
    public readonly Vector3[] Base = new Vector3[3], Ring = new Vector3[5];
    public BitmapSource? Art;
    public Rect? Cover, Text;
}
