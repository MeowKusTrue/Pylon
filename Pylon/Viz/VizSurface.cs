using System.IO;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;
using D9 = Vortice.Direct3D9;

namespace Pylon;

/// <summary>GPU visualizer: D3D11 draws the scene in half floats, bloom, then ACES into a shared texture that D3D9Ex hands to a D3DImage. Draws <see cref="Frame"/> at up to MaxFps while Running and on screen.</summary>
public sealed class VizSurface : FrameworkElement, IDisposable
{
    const int ArtSize = 512, MaxMips = 6;

    [StructLayout(LayoutKind.Sequential)]
    struct SceneConsts
    {
        public Vector2 Res;
        public float Time, Flow;
        public Vector3 Orb;
        public float CoverOn, Gain;
        public Vector3 Pad;
        public Vector4 Bands, Rhythm, Extra, Var, Drums, H0, H1, P0, P1, BF0, BF1, C0, C1, C2, Pal0, Pal1, Pal2, Pal3, Pal4;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct PostConsts
    {
        public Vector2 Texel;
        public float Pre, Thresh;
        public Vector2 Res;
        public float BloomK, Exp;
        public Vector4 Orb, Text, Bg0, Bg1;
    }

    static int _failures;
    public static bool Supported => _failures < 3 && RenderCapability.Tier >> 16 >= 2 && RenderOptions.ProcessRenderMode != RenderMode.SoftwareOnly && !Settings.Bool("perf.softwareui");

    public readonly VizFrame Frame = new();
    public static readonly Dictionary<string, (float Scale, float Thresh, float Bloom, float Exposure, bool CoverInside)> Looks = new()
    {
        ["Plasma"] = (0.5f, 0.8f, 0.3f, 1, true),
        ["Sphere"] = (1, 1, 0.35f, 1, true),
        ["Cloud"] = (1, 1, 0.3f, 1, true),
        ["Vibe"] = (0.5f, 0.45f, 0.5f, 1.05f, false),
        ["Rays"] = (0.75f, 0.55f, 0.55f, 1, false),
        ["Aura"] = (1, 9, 0, 1.3f, false),
    };
    public bool Sharp;
    public Func<bool>? ArtHidden;
    public Action<bool>? ArtShown;
    string _style = "Plasma";
    public string Style
    {
        get => _style;
        set
        {
            if (_style == value) return;
            _style = value;
            Drop(ref _scenePs);
        }
    }
    public double MaxFps = 60;

    readonly D3DImage[] _imgs = [new(), new()];
    readonly bool[] _bound = new bool[2];
    int _shown;
    readonly ID3D11Texture2D?[] _mipTex = new ID3D11Texture2D?[MaxMips];
    readonly ID3D11RenderTargetView?[] _mipRtv = new ID3D11RenderTargetView?[MaxMips];
    readonly ID3D11ShaderResourceView?[] _mipSrv = new ID3D11ShaderResourceView?[MaxMips];
    readonly int[] _mipW = new int[MaxMips], _mipH = new int[MaxMips];
    readonly byte[] _artPx = new byte[ArtSize * ArtSize * 4];
    int _mips, _w, _h, _sw, _sh, _back, _ok;
    double _q;
    (int, int) _want;
    long _wantAt;
    IntPtr _monitor;
    bool _pending, _pendingArt, _showsArt, _attached;
    ID3D11Query? _query;
    Task? _creating;
    readonly DispatcherTimer _expire = new() { Interval = TimeSpan.FromSeconds(60) };
    ID3D11Device? _dev;
    ID3D11DeviceContext? _ctx;
    ID3D11VertexShader? _vs;
    ID3D11PixelShader? _scenePs, _downPs, _upPs, _compPs;
    ID3D11Buffer? _cbScene, _cbPost;
    ID3D11SamplerState? _smp;
    ID3D11BlendState? _opaque, _add;
    ID3D11Texture2D? _sceneTex, _artTex;
    readonly ID3D11Texture2D?[] _final = new ID3D11Texture2D?[2];
    readonly ID3D11RenderTargetView?[] _finalRtv = new ID3D11RenderTargetView?[2];
    ID3D11RenderTargetView? _sceneRtv;
    ID3D11ShaderResourceView? _sceneSrv, _artSrv;
    D9.IDirect3D9Ex? _d9;
    D9.IDirect3DDevice9Ex? _d9dev;
    readonly D9.IDirect3DTexture9?[] _tex9 = new D9.IDirect3DTexture9?[2];
    readonly D9.IDirect3DSurface9?[] _surface = new D9.IDirect3DSurface9?[2];
    BitmapSource? _art;
    bool _artOn, _running, _hooked;
    SceneConsts _sc;
    PostConsts _pc;
    TimeSpan _lastTime, _lastFrame;
    DpiScale _dpi = new(1, 1);
    Window? _window;

    [DllImport("user32.dll")] static extern IntPtr GetDesktopWindow();
    [DllImport("user32.dll")] static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);

    IntPtr CurrentMonitor() => MonitorFromWindow((PresentationSource.FromVisual(this) as HwndSource)?.Handle ?? IntPtr.Zero, 2);

    public VizSurface()
    {
        IsHitTestVisible = false;
        IsVisibleChanged += (_, _) => Sync();
        foreach (var im in _imgs) im.IsFrontBufferAvailableChanged += (_, _) => { if (!im.IsFrontBufferAvailable) Free(); };
        _expire.Tick += (_, _) => Free();
    }

    public bool Running
    {
        get => _running;
        set
        {
            if (_running == value) return;
            _running = value;
            Sync();
            if (value) _expire.Stop();
            else
            {
                FreeSize();
                _expire.Start();
            }
        }
    }

    public void Dispose()
    {
        Running = false;
        Free();
    }

    void Sync()
    {
        var on = _running && IsVisible && Supported;
        if (on == _hooked) return;
        _hooked = on;
        if (on)
        {
            _window = Window.GetWindow(this);
            _dpi = VisualTreeHelper.GetDpi(this);
            CompositionTarget.Rendering += OnRendering;
        }
        else CompositionTarget.Rendering -= OnRendering;
    }

    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi) => _dpi = newDpi;

    protected override void OnRender(DrawingContext dc) => dc.DrawImage(_imgs[_shown], new Rect(RenderSize));

    void OnRendering(object? sender, EventArgs e)
    {
        var t = ((RenderingEventArgs)e).RenderingTime;
        if (t == _lastTime) return;
        _lastTime = t;
        if (!Supported) { Running = false; return; }
        if (_window?.WindowState == WindowState.Minimized || ActualWidth < 1 || ActualHeight < 1 || !_imgs[0].IsFrontBufferAvailable) return;
        try
        {
            if (_dev != null && CurrentMonitor() != _monitor) Free();
            if (_pending && !Present()) return;
            if ((t - _lastFrame).TotalSeconds < 1 / Math.Max(1, MaxFps) - 0.004) return;
            _lastFrame = t;
            Draw();
        }
        catch (Exception ex)
        {
            _failures++;
            _ok = 0;
            ErrorLog.Note("visualizer", ex.Message);
            Free();
        }
    }

    bool Present()
    {
        var done = _ctx!.GetData(_query!, IntPtr.Zero, 0, AsyncGetDataFlags.None);
        if (_dev!.DeviceRemovedReason.Failure) throw new InvalidOperationException("GPU device lost: " + _dev.DeviceRemovedReason);
        done.CheckError();
        if (done.Code != 0) return false;
        _pending = false;
        var img = _imgs[_back];
        img.Lock();
        try
        {
            if (!_bound[_back])
            {
                img.SetBackBuffer(D3DResourceType.IDirect3DSurface9, _surface[_back]!.NativePointer, true);
                _bound[_back] = _attached = true;
            }
            img.AddDirtyRect(new Int32Rect(0, 0, _w, _h));
        }
        finally { img.Unlock(); }
        _shown = _back;
        InvalidateVisual();
        _back ^= 1;
        Shows(_pendingArt);
        if (++_ok >= 120) _failures = _ok = 0;
        return true;
    }

    void Shows(bool art)
    {
        if (_showsArt == art) return;
        _showsArt = art;
        ArtShown?.Invoke(art);
    }

    void Draw()
    {
        int w = Math.Max(1, (int)Math.Round(ActualWidth * _dpi.DpiScaleX)), h = Math.Max(1, (int)Math.Round(ActualHeight * _dpi.DpiScaleY));
        double q = Sharp ? 1 : Looks[_style].Scale;
        if (_dev == null)
        {
            if (_creating == null) { _monitor = CurrentMonitor(); _creating = Task.Run(Create); }
            if (!_creating.IsCompleted) return;
            var made = _creating;
            _creating = null;
            made.GetAwaiter().GetResult();
        }
        _scenePs ??= _dev!.CreatePixelShader(Bytes(_style));
        if (_surface[0] == null || q != _q) Resize(w, h, q);
        else if (w != _w || h != _h)
        {
            if (_want != (w, h)) (_want, _wantAt) = ((w, h), Environment.TickCount64);
            else if (Environment.TickCount64 - _wantAt >= 150) Resize(w, h, q);
        }
        if (!ReferenceEquals(Frame.Art, _art)) UploadArt(Frame.Art);
        Fill();
        var ctx = _ctx!;
        ctx.UpdateSubresource(in _sc, _cbScene!);
        ctx.IASetPrimitiveTopology(PrimitiveTopology.TriangleList);
        ctx.VSSetShader(_vs!);
        ctx.PSSetSampler(0, _smp!);
        ctx.PSSetConstantBuffer(0, _cbScene!);
        ctx.PSSetConstantBuffer(1, _cbPost!);
        ctx.OMSetBlendState(_opaque!);
        Bind(_sceneRtv!, _sw, _sh);
        ctx.PSSetShader(_scenePs!);
        ctx.PSSetShaderResource(2, (_artOn ? _artSrv : null)!);
        ctx.Draw(3, 0);
        ctx.PSSetShader(_downPs!);
        var src = _sceneSrv;
        int srcW = _sw, srcH = _sh;
        for (var i = 0; i < _mips; i++)
        {
            Bind(_mipRtv[i]!, _mipW[i], _mipH[i]);
            Post(1f / srcW, 1f / srcH, i == 0 ? 1 : 0);
            ctx.PSSetShaderResource(0, src!);
            ctx.Draw(3, 0);
            (src, srcW, srcH) = (_mipSrv[i], _mipW[i], _mipH[i]);
        }
        ctx.PSSetShader(_upPs!);
        ctx.OMSetBlendState(_add!);
        for (var i = _mips - 1; i > 0; i--)
        {
            Bind(_mipRtv[i - 1]!, _mipW[i - 1], _mipH[i - 1]);
            Post(1f / _mipW[i], 1f / _mipH[i], 0);
            ctx.PSSetShaderResource(0, _mipSrv[i]!);
            ctx.Draw(3, 0);
        }
        ctx.OMSetBlendState(_opaque!);
        ctx.PSSetShader(_compPs!);
        Bind(_finalRtv[_back]!, _w, _h);
        Post(0, 0, 0);
        ctx.PSSetShaderResource(0, _sceneSrv!);
        ctx.PSSetShaderResource(1, _mipSrv[0]!);
        ctx.Draw(3, 0);
        ctx.End(_query!);
        ctx.Flush();
        _pending = true;
        _pendingArt = Looks[_style].CoverInside && ArtHidden?.Invoke() != false && (_sc.CoverOn > 0 || Frame.Art == null && Frame.Cover != null);
    }

    void Bind(ID3D11RenderTargetView rtv, int w, int h)
    {
        var ctx = _ctx!;
        ctx.PSSetShaderResource(0, null!);
        ctx.PSSetShaderResource(1, null!);
        ctx.OMSetRenderTargets(rtv);
        ctx.RSSetViewport(0, 0, w, h, 0, 1);
    }

    void Post(float tx, float ty, float pre)
    {
        _pc.Texel = new(tx, ty);
        _pc.Pre = pre;
        _ctx!.UpdateSubresource(in _pc, _cbPost!);
    }

    static Vector4 V(double x, double y, double z, double w) => new((float)x, (float)y, (float)z, (float)w);

    static Vector3 Ring(Vector3[] r, double x)
    {
        x = (x % 1 + 1) % 1 * 5;
        var i = (int)Math.Floor(x) % 5;
        var f = (float)(x - Math.Floor(x));
        f = f * f * (3 - 2 * f);
        return Vector3.Lerp(r[i], r[(i + 1) % 5], f);
    }

    static Vector3 BandCol(VizFrame f, int i) => Vector3.Lerp(Ring(f.Ring, i / 8.0), Ring(f.Ring, i / 8.0 + f.ChromaHue), (float)(f.ChromaStrength * 0.6));

    double Radius(double cover) => _style == "Aura" ? Math.Max(cover * 1.9, Math.Min(ActualWidth, ActualHeight) * 0.3) : !Looks[_style].CoverInside ? cover : ArtHidden?.Invoke() == false ? cover * 1.3 : (_artOn || Frame.Art == null) && ArtHidden?.Invoke() == true ? Math.Min(cover, Math.Min(ActualHeight * 0.21, ActualWidth * 0.17)) : cover;

    void Fill()
    {
        var f = Frame;
        double dx = _w / ActualWidth, dy = _h / ActualHeight;
        float W = _w, H = _h, s = (float)_sw / _w;
        var orb = f.Cover is Rect c && c.Width > 0
            ? new Vector3((float)((c.X + c.Width / 2) * dx), (float)(H - (c.Y + c.Height / 2) * dy), (float)(Radius(c.Width / 2) * dx * 1.02))
            : new Vector3(W / 2, H / 2, Math.Min(W, H) * 0.2f);
        var text = f.Text is Rect m && m.Width > 0
            ? new Vector4((float)((m.Left - 24) * dx), (float)(H - (m.Bottom + 24) * dy), (float)((m.Right + 24) * dx), (float)(H - (m.Top - 24) * dy))
            : new Vector4(-1e5f);

        _sc.Res = new(_sw, _sh);
        _sc.Time = (float)(f.Time % 3600);
        _sc.Flow = (float)f.Flow;
        _sc.Orb = new(MathF.Round(orb.X * s), MathF.Round(orb.Y * s), orb.Z * s);
        _sc.CoverOn = _artOn && f.Cover != null && ArtHidden?.Invoke() != false ? 1 : 0;
        _sc.Gain = (float)f.Gain;
        _sc.Bands = V(f.Bass, f.Mid, f.High, f.Level);
        _sc.Rhythm = V(f.Kick, f.Pulse, f.Centroid, f.Calm);
        _sc.Extra = V(f.Attack, f.Speed, f.ChromaHue, f.ChromaStrength);
        _sc.Var = V(f.Var[0], f.Var[1], f.Var[2], f.Var[3]);
        _sc.Drums = V(f.Kick, f.Snare, f.Clap, f.Voice);
        _sc.H0 = V(f.H[0], f.H[1], f.H[2], f.H[3]);
        _sc.H1 = V(f.H[4], f.H[5], f.H[6], f.H[7]);
        _sc.P0 = V(f.P[0], f.P[1], f.P[2], f.P[3]);
        _sc.P1 = V(f.P[4], f.P[5], f.P[6], f.P[7]);
        _sc.BF0 = V(f.BF[0], f.BF[1], f.BF[2], f.BF[3]);
        _sc.BF1 = V(f.BF[4], f.BF[5], f.BF[6], f.BF[7]);
        _sc.Pad = new(f.Own ? 1 : 0, 0, 0);
        _sc.C0 = new(f.Base[0], 0);
        _sc.C1 = new(f.Base[1], 0);
        _sc.C2 = new(f.Base[2], 0);
        _sc.Pal0 = new(f.Ring[0], 0);
        _sc.Pal1 = new(f.Ring[1], 0);
        _sc.Pal2 = new(f.Ring[2], 0);
        _sc.Pal3 = new(f.Ring[3], 0);
        _sc.Pal4 = new(f.Ring[4], 0);

        Vector3 glow = default;
        for (var i = 0; i < VizFrame.Bands; i++) glow += BandCol(f, i) * (float)((0.5 * f.H[i] + f.P[i]) * f.Gain / VizFrame.Bands);
        Vector3 c0 = f.Base[0], c1 = f.Base[1];
        var look = Looks[_style];
        _pc.Thresh = look.Thresh;
        _pc.Res = new(W, H);
        _pc.BloomK = look.Bloom;
        _pc.Exp = look.Exposure;
        _pc.Orb = new(orb, 0);
        _pc.Text = text;
        _pc.Bg0 = new(0.0022f + c0.X * 0.012f, 0.0022f + c0.Y * 0.012f, 0.003f + c0.Z * 0.012f, _style == "Aura" && f.Inv == 0 ? 1 : 0);
        _pc.Bg1 = new(c1 * 0.025f + c0 * 0.02f + glow * 0.09f, f.Inv == 0 ? 0 : f.Inv > 0 ? 1.25f : -1);
    }

    static byte[] Bytes(string id)
    {
        var info = Application.GetResourceStream(new Uri($"pack://application:,,,/Viz/Shaders/{id}.cso")) ?? throw new FileNotFoundException(id + ".cso is missing");
        using var s = info.Stream;
        using var m = new MemoryStream();
        s.CopyTo(m);
        return m.ToArray();
    }

    void Create()
    {
        FeatureLevel[] levels = [FeatureLevel.Level_11_1, FeatureLevel.Level_11_0];
        ID3D11Device? dev = null;
        ID3D11DeviceContext? ctx = null;
        _d9 = D9.D3D9.Direct3DCreate9Ex();
        try
        {
            uint a = 0;
            while (a < _d9.AdapterCount && _d9.GetAdapterMonitor(a) != _monitor) a++;
            if (a == _d9.AdapterCount) a = 0;
            var luid = _d9.GetAdapterLuid(a);
            using var factory = DXGI.CreateDXGIFactory1<IDXGIFactory4>();
            using var adapter = factory.EnumAdapterByLuid<IDXGIAdapter1>(new Vortice.Luid(luid.LowPart, luid.HighPart));
            D3D11.D3D11CreateDevice(adapter, DriverType.Unknown, DeviceCreationFlags.BgraSupport, levels, out dev, out ctx).CheckError();
            _d9dev = Device9(a);
        }
        catch (Exception e)
        {
            ErrorLog.Note("visualizer", "adapter: " + e.Message);
            ctx?.Dispose();
            dev?.Dispose();
            D3D11.D3D11CreateDevice(IntPtr.Zero, DriverType.Hardware, DeviceCreationFlags.BgraSupport, levels, out dev, out ctx).CheckError();
            _d9dev = Device9(0);
        }
        (_dev, _ctx) = (dev, ctx);
        _query = dev!.CreateQuery(QueryType.Event, QueryFlags.None);
        _vs = dev.CreateVertexShader(Bytes("Vs"));
        _downPs = dev.CreatePixelShader(Bytes("Down"));
        _upPs = dev.CreatePixelShader(Bytes("Up"));
        _compPs = dev.CreatePixelShader(Bytes("Composite"));
        _cbScene = dev.CreateBuffer((uint)Unsafe.SizeOf<SceneConsts>(), BindFlags.ConstantBuffer, ResourceUsage.Default, CpuAccessFlags.None, ResourceOptionFlags.None, 0);
        _cbPost = dev.CreateBuffer((uint)Unsafe.SizeOf<PostConsts>(), BindFlags.ConstantBuffer, ResourceUsage.Default, CpuAccessFlags.None, ResourceOptionFlags.None, 0);
        _smp = dev.CreateSamplerState(SamplerDescription.LinearClamp);
        _opaque = dev.CreateBlendState(BlendDescription.Opaque);
        _add = dev.CreateBlendState(new BlendDescription(Blend.One, Blend.One));
    }

    D9.IDirect3DDevice9Ex Device9(uint adapter) => _d9!.CreateDeviceEx(adapter, D9.DeviceType.Hardware, IntPtr.Zero, D9.CreateFlags.HardwareVertexProcessing | D9.CreateFlags.Multithreaded | D9.CreateFlags.FpuPreserve,
        new D9.PresentParameters { Windowed = true, SwapEffect = D9.SwapEffect.Discard, DeviceWindowHandle = GetDesktopWindow(), PresentationInterval = D9.PresentInterval.Default, BackBufferWidth = 1, BackBufferHeight = 1 });

    (ID3D11Texture2D, ID3D11RenderTargetView, ID3D11ShaderResourceView) Target(int w, int h)
    {
        var tex = _dev!.CreateTexture2D(new Texture2DDescription(Format.R16G16B16A16_Float, (uint)w, (uint)h, 1, 1, BindFlags.RenderTarget | BindFlags.ShaderResource));
        return (tex, _dev.CreateRenderTargetView(tex), _dev.CreateShaderResourceView(tex));
    }

    void Resize(int w, int h, double q)
    {
        FreeSize(keepImage: true);
        (_w, _h, _q) = (w, h, q);
        var k = Math.Min(q, Math.Sqrt(1920.0 * 1080 / ((double)w * h)));
        _sw = Math.Max(1, (int)(w * k));
        _sh = Math.Max(1, (int)(h * k));
        (_sceneTex, _sceneRtv, _sceneSrv) = Target(_sw, _sh);
        int mw = _sw, mh = _sh;
        for (_mips = 0; _mips < MaxMips;)
        {
            mw = Math.Max(1, mw >> 1);
            mh = Math.Max(1, mh >> 1);
            (_mipTex[_mips], _mipRtv[_mips], _mipSrv[_mips]) = Target(mw, mh);
            (_mipW[_mips], _mipH[_mips]) = (mw, mh);
            _mips++;
            if (Math.Min(mw, mh) <= 8) break;
        }
        for (var i = 0; i < 2; i++)
        {
            _final[i] = _dev!.CreateTexture2D(new Texture2DDescription(Format.B8G8R8A8_UNorm, (uint)w, (uint)h, 1, 1, BindFlags.RenderTarget | BindFlags.ShaderResource, ResourceUsage.Default, CpuAccessFlags.None, 1, 0, ResourceOptionFlags.Shared));
            _finalRtv[i] = _dev.CreateRenderTargetView(_final[i]!);
            IntPtr handle;
            using (var res = _final[i]!.QueryInterface<IDXGIResource>()) handle = res.SharedHandle;
            _tex9[i] = _d9dev!.CreateTexture((uint)w, (uint)h, 1, D9.Usage.RenderTarget, D9.Format.A8R8G8B8, D9.Pool.Default, ref handle);
            _surface[i] = _tex9[i]!.GetSurfaceLevel(0);
        }
    }

    void UploadArt(BitmapSource? bmp)
    {
        _art = bmp;
        _artOn = false;
        if (bmp == null || !Pixels(bmp)) return;
        if (_artTex == null)
        {
            _artTex = _dev!.CreateTexture2D(new Texture2DDescription(Format.B8G8R8A8_UNorm, ArtSize, ArtSize, 1, 0, BindFlags.ShaderResource | BindFlags.RenderTarget, ResourceUsage.Default, CpuAccessFlags.None, 1, 0, ResourceOptionFlags.GenerateMips));
            _artSrv = _dev.CreateShaderResourceView(_artTex);
        }
        _ctx!.UpdateSubresource(_artPx, _artTex, 0, ArtSize * 4);
        _ctx.GenerateMips(_artSrv!);
        _artOn = true;
    }

    bool Pixels(BitmapSource src)
    {
        try
        {
            var s = Math.Min(src.PixelWidth, src.PixelHeight);
            if (s < 1) return false;
            BitmapSource b = src.PixelWidth != src.PixelHeight ? new CroppedBitmap(src, new Int32Rect((src.PixelWidth - s) / 2, (src.PixelHeight - s) / 2, s, s)) : src;
            b = new FormatConvertedBitmap(new TransformedBitmap(b, new ScaleTransform((double)ArtSize / s, (double)ArtSize / s)), PixelFormats.Bgra32, null, 0);
            b.CopyPixels(new Int32Rect(0, 0, Math.Min(ArtSize, b.PixelWidth), Math.Min(ArtSize, b.PixelHeight)), _artPx, ArtSize * 4, 0);
            return true;
        }
        catch (Exception e) when (e is NotSupportedException or ArgumentException or InvalidOperationException or IOException or FormatException) { return false; }
    }

    static void Drop<T>(ref T? o) where T : class, IDisposable
    {
        o?.Dispose();
        o = null;
    }

    void FreeSize(bool keepImage = false)
    {
        if (!keepImage)
        {
            Shows(false);
            if (_attached)
            {
                foreach (var im in _imgs)
                {
                    im.Lock();
                    try { im.SetBackBuffer(D3DResourceType.IDirect3DSurface9, IntPtr.Zero); }
                    finally { im.Unlock(); }
                }
                _attached = false;
            }
        }
        _bound[0] = _bound[1] = false;
        _ctx?.ClearState();
        for (var i = 0; i < 2; i++)
        {
            Drop(ref _surface[i]);
            Drop(ref _tex9[i]);
            Drop(ref _finalRtv[i]);
            Drop(ref _final[i]);
        }
        _pending = false;
        _back = 0;
        Drop(ref _sceneSrv);
        Drop(ref _sceneRtv);
        Drop(ref _sceneTex);
        for (var i = 0; i < MaxMips; i++)
        {
            Drop(ref _mipSrv[i]);
            Drop(ref _mipRtv[i]);
            Drop(ref _mipTex[i]);
        }
        _mips = _w = _h = 0;
    }

    void Free()
    {
        _expire.Stop();
        if (_creating != null)
        {
            try { _creating.Wait(); } catch (Exception) { }
            _creating = null;
        }
        FreeSize();
        Drop(ref _query);
        Drop(ref _artSrv);
        Drop(ref _artTex);
        Drop(ref _vs);
        Drop(ref _scenePs);
        Drop(ref _downPs);
        Drop(ref _upPs);
        Drop(ref _compPs);
        Drop(ref _cbScene);
        Drop(ref _cbPost);
        Drop(ref _smp);
        Drop(ref _opaque);
        Drop(ref _add);
        Drop(ref _ctx);
        Drop(ref _dev);
        Drop(ref _d9dev);
        Drop(ref _d9);
        _art = null;
        _artOn = false;
    }
}
