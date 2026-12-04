using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Pylon;

/// <summary>Pylon's icon in the notification area (Shell_NotifyIcon; WinForms' NotifyIcon would add 6 MB): click and right-click.</summary>
public sealed class TrayIcon : IDisposable
{
    const int CallbackMessage = 0x8000 + 42, WmLButtonUp = 0x0202, WmRButtonUp = 0x0205;
    const int NimAdd = 0, NimModify = 1, NimDelete = 2, NifMessage = 1, NifIcon = 2, NifTip = 4;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct NotifyIconData
    {
        public int cbSize;
        public IntPtr hWnd;
        public int uID, uFlags, uCallbackMessage;
        public IntPtr hIcon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string szTip;
        public int dwState, dwStateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string szInfo;
        public int uVersion;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string szInfoTitle;
        public int dwInfoFlags;
        public Guid guidItem;
        public IntPtr hBalloonIcon;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern bool Shell_NotifyIcon(int message, ref NotifyIconData data);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern int ExtractIconEx(string file, int index, IntPtr[]? large, IntPtr[] small, int count);
    [DllImport("user32.dll")] static extern bool DestroyIcon(IntPtr icon);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int RegisterWindowMessage(string name);

    static readonly int TaskbarCreated = RegisterWindowMessage("TaskbarCreated");
    readonly HwndSource _window = new(new HwndSourceParameters("PylonTray") { Width = 0, Height = 0, WindowStyle = 0 });
    NotifyIconData _data;

    public event Action? Click, RightClick;

    public TrayIcon(string tip)
    {
        var small = new IntPtr[1];
        ExtractIconEx(Environment.ProcessPath!, 0, null, small, 1);
        _data = new NotifyIconData
        {
            cbSize = Marshal.SizeOf<NotifyIconData>(), hWnd = _window.Handle, uID = 1, uFlags = NifMessage | NifIcon | NifTip,
            uCallbackMessage = CallbackMessage, hIcon = small[0], szTip = tip, szInfo = "", szInfoTitle = "",
        };
        _window.AddHook(Hook);
        Added = Shell_NotifyIcon(NimAdd, ref _data);
    }

    public bool Added { get; }

    /// <summary>Hover text (what's playing).</summary>
    public string Tip
    {
        set
        {
            _data.szTip = value.Length > 127 ? value[..127] : value;
            Shell_NotifyIcon(NimModify, ref _data);
        }
    }

    IntPtr Hook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == TaskbarCreated) Shell_NotifyIcon(NimAdd, ref _data); // Explorer restarted
        else if (msg == CallbackMessage)
            switch ((int)lParam & 0xFFFF)
            {
                case WmLButtonUp: Click?.Invoke(); break;
                case WmRButtonUp: RightClick?.Invoke(); break;
            }
        return IntPtr.Zero;
    }

    public void Dispose()
    {
        Shell_NotifyIcon(NimDelete, ref _data);
        DestroyIcon(_data.hIcon);
        _window.Dispose();
    }
}

/// <summary>A small card in the corner of the screen when the track changes: cover, title, artist. Never takes focus.</summary>
public static class TrackPopup
{
    static Window? _window;
    static DispatcherTimer? _timer;

    public static void Show(ImageSource? art, string title, string? artist, double seconds, Action click)
    {
        _timer?.Stop();
        _window?.Close();
        if (seconds <= 0) return;
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(art != null ? 12 : 0, 0, 4, 0), MaxWidth = 260 };
        var name = new TextBlock { Text = title, FontSize = 15, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis };
        name.SetResourceReference(TextBlock.ForegroundProperty, "FgA0");
        text.Children.Add(name);
        if (!string.IsNullOrWhiteSpace(artist))
        {
            var by = new TextBlock { Text = artist, FontSize = 13, Margin = new Thickness(0, 2, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis };
            by.SetResourceReference(TextBlock.ForegroundProperty, "FgA2");
            text.Children.Add(by);
        }
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        if (art != null)
            row.Children.Add(new Border
            {
                Width = 56, Height = 56, CornerRadius = new CornerRadius(6), ClipToBounds = true,
                Background = new ImageBrush(art) { Stretch = Stretch.UniformToFill },
            });
        row.Children.Add(text);
        var card = new Border { Child = row, Padding = new Thickness(10), CornerRadius = new CornerRadius(12), Margin = new Thickness(16), Cursor = System.Windows.Input.Cursors.Hand };
        card.SetResourceReference(Border.BackgroundProperty, "MenuBg");
        card.Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 24, ShadowDepth = 0, Opacity = 0.45 };
        var w = _window = new Window
        {
            WindowStyle = WindowStyle.None, AllowsTransparency = true, Background = Brushes.Transparent, Topmost = true,
            ShowInTaskbar = false, ShowActivated = false, ResizeMode = ResizeMode.NoResize, SizeToContent = SizeToContent.WidthAndHeight,
            Content = card, FontFamily = Application.Current.TryFindResource("Inter") as FontFamily ?? new FontFamily("Segoe UI"),
        };
        card.MouseLeftButtonUp += (_, _) => { w.Close(); click(); };
        w.Loaded += (_, _) =>
        {
            var area = SystemParameters.WorkArea;
            w.Left = area.Right - w.ActualWidth;
            w.Top = area.Bottom - w.ActualHeight;
            Motion.Pop(card, dy: 24, scale: 0.94, spring: Spring.Smooth);
        };
        w.Show();
        _timer = new DispatcherTimer(TimeSpan.FromSeconds(seconds), DispatcherPriority.Normal, (_, _) =>
        {
            _timer!.Stop();
            Motion.Animate(card, UIElement.OpacityProperty, 0, Spring.Smooth, done: () => { if (_window == w) _window = null; w.Close(); });
            if (!Motion.Enabled) { _window = null; w.Close(); }
        }, w.Dispatcher);
    }
}

/// <summary>Spotify's own volume slider, moved through UI Automation (its window is Chromium: the search is slow, so all off the UI thread, throttled, cached).</summary>
public static class SpotifyVolume
{
    static readonly object Gate = new();
    static System.Windows.Automation.AutomationElement? _slider;
    static double _want = -1;
    static bool _running;
    static long _failedAt, _setAt;
    static int _searching;

    /// <summary>A value was just sent: the slider may still show the old one for a moment.</summary>
    public static bool Recent => Environment.TickCount64 - _setAt < 1000;

    static System.Windows.Automation.RangeValuePattern? Pattern()
    {
        try
        {
            if (_slider != null) return (System.Windows.Automation.RangeValuePattern)_slider.GetCurrentPattern(System.Windows.Automation.RangeValuePattern.Pattern);
        }
        catch (Exception) { _slider = null; }
        if (_failedAt != 0 && Environment.TickCount64 - _failedAt < 10000) return null;
        if (Interlocked.Exchange(ref _searching, 1) == 1) return null;
        _failedAt = Environment.TickCount64;
        try
        {
            var processes = System.Diagnostics.Process.GetProcessesByName("Spotify");
            nint window = 0;
            foreach (var p in processes) { if (window == 0 && p.MainWindowHandle != 0) window = p.MainWindowHandle; p.Dispose(); }
            if (window != 0)
            {
                var root = System.Windows.Automation.AutomationElement.FromHandle(window);
                var all = root.FindAll(System.Windows.Automation.TreeScope.Descendants, new System.Windows.Automation.PropertyCondition(System.Windows.Automation.AutomationElement.ControlTypeProperty, System.Windows.Automation.ControlType.Slider));
                foreach (System.Windows.Automation.AutomationElement e in all)
                {
                    if (!e.TryGetCurrentPattern(System.Windows.Automation.RangeValuePattern.Pattern, out _)) continue;
                    var name = e.Current.Name;
                    if (name.Contains("olume", StringComparison.OrdinalIgnoreCase) || name.Contains("ромкост", StringComparison.OrdinalIgnoreCase)) { _slider = e; break; }
                }
                if (_slider != null) { _failedAt = 0; return (System.Windows.Automation.RangeValuePattern)_slider.GetCurrentPattern(System.Windows.Automation.RangeValuePattern.Pattern); }
            }
        }
        catch (Exception) { _slider = null; }
        finally { Interlocked.Exchange(ref _searching, 0); }
        return null;
    }

    /// <summary>The slider's position 0..1, or null when Spotify's slider can't be reached.</summary>
    public static Task<double?> ReadAsync() => Task.Run<double?>(() =>
    {
        try
        {
            if (Pattern() is not { } p) return null;
            var c = p.Current;
            return c.Maximum > c.Minimum ? Math.Clamp((c.Value - c.Minimum) / (c.Maximum - c.Minimum), 0, 1) : null;
        }
        catch (Exception) { _slider = null; return null; }
    });

    static bool Apply(double v)
    {
        for (var pass = 0; pass < 2; pass++)
        {
            try
            {
                if (Pattern() is not { } p) return false;
                var c = p.Current;
                p.SetValue(c.Minimum + Math.Clamp(v, 0, 1) * (c.Maximum - c.Minimum));
                return true;
            }
            catch (Exception) { _slider = null; }
        }
        return false;
    }

    /// <summary>Sets Spotify's slider (0..1), latest value wins; <paramref name="fallback"/> runs on the UI thread when that isn't possible.</summary>
    public static void Set(double v, Action fallback)
    {
        _setAt = Environment.TickCount64;
        lock (Gate) { _want = v; if (_running) return; _running = true; }
        Task.Run(() =>
        {
            while (true)
            {
                double w;
                lock (Gate) { w = _want; _want = -1; if (w < 0) { _running = false; return; } }
                if (!Apply(w))
                {
                    lock (Gate) { _want = -1; _running = false; }
                    Application.Current.Dispatcher.BeginInvoke(fallback);
                    return;
                }
                Thread.Sleep(80);
                _setAt = Environment.TickCount64;
            }
        });
    }
}

/// <summary>Whether another app is making sound right now on the default output (its peak meter, not just an open stream).</summary>
public static class OtherAudio
{
    public static bool Playing()
    {
        var playing = false;
        Each((_, session) => { ((IAudioMeterInformation)session).GetPeakValue(out var peak); return playing = peak > 0.01f; });
        return playing;
    }

    public static Dictionary<string, (float Volume, bool Muted)> Apps()
    {
        var apps = new Dictionary<string, (float, bool)>(StringComparer.OrdinalIgnoreCase);
        Names.Clear();
        Each((pid, session) =>
        {
            if (Name(pid) is not { } name || apps.ContainsKey(name)) return false;
            var v = (WasapiOutput.ISimpleAudioVolume)session;
            v.GetMasterVolume(out var level);
            v.GetMute(out var muted);
            apps[name] = (level, muted);
            return false;
        });
        return apps;
    }

    public static void Set(string app, float? volume, bool? mute)
    {
        var context = Guid.Empty;
        Each((pid, session) =>
        {
            if (!string.Equals(Name(pid), app, StringComparison.OrdinalIgnoreCase)) return false;
            var v = (WasapiOutput.ISimpleAudioVolume)session;
            if (volume is { } level) v.SetMasterVolume(level, ref context);
            if (mute is { } m) v.SetMute(m, ref context);
            return false;
        });
    }

    /// <summary>The topmost process of the app's tree (same process name up the parents): process loopback of it hears Spotify's or a browser's child processes too. 0: no audio session.</summary>
    public static uint RootPid(string app)
    {
        uint pid = 0;
        Each((p, _) => string.Equals(Name(p), app, StringComparison.OrdinalIgnoreCase) && (pid = p) != 0);
        for (var depth = 0; pid != 0 && depth < 16; depth++)
        {
            var parent = Parent(pid);
            if (parent == 0 || !string.Equals(Name(parent), app, StringComparison.OrdinalIgnoreCase)) break;
            pid = parent;
        }
        return pid;
    }

    static uint Parent(uint pid)
    {
        var h = OpenProcess(0x1000 /*PROCESS_QUERY_LIMITED_INFORMATION*/, false, pid);
        if (h == IntPtr.Zero) return 0;
        try
        {
            var info = new IntPtr[6];
            return NtQueryInformationProcess(h, 0, info, info.Length * IntPtr.Size, out _) == 0 ? (uint)info[5] : 0;
        }
        finally { CloseHandle(h); }
    }

    [DllImport("kernel32.dll")] static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr handle);

    [DllImport("ntdll.dll")]
    static extern int NtQueryInformationProcess(IntPtr process, int infoClass, IntPtr[] info, int size, out int returned);

    static readonly Dictionary<uint, string?> Names = [];

    static string? Name(uint pid)
    {
        if (Names.TryGetValue(pid, out var cached)) return cached;
        try { using var p = System.Diagnostics.Process.GetProcessById((int)pid); return Names[pid] = p.ProcessName; }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception) { return Names[pid] = null; }
    }

    static void Each(Func<uint, IAudioSessionControl2, bool> visit)
    {
        var com = new List<object>();
        try
        {
            var devices = (IMMDeviceEnumerator)new MMDeviceEnumerator();
            com.Add(devices);
            devices.GetDefaultAudioEndpoint(0 /*render*/, 1 /*multimedia*/, out var device);
            com.Add(device);
            var iid = typeof(IAudioSessionManager2).GUID;
            device.Activate(ref iid, 23 /*CLSCTX_ALL*/, IntPtr.Zero, out var manager);
            com.Add(manager);
            ((IAudioSessionManager2)manager).GetSessionEnumerator(out var sessions);
            com.Add(sessions);
            sessions.GetCount(out var count);
            var me = (uint)Environment.ProcessId;
            for (var i = 0; i < count; i++)
            {
                try
                {
                    sessions.GetSession(i, out var session);
                    com.Add(session);
                    if (session.IsSystemSoundsSession() == 0) continue; // S_OK: the Windows sounds
                    session.GetProcessId(out var pid);
                    if (pid == me || pid == 0) continue;
                    if (visit(pid, session)) return;
                }
                catch (Exception e) when (e is COMException or InvalidCastException or UnauthorizedAccessException) { }
            }
        }
        catch (Exception e) when (e is COMException or InvalidCastException or UnauthorizedAccessException) { }
        finally { foreach (var o in com) Marshal.ReleaseComObject(o); }
    }

    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")] class MMDeviceEnumerator { }

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDeviceEnumerator
    {
        void EnumAudioEndpoints(int flow, int state, out IntPtr devices);
        void GetDefaultAudioEndpoint(int flow, int role, out IMMDevice device);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDevice
    {
        void Activate(ref Guid iid, int context, IntPtr parameters, [MarshalAs(UnmanagedType.IUnknown)] out object iface);
    }

    [ComImport, Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioSessionManager2
    {
        void GetAudioSessionControl(IntPtr group, int flags, out IntPtr control); // IAudioSessionManager
        void GetSimpleAudioVolume(IntPtr group, int flags, out IntPtr volume);
        void GetSessionEnumerator(out IAudioSessionEnumerator sessions);
    }

    [ComImport, Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioSessionEnumerator
    {
        void GetCount(out int count);
        void GetSession(int index, out IAudioSessionControl2 session);
    }

    [ComImport, Guid("BFB7FF88-7239-4FC9-8FA2-07C950BE9C6D"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioSessionControl2
    {
        void GetState(out int state); // IAudioSessionControl
        void GetDisplayName(out IntPtr name);
        void SetDisplayName(IntPtr name, IntPtr context);
        void GetIconPath(out IntPtr path);
        void SetIconPath(IntPtr path, IntPtr context);
        void GetGroupingParam(out Guid group);
        void SetGroupingParam(ref Guid group, IntPtr context);
        void RegisterAudioSessionNotification(IntPtr client);
        void UnregisterAudioSessionNotification(IntPtr client);
        void GetSessionIdentifier(out IntPtr id); // IAudioSessionControl2
        void GetSessionInstanceIdentifier(out IntPtr id);
        void GetProcessId(out uint pid);
        [PreserveSig] int IsSystemSoundsSession();
    }

    [ComImport, Guid("C02216F6-8C67-4B5B-9D00-D008E73E0064"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioMeterInformation
    {
        void GetPeakValue(out float peak);
    }
}
