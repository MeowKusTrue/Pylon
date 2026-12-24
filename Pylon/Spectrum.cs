using System.Numerics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;

namespace Pylon;

/// <summary>Bar spectrum of what Pylon itself is playing. Draws nothing while inactive or when capture isn't available.</summary>
public class Spectrum : FrameworkElement
{
    const int Bars = 56;
    readonly double[] _levels = new double[Bars];
    bool _active, _idle, _hooked, _tapped;
    SolidColorBrush? _brush;

    /// <summary>The song's cover color instead of the theme's accent (null: the accent).</summary>
    public Color? Tint { get; set; }
    internal bool DebugHooked => _hooked;

    public Spectrum()
    {
        IsHitTestVisible = false;
        IsVisibleChanged += (_, _) => Sync();
        Motion.AsleepChanged += Sync;
    }

    /// <summary>Set while media is playing; the capture only runs when an active spectrum is on screen.</summary>
    public bool Active
    {
        get => _active;
        set { if (_active != value) { _active = value; Sync(); } }
    }

    /// <summary>Paused with a track loaded: a slow, quiet "breathing" pattern instead of the sound (no capture).</summary>
    public bool Idle
    {
        get => _idle;
        set { if (_idle != value) { _idle = value; Sync(); } }
    }

    void Sync()
    {
        var tap = _active && IsVisible && !Motion.Asleep;
        if (tap != _tapped)
        {
            _tapped = tap;
            if (tap) AudioTap.Subscribe();
            else AudioTap.Unsubscribe();
        }
        var on = (_active || _idle) && IsVisible && !Motion.Asleep && !(_idle && Motion.Lite);
        if (on == _hooked) return;
        _hooked = on;
        if (on) CompositionTarget.Rendering += Tick;
        else
        {
            CompositionTarget.Rendering -= Tick;
            Array.Clear(_levels);
            InvalidateVisual();
        }
    }

    readonly System.Diagnostics.Stopwatch _clock = System.Diagnostics.Stopwatch.StartNew();
    double _phase, _last, _next;

    void Tick(object? sender, EventArgs e)
    {
        var now = _clock.Elapsed.TotalSeconds;
        if (now < _next - 0.001) return; // 30 updates a second, whatever the monitor's rate
        var step = 1 / 30.0;
        _next = now - _next > step ? now + step : _next + step;
        var fall = 0.025 * Math.Min(8, (now - _last) * 60);
        if (!_active)
        {
            // idle: two slow waves drifting across, low, so each style keeps moving gently (bars sway, the wave rolls,
            // the pulse breathes); levels ease toward it, so pausing and playing blend instead of jumping
            var k = Math.Min(1, (now - _last) * 3);
            for (var i = 0; i < Bars; i++)
            {
                var x = i / (double)Bars;
                var goal = 0.12 + 0.08 * Math.Sin(now * 1.3 + x * 7) + 0.05 * Math.Sin(now * 0.7 - x * 13) * (1 - x * 0.5);
                _levels[i] += (goal - _levels[i]) * k;
            }
            _phase += (now - _last) * 0.35;
            _last = now;
            InvalidateVisual();
            return;
        }
        var bands = AudioTap.Bands(Bars);
        var gain = Math.Clamp(Settings.Num("ui.scenegain"), 0.5, 2);
        for (var i = 0; i < Bars; i++)
        {
            var v = Math.Min(1, bands[i] * gain);
            _levels[i] = v > _levels[i] ? _levels[i] + (v - _levels[i]) * 0.6 : Math.Max(v, _levels[i] - fall); // quick rise, slow fall
        }
        _phase += (now - _last) * (0.6 + 2.4 * _levels.Average()); // "Pulse" drifts faster when the music is loud
        _last = now;
        InvalidateVisual();
    }

#if DEBUG
    /// <summary>A fixed pattern instead of captured sound (snapshot tests have no audio to capture).</summary>
    public void DebugFill(double phase)
    {
        for (var i = 0; i < Bars; i++) _levels[i] = 0.25 + 0.6 * Math.Abs(Math.Sin(i * 0.23 + phase)) * (1 - i / (double)Bars * 0.6);
        _phase = phase * 3;
        CompositionTarget.Rendering -= Tick; // the silent test capture would zero it again
        _hooked = true;
        InvalidateVisual();
    }
#endif

    /// <summary>Settings → Interface → Spectrum style: Bars, Mirror, Wave or Pulse.</summary>
    public static string Style => Settings.Str("ui.spectrumstyle");

    /// <summary>The visualizer is on: one setting, shared by Settings and the right-click menu (1.9 and older also had ui.spectrum).</summary>
    public static bool On => Style != "Off";

    protected override void OnRender(DrawingContext dc)
    {
        if (!_hooked || ActualWidth <= 0) return;
        var color = (Settings.Str("ui.scenecolors") == "accent" ? null : Tint) ?? (TryFindResource("Accent") as SolidColorBrush)?.Color ?? Colors.Orange;
        if (_brush?.Color != color) { _brush = new SolidColorBrush(color); _brush.Freeze(); } // not a new brush 30 times a second
        double w = ActualWidth, h = ActualHeight;
        switch (Style)
        {
            case "Mirror": Mirror(dc, _brush, w, h); break;
            case "Wave": Wave(dc, color, w, h); break;
            case "Pulse": Pulse(dc, color, w, h); break;
            default: BarsFromBottom(dc, _brush, w, h); break;
        }
    }

    void BarsFromBottom(DrawingContext dc, Brush brush, double width, double height)
    {
        var slot = width / Bars;
        var w = Math.Max(1, slot * 0.62);
        var r = Math.Min(w / 2, 3);
        for (var i = 0; i < Bars; i++)
        {
            var h = _levels[i] * height;
            if (h < 1) continue; // silence draws nothing, not a dotted baseline
            dc.DrawRoundedRectangle(brush, null, new Rect(i * slot + (slot - w) / 2, height - h, w, h), r, r);
        }
    }

    /// <summary>Bars grow both ways from the middle line.</summary>
    void Mirror(DrawingContext dc, Brush brush, double width, double height)
    {
        var slot = width / Bars;
        var w = Math.Max(1, slot * 0.5);
        for (var i = 0; i < Bars; i++)
        {
            var h = Math.Max(2, _levels[i] * height);
            dc.DrawRoundedRectangle(brush, null, new Rect(i * slot + (slot - w) / 2, (height - h) / 2, w, h), w / 2, w / 2);
        }
    }

    /// <summary>A smooth curve through the bands (Catmull-Rom), filled with a fading gradient.</summary>
    void Wave(DrawingContext dc, Color color, double width, double height)
    {
        var slot = width / (Bars - 1);
        var pts = Enumerable.Range(0, Bars).Select(i => new Point(i * slot, height - 2 - _levels[i] * (height - 4))).ToArray();
        StreamGeometry Curve(bool closed)
        {
            var geo = new StreamGeometry();
            using (var g = geo.Open())
            {
                g.BeginFigure(closed ? new Point(0, height) : pts[0], closed, closed);
                if (closed) g.LineTo(pts[0], false, false);
                for (var i = 0; i < Bars - 1; i++)
                {
                    Point p0 = pts[Math.Max(0, i - 1)], p1 = pts[i], p2 = pts[i + 1], p3 = pts[Math.Min(Bars - 1, i + 2)];
                    g.BezierTo(new Point(p1.X + (p2.X - p0.X) / 6, p1.Y + (p2.Y - p0.Y) / 6), new Point(p2.X - (p3.X - p1.X) / 6, p2.Y - (p3.Y - p1.Y) / 6), p2, true, true);
                }
                if (closed) g.LineTo(new Point(width, height), false, false);
            }
            geo.Freeze();
            return geo;
        }
        var fill = new LinearGradientBrush(Color.FromArgb(150, color.R, color.G, color.B), Color.FromArgb(0, color.R, color.G, color.B), 90);
        fill.Freeze();
        var pen = new Pen(_brush!, 2) { LineJoin = PenLineJoin.Round };
        pen.Freeze();
        dc.DrawGeometry(fill, null, Curve(true));
        dc.DrawGeometry(null, pen, Curve(false));
    }

    /// <summary>
    /// Soft overlapping waves that breathe with the bass, the mids and the highs (in the spirit of Yandex Music's "My Wave"):
    /// each layer's height follows its band, and they drift faster when the music is loud.
    /// </summary>
    void Pulse(DrawingContext dc, Color color, double width, double height)
    {
        double Band(int from, int to) => _levels.Skip(from).Take(to - from).Average();
        (double Energy, double Freq, double Speed, byte Alpha)[] layers =
            [(Band(0, 8), 1.2, 0.7, 170), (Band(8, 26), 2.1, -1.1, 135), (Band(26, Bars), 3.3, 1.6, 110)];
        foreach (var (energy, freq, speed, alpha) in layers)
        {
            var amp = height * (0.12 + 0.8 * energy);
            var geo = new StreamGeometry();
            using (var g = geo.Open())
            {
                g.BeginFigure(new Point(0, height), true, true);
                for (var x = 0.0; x <= width + 1; x += 6)
                {
                    var t = x / width;
                    var y = height - amp * (0.55 + 0.45 * Math.Sin(t * Math.PI * 2 * freq + _phase * speed)) * Math.Sin(Math.PI * t); // fades out at both ends
                    g.LineTo(new Point(x, y), true, true);
                }
                g.LineTo(new Point(width, height), true, true);
            }
            geo.Freeze();
            var fill = new LinearGradientBrush(Color.FromArgb(alpha, color.R, color.G, color.B), Color.FromArgb(0, color.R, color.G, color.B), 90);
            fill.Freeze();
            dc.DrawGeometry(fill, null, geo);
        }
    }
}

/// <summary>
/// Captures Pylon's own audio output with WASAPI process loopback (Windows 10 2004+ / 11), so other apps' sound
/// never shows up. libVLC keeps playing through its normal output; this only listens.
/// </summary>
public static class AudioTap
{
    const int Rate = 48000, N = 2048;
    static readonly float[] Ring = new float[N], Side = new float[N];
    static readonly object Gate = new();
    static int _pos, _users, _gen;

    /// <summary>Player volume (1 = 100%). Loopback hears the stream after libVLC's cubic volume curve, so the bars undo it.</summary>
    public static double Volume { get; set; } = 1;

    static uint _target;

    static readonly List<(object Owner, uint Pid)> Claims = new();

    /// <summary>The process whose sound is captured, with its child processes (0: Pylon itself). The last claimer wins; changing the effective pid restarts a running capture.</summary>
    public static void Claim(object owner, uint pid)
    {
        if (Claims.Exists(c => c.Owner == owner && c.Pid == pid)) return;
        Claims.RemoveAll(c => c.Owner == owner);
        Claims.Add((owner, pid));
        Apply();
    }

    public static void Release(object owner)
    {
        Claims.RemoveAll(c => c.Owner == owner);
        Apply();
    }

    static void Apply()
    {
        var value = Claims.Count > 0 ? Claims[^1].Pid : 0;
        if (_target == value) return;
        _target = value;
        if (_users > 0) Start();
    }

    static Thread? _thread;
    static string? _logged;

    static void Start()
    {
        var old = _thread;
        var gen = ++_gen;
        _thread = new Thread(() =>
        {
            old?.Join(1000); // the old capture stops writing before the new one starts
            Clear();
            Loop(gen);
        }) { IsBackground = true, Name = "Spectrum capture" };
        _thread.Start();
    }

    public static void Subscribe()
    {
        if (_users++ > 0) return;
        Start();
    }

    public static void Unsubscribe()
    {
        if (--_users > 0) return;
        _gen++; // the capture thread sees the change and exits
        Clear();
    }

    static void Clear()
    {
        lock (Gate)
        {
            Array.Clear(Ring);
            Array.Clear(Side);
        }
    }

    internal static void Read(float[] mid, float[] side)
    {
        var k = (float)(1 / Math.Max(_target != 0 ? 1 : Math.Pow(Volume, 3), 1e-6));
        lock (Gate)
            for (var i = 0; i < N; i++)
            {
                var j = (_pos + i) % N;
                mid[i] = Ring[j] * k;
                side[i] = Side[j] * k;
            }
    }

    /// <summary>Log-spaced band levels 40 Hz … 16 kHz, 0..1.</summary>
    public static double[] Bands(int count)
    {
        var buf = Buf; // reused: a fresh 2048-value array every frame kept the garbage collector busy
        // the strip under the cover and the full-screen scene ask in the same frame: one FFT serves both
        if (Environment.TickCount64 - _fftAt > 12)
        {
            _fftAt = Environment.TickCount64;
            lock (Gate)
                for (var i = 0; i < N; i++)
                    buf[i] = Ring[(_pos + i) % N] * (0.5 - 0.5 * Math.Cos(2 * Math.PI * i / (N - 1))); // Hann window
            Fft(buf);
        }

        var result = new double[count];
        var dbs = new double[count];
        const double lo = 40, hi = 16000;
        for (var b = 0; b < count; b++)
        {
            var k0 = (int)(lo * Math.Pow(hi / lo, (double)b / count) * N / Rate);
            var k1 = Math.Max(k0 + 1, (int)(lo * Math.Pow(hi / lo, (double)(b + 1) / count) * N / Rate));
            double peak = 0;
            for (var k = k0; k < k1 && k < N / 2; k++) peak = Math.Max(peak, buf[k].Magnitude);
            dbs[b] = 20 * Math.Log10(peak / (N / 4.0) / Math.Max(_target != 0 ? 1 : Math.Pow(Volume, 3), 1e-6) + 1e-9); // 0 dB = full-scale sine at 100%
        }
        // a 54 dB window whose top follows the music's recent peak (jumps up, sinks ~3 dB/s), so quiet masters move too;
        // it never drops below -30 dB, or silence would show its noise
        var loudest = dbs.Max();
        var top = Tops.GetValueOrDefault(count, -6);
        top = loudest > top ? loudest : Math.Max(-30, top - 0.05);
        Tops[count] = top = Math.Min(top, -6);
        for (var b = 0; b < count; b++) result[b] = Math.Clamp((dbs[b] - (top - 54)) / 54, 0, 1);
        return result;
    }

    static readonly Dictionary<int, double> Tops = []; // per caller (band count): each follows the peak at its own pace
    static long _fftAt;
    static readonly Complex[] Buf = new Complex[N];

    internal static void Fft(Complex[] a)
    {
        for (int i = 1, j = 0; i < a.Length; i++)
        {
            var bit = a.Length >> 1;
            for (; (j & bit) != 0; bit >>= 1) j ^= bit;
            j ^= bit;
            if (i < j) (a[i], a[j]) = (a[j], a[i]);
        }
        for (var len = 2; len <= a.Length; len <<= 1)
        {
            var w = Complex.FromPolarCoordinates(1, -2 * Math.PI / len);
            for (var i = 0; i < a.Length; i += len)
            {
                Complex wk = 1;
                for (var k = 0; k < len / 2; k++, wk *= w)
                {
                    var u = a[i + k];
                    var v = a[i + k + len / 2] * wk;
                    a[i + k] = u + v;
                    a[i + k + len / 2] = u - v;
                }
            }
        }
    }

    static void Loop(int gen)
    {
        IAudioClient? client = null;
        IAudioCaptureClient? capture = null;
        var step = "activate";
        try
        {
            client = Activate();
            step = "initialize";
            var format = new WaveFormat { Tag = 3, Channels = 2, Rate = Rate, Bits = 32, BlockAlign = 8, BytesPerSec = Rate * 8 }; // float: low volumes keep their detail
            client.Initialize(0, 0x00020000 | 0x80000000, 2_000_000, 0, ref format, IntPtr.Zero); // shared, LOOPBACK | AUTOCONVERTPCM, 200 ms
            step = "service";
            var iid = typeof(IAudioCaptureClient).GUID;
            client.GetService(ref iid, out var service);
            capture = (IAudioCaptureClient)service;
            step = "start";
            client.Start();
            step = "read";
            while (Volatile.Read(ref _gen) == gen)
            {
                Thread.Sleep(15);
                while (capture.GetNextPacketSize(out var packet) == 0 && packet > 0)
                {
                    capture.GetBuffer(out var data, out var frames, out var flags, out _, out _);
                    lock (Gate)
                        for (var f = 0; f < frames; f++)
                        {
                            float l = (flags & 2) != 0 ? 0 : BitConverter.Int32BitsToSingle(Marshal.ReadInt32(data, f * 8)), r = (flags & 2) != 0 ? 0 : BitConverter.Int32BitsToSingle(Marshal.ReadInt32(data, f * 8 + 4)); // 2 = silent
                            (Ring[_pos], Side[_pos]) = ((l + r) / 2, (l - r) / 2);
                            _pos = (_pos + 1) % N;
                        }
                    capture.ReleaseBuffer(frames);
                }
            }
            client.Stop();
        }
        catch (Exception e) when (e is COMException or InvalidCastException or EntryPointNotFoundException or TimeoutException)
        {
            // older Windows without process loopback: the spectrum just stays empty
            var key = $"{_target} {step} {e.HResult:X8}";
            if (_logged != key) { _logged = key; ErrorLog.Note("spectrum capture", $"pid {_target}, step {step}, HRESULT 0x{e.HResult:X8}: {e.Message}"); }
        }
        finally
        {
            if (capture != null) Marshal.ReleaseComObject(capture);
            if (client != null) Marshal.ReleaseComObject(client);
        }
    }

    static IAudioClient Activate()
    {
        var p = new ActivationParams { Type = 1, ProcessId = _target != 0 ? _target : (uint)Environment.ProcessId, Mode = 0 }; // PROCESS_LOOPBACK, include child processes
        var pParams = Marshal.AllocHGlobal(Marshal.SizeOf<ActivationParams>());
        var pVariant = Marshal.AllocHGlobal(Marshal.SizeOf<BlobVariant>());
        try
        {
            Marshal.StructureToPtr(p, pParams, false);
            Marshal.StructureToPtr(new BlobVariant { Vt = 65, Size = (uint)Marshal.SizeOf<ActivationParams>(), Data = pParams }, pVariant, false); // VT_BLOB
            var done = new Completion();
            ActivateAudioInterfaceAsync("VAD\\Process_Loopback", typeof(IAudioClient).GUID, pVariant, done, out var op);
            if (!done.Event.Wait(3000)) throw new TimeoutException();
            op.GetActivateResult(out var hr, out var client);
            Marshal.ThrowExceptionForHR(hr);
            return (IAudioClient)client;
        }
        finally
        {
            Marshal.FreeHGlobal(pVariant);
            Marshal.FreeHGlobal(pParams);
        }
    }

    // ───────── interop ─────────

    [DllImport("Mmdevapi.dll", ExactSpelling = true, PreserveSig = false)]
    static extern void ActivateAudioInterfaceAsync([MarshalAs(UnmanagedType.LPWStr)] string path, [MarshalAs(UnmanagedType.LPStruct)] Guid iid,
        IntPtr activationParams, IActivateAudioInterfaceCompletionHandler handler, out IActivateAudioInterfaceAsyncOperation operation);

    [StructLayout(LayoutKind.Sequential)]
    struct ActivationParams { public int Type; public uint ProcessId; public int Mode; }

    [StructLayout(LayoutKind.Sequential)]
    struct BlobVariant { public ushort Vt, R1, R2, R3; public uint Size; public IntPtr Data; } // PROPVARIANT holding a BLOB

    [StructLayout(LayoutKind.Sequential, Pack = 2)]
    struct WaveFormat { public ushort Tag, Channels; public int Rate, BytesPerSec; public ushort BlockAlign, Bits, Extra; }

    sealed class Completion : IActivateAudioInterfaceCompletionHandler, IAgileObject
    {
        public readonly ManualResetEventSlim Event = new();
        public void ActivateCompleted(IActivateAudioInterfaceAsyncOperation operation) => Event.Set();
    }

    [ComImport, Guid("41D949AB-9862-444A-80F6-C261334DA5EB"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IActivateAudioInterfaceCompletionHandler { void ActivateCompleted(IActivateAudioInterfaceAsyncOperation operation); }

    [ComImport, Guid("72A22D78-CDE4-431D-B8CC-843A71199B6D"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IActivateAudioInterfaceAsyncOperation { void GetActivateResult(out int hr, [MarshalAs(UnmanagedType.IUnknown)] out object iface); }

    [ComImport, Guid("94EA2B94-E9CC-49E0-C0FF-EE64CA8F5B90"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAgileObject { }

    [ComImport, Guid("1CB9AD4C-DBFA-4C32-B178-C2F568A703B2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioClient
    {
        void Initialize(int shareMode, uint flags, long bufferDuration, long periodicity, ref WaveFormat format, IntPtr session);
        void GetBufferSize(out uint frames);
        void GetStreamLatency(out long latency);
        void GetCurrentPadding(out uint frames);
        [PreserveSig] int IsFormatSupported(int shareMode, IntPtr format, out IntPtr closest);
        [PreserveSig] int GetMixFormat(out IntPtr format);
        void GetDevicePeriod(out long period, out long minimum);
        void Start();
        void Stop();
        void Reset();
        void SetEventHandle(IntPtr handle);
        void GetService(ref Guid iid, [MarshalAs(UnmanagedType.IUnknown)] out object service);
    }

    [ComImport, Guid("C8ADBD64-E71E-48A0-A4DE-185C395CD317"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioCaptureClient
    {
        void GetBuffer(out IntPtr data, out uint frames, out uint flags, out ulong devicePosition, out ulong qpcPosition);
        void ReleaseBuffer(uint frames);
        [PreserveSig] int GetNextPacketSize(out uint frames);
    }
}
