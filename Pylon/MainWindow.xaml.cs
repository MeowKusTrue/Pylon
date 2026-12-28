using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shell;
using System.Windows.Threading;
using LibVLCSharp.Shared;
using Microsoft.Win32;
using MediaPlayer = LibVLCSharp.Shared.MediaPlayer;

namespace Pylon;

public partial class MainWindow : Window
{
    public static readonly HashSet<string> AudioExt = new(StringComparer.OrdinalIgnoreCase)
        { ".mp3", ".flac", ".wav", ".ogg", ".opus", ".m4a", ".aac", ".wma", ".alac", ".ape", ".aiff", ".aif", ".mka", ".mpc", ".wv" };
    public static readonly HashSet<string> VideoExt = new(StringComparer.OrdinalIgnoreCase)
        { ".mp4", ".mkv", ".avi", ".mov", ".wmv", ".webm", ".flv", ".m4v", ".mpg", ".mpeg", ".ts", ".m2ts", ".mts", ".3gp", ".vob", ".ogv", ".divx", ".rmvb" };
    public static readonly string MediaFilter =
        $"Media files|{string.Join(";", AudioExt.Concat(VideoExt).Select(x => "*" + x))}|All files|*.*";

    static readonly bool SnapMode = Environment.GetEnvironmentVariable("PYLON_SNAP") != null;

    /// <summary>Started with Windows (--background): built and drawn once off-screen, then hidden until a file comes.</summary>
    static readonly bool Background = StartupOptions.Arguments.SequenceEqual(["--background"]);

    Player _mp = null!;
    readonly List<string> _queue = [];
    List<int> _shuffle = [];
    int _index = -1;
    bool _showRemaining, _fullscreen, _minimal, _mini, _isAudio, _rateApplied, _rescan, _recording, _netPresetApplying;
    long _resumeAt;
    string? _recordFile, _recordSrc;
    string _title = "";
    string? _artist; // media title for history, independent of what the title bar shows
    WindowState _restoreState;
    Rect _restoreBounds;
    readonly DispatcherTimer _tick, _hideTimer, _osdTimer, _clickTimer, _resumeTimer, _engineTimer, _fxTimer;
    int _ticks;
    SettingsWindow? _settings;
    readonly SeekPreviewer _preview;
    RendererDiscoverer? _renderers;
    readonly List<RendererItem> _castDevices = [];
    RendererItem? _castingTo;
    StreamWriter? _log;

    public LibVLC Vlc { get; private set; } = null!;
    public IReadOnlyList<string> Queue => _queue;
    public int QueueIndex => _index;
    public string? CurrentPath => _index >= 0 && _index < _queue.Count ? _queue[_index] : null;

    public MainWindow()
    {
        Perf.Mark("ctor");
        InitializeComponent();
#if DEBUG
        if (SnapMode)
        {
            // UI test run: stay off-screen and never take focus from whoever is using the PC
            ShowActivated = false;
            WindowStartupLocation = WindowStartupLocation.Manual;
            Left = -20000;
            Top = 0;
        }
#endif
        Perf.Mark("window created");
        if (Background)
        {
            ShowActivated = false;
            ShowInTaskbar = false;
            WindowStartupLocation = WindowStartupLocation.Manual;
            Left = -32000;
            ContentRendered += (_, _) => GoBackground();
        }
        if (Perf.Enabled && !Background)
        {
            // profiling run: off-screen, no focus, closes itself after the first frame
            ShowActivated = false;
            WindowStartupLocation = WindowStartupLocation.Manual;
            Left = -20000;
            if (!PerformanceProbe.Enabled) ContentRendered += async (_, _) => { await Task.Delay(3000); Perf.Mark("idle +3 s"); Close(); };
        }
        _volumeMaximum = ReadMaxVolume();
        if (Settings.Bool("playback.ownengine")) Task.Run(VideoEngine.Warm); // alongside the window, so the first file doesn't wait
        Dispatcher.BeginInvoke(ShellRegistration.MusicMenu, DispatcherPriority.ApplicationIdle);
        Perf.Mark("settings + library loaded");
        ThemeManager.Apply(Settings.Str("general.theme"), Settings.Str("general.accent"));
        if (_prewarmed == null) Core.Initialize();
        Perf.Mark("theme applied");
        SourceInitialized += (_, _) => ApplyCorners();
        CreateEngine(resume: false);
        Perf.Mark("libVLC created");
        _preview = new SeekPreviewer(Dispatcher);
        PreviewImage.Source = _preview.Bitmap;

        // the saved device keeps its saved name in the lists (and its tick), whichever output named it
        Settings.AudioDevices = () => ["System default", .. _mp.AudioOutputDeviceEnum.Select(d => AudioChain.DeviceName(d.Description))
            .Select(n => AudioChain.SameDevice(n, Settings.Str("audio.device")) ? Settings.Str("audio.device") : n).Distinct()];
        Settings.OpenHotkeys = w => DialogWindow.EditHotkeys(w);
        Settings.ClearHistory = w =>
        {
            if (MessageBox.Show(w, L.T("Clear the list of recently played items?"), "Pylon", MessageBoxButton.OKCancel) != MessageBoxResult.OK) return;
            Library.Data.History.Clear();
            Library.Touch();
        };
        Settings.OpenEqualizer = _ => { ShowEffects(video: false); Activate(); };
        Settings.RescanPlugins = _ => { _rescan = true; ReloadEngine(); Osd(L.T("Plugins rescanned")); };
        Settings.CheckUpdates = w => CheckForUpdates(manual: true, w);
        Settings.OpenRemote = _ => OpenOtherPlayer();
        Settings.Changed += OnSettingChanged;
        Sidebar.Navigated += SyncPanelButtons;
        ApplyKeyTips();

        var startVol = Settings.Bool("audio.remember") && Settings.Str("app.volume") != "" ? Settings.Num("app.volume") : Settings.Num("audio.startvol");
        Volume.Value = Math.Min(1, startVol / MaxVolume);
        ApplyVolume();
        Volume.Changed += _ =>
        {
            ApplyVolume();
            if (_mp.Mute) SetMute(false);
            Osd(L.F("Volume {0}%", VolumePercent));
        };
        Seek.Seek += p => { if (_mp.Length > 0 || _party != null) SeekTo((long)(p * _mp.Length)); else if (_mp.IsSeekable) _mp.Position = (float)p; };
        MiniSeek.Seek += p => { if (_mp.Length > 0 || _party != null) SeekTo((long)(p * _mp.Length)); else if (_mp.IsSeekable) _mp.Position = (float)p; };
        FxPanel.CloseRequested += HideEffects;

        _tick = new DispatcherTimer(TimeSpan.FromMilliseconds(200), DispatcherPriority.Background, (_, _) => Refresh(), Dispatcher);
        _hideTimer = new DispatcherTimer(TimeSpan.FromSeconds(Math.Max(0.5, Settings.Num("ui.hideafter"))), DispatcherPriority.Normal, (_, _) => HideControls(), Dispatcher) { IsEnabled = false };
        _osdTimer = new DispatcherTimer(TimeSpan.FromSeconds(1.2), DispatcherPriority.Normal, (_, _) => { Motion.FadeOut(OsdBorder); Motion.FadeOut(StageOsd); _osdTimer!.Stop(); }, Dispatcher) { IsEnabled = false };
        _clickTimer = new DispatcherTimer(TimeSpan.FromMilliseconds(GetDoubleClickTime()), DispatcherPriority.Normal, (_, _) => { _clickTimer!.Stop(); var wasPlaying = _mp.IsPlaying; TogglePlay(); FlashPlayState(!wasPlaying); }, Dispatcher) { IsEnabled = false };
        _resumeTimer = new DispatcherTimer(TimeSpan.FromSeconds(10), DispatcherPriority.Normal, (_, _) => { HideResume(); _resumeTimer!.Stop(); }, Dispatcher) { IsEnabled = false };
        _duck = new DispatcherTimer(TimeSpan.FromSeconds(1), DispatcherPriority.Background, (_, _) => DuckTick(), Dispatcher);
        if (Settings.Bool("ui.tray") && Settings.Bool("ui.traymin") && !SnapMode && !Background && StartupOptions.Arguments.Length == 0)
        {
            WindowState = WindowState.Minimized; // start in the tray: hidden once loaded
            ShowInTaskbar = false;
        }
        _fxTimer = new DispatcherTimer(TimeSpan.FromMilliseconds(120), DispatcherPriority.Background, (_, _) => { _fxTimer!.Stop(); ApplyFx(); }, Dispatcher) { IsEnabled = false };
        _engineTimer = new DispatcherTimer(TimeSpan.FromMilliseconds(700), DispatcherPriority.Background, (_, _) => { _engineTimer!.Stop(); ReloadEngine(); }, Dispatcher) { IsEnabled = false };

        SourceInitialized += (_, _) =>
        {
            Dispatcher.BeginInvoke(StartMediaSession, DispatcherPriority.ApplicationIdle);
            if (!Background) RestoreSavedBounds();
            HwndSource.FromHwnd(new WindowInteropHelper(this).Handle).AddHook(WndProc);
        };
        ContentRendered += (_, _) => Perf.Mark("first frame");
        SetupThumbButtons();
        // 30 updates a second move the bar smoothly; a Rendering hook ran at the monitor's rate (144+ Hz) for the whole session
        // and kept WPF redrawing the waveform bar all the time, which cost more than a core
        _seekPulse = new DispatcherTimer(TimeSpan.FromMilliseconds(33), DispatcherPriority.Render, SmoothSeek, Dispatcher) { IsEnabled = false };
        Motion.AsleepChanged += SyncSeekPulse;
        PowerPolicy.Changed += PowerEffectsChanged;
        ErrorLog.Show = text => Osd(text, 6);
        RemotePane.AvailabilityChanged += ApplyLayout;
        RemotePane.Closed += CloseOtherPlayer;
        Scene.Opacity = SceneView.Brightness;
        LyricsToolsBar.Children.Add(LyricsTools.StyleButton());
        LyricsToolsBar.Children.Add(LyricsTools.VizButton());
        LyricsToolsBar.Children.Add(LyricsTools.OnlyButton(OpenLyricsWindow));
        Motion.AsleepChanged += WatchOtherPlayers;
        Scene.Cover = () => ArtFrame.IsVisible && ArtFrame.ActualWidth > 0 ? ArtFrame.TransformToVisual(Scene).TransformBounds(new Rect(ArtFrame.RenderSize)) : null;
        Scene.Text = () => MusicCaption.IsVisible && MusicCaption.ActualWidth > 0 ? MusicCaption.TransformToVisual(Scene).TransformBounds(new Rect(MusicCaption.RenderSize)) : null;
        Scene.Sung = LyricsPane.Singing;
        Scene.Toned = () => { LyricsPane.Recolor(); ApplyMusicBg(); };
        Scene.CoverInside = inside => { _coverInside = inside; ApplyCoverInside(); };
        // the preview card's shadow reaches down over the bar; with a hit-testable popup window the pointer "left" the bar,
        // the popup closed, the pointer was back on the bar, it reopened... (flickering cursor and card). Make it click-through.
        SeekPreview.Opened += (_, _) =>
        {
            if (PresentationSource.FromVisual(SeekPreview.Child) is HwndSource src)
                SetWindowLong(src.Handle, -20 /*GWL_EXSTYLE*/, GetWindowLong(src.Handle, -20) | 0x20 /*WS_EX_TRANSPARENT*/ | 0x08000000 /*WS_EX_NOACTIVATE*/);
        };
        Loaded += (_, _) =>
        {
            ApplyTray();
            WatchAudioOutputs();
            if (!ShowInTaskbar && _tray != null) Hide();
            Perf.Mark("loaded");
            // VideoView creates its video HWND in OnApplyTemplate, which a Collapsed element never gets until first shown.
            // Without it the first video plays with Hwnd = 0 and libVLC opens its own "Direct3D11 output" window.
            Video.ApplyTemplate();
            Video.MediaPlayer = _mp;
            HookOverlayWindow();
            Topmost = Settings.Bool("ui.ontop");
            if (!StartupOptions.SafeMode) Library.IndexMusic(Dispatcher);
            Dispatcher.BeginInvoke(() => ShellRegistration.Autostart(Settings.Bool("general.background")), DispatcherPriority.ApplicationIdle);
            new DispatcherTimer(TimeSpan.FromSeconds(20), DispatcherPriority.Background, async (t, _) => { ((DispatcherTimer)t!).Interval = TimeSpan.FromHours(6); await SyncSpotifyLists(); }, Dispatcher).Start();
            Hotkeys.RegisterGlobal(this);
            StartCastDiscovery();
            ApplyPriority();
            UpdateControlButtons();
            if (!SnapMode) SingleInstance.Listen(this);
            Perf.Mark("startup work done");
            var args = StartupOptions.Arguments;
            if (args.Length > 0 && !Background) Open(args);
            else RestoreQueueSession();
            if (PerformanceProbe.Enabled) { RunPerformanceProbe(); return; }
            if (Settings.Bool("ui.compact")) ToggleMiniplayer();
#if DEBUG
            DebugSnapshot();
            if (SnapMode) return;
#endif
            if (StartupOptions.SafeMode) { Osd(L.T("Safe mode: preferences are not saved."), 8); return; }
            if (Background) { if (Settings.Bool("app.onboarded")) StartUpdateChecks(); return; }
            if (!Settings.Bool("app.onboarded")) Dispatcher.BeginInvoke(() => { new OnboardingWindow(this).ShowDialog(); StartupChecks(); }, DispatcherPriority.ApplicationIdle);
            else StartupChecks();
        };
        Overlay.SizeChanged += (_, _) => UpdateCornerMask();
        // minimized or in the tray: nothing on screen to animate, so lyrics, spectrum, seek bar and backgrounds rest
        IsVisibleChanged += (_, _) => Motion.SetAsleep(WindowState == WindowState.Minimized || !IsVisible);
        StateChanged += (_, _) =>
        {
            Motion.SetAsleep(WindowState == WindowState.Minimized || !IsVisible);
            if (WindowState == WindowState.Minimized && _tray != null && Settings.Bool("ui.tray")) Hide(); // minimized to the tray
            FitMaximized();
            MaxBtn.Tag = WindowState == WindowState.Maximized ? "copy" : "square";
            ApplyKeyTips();
            if (_mini && WindowState == WindowState.Maximized) WindowState = WindowState.Normal;
            if (WindowState == WindowState.Minimized && Settings.Bool("ui.pausemin") && _mp.IsPlaying && !_isAudio) _mp.SetPause(true);
        };
        PreviewKeyDown += OnKey;
        Drop += (_, e) =>
        {
            if (e.Data.GetData(DataFormats.FileDrop) is string[] files) Open(files, append: Settings.Bool("library.enqueue"));
        };
        Closing += (_, e) =>
        {
            if (!_mini && !_fullscreen) SaveBounds();
            SaveProgress();
            SaveQueueSession();
            Settings.Set("app.volume", Math.Round(Volume.Value * MaxVolume));
            if (KeepInBackground)
            {
                e.Cancel = true;
                GoBackground();
                Library.Save();
                Settings.Save();
                return;
            }
            Sidebar.Shutdown();
            Library.Save();
            Settings.Save();
        };
        Closed += (_, _) =>
        {
            _tick.Stop();
            _seekPulse.Stop();
            OtherAudio.Restore();
            Motion.AsleepChanged -= SyncSeekPulse;
            PowerPolicy.Changed -= PowerEffectsChanged;
            CancelLyricsWork();
            StreamRelay.Reset();
            _outputWatch?.Dispose();
            BackgroundJobs.CancelAll();
            _duck.Stop();
            _updateTimer?.Stop();
            _tray?.Dispose();
            _remote?.Dispose();
            _discord?.Dispose();
            _partyTimer?.Stop();
            _preview.Dispose();
            _cast?.Dispose();
            _renderers?.Stop();
            Video.MediaPlayer = null;
            var stopTask = _pendingStop;
            bool stopped;
            try { stopped = stopTask.Wait(2000); } catch (AggregateException) { stopped = true; }
            var mp = _mp;
            var vlc = Vlc;
            void Release() { mp.Stop(); mp.Dispose(); vlc.Dispose(); }
            if (stopped) Release(); else stopTask.ContinueWith(_ => Release());
            _log?.Dispose();
            KeepAwake(false);
            Updater.ApplyPending();
        };
    }

    // ───────────────────────── engine ─────────────────────────

    /// <summary>(Re)creates libVLC with the arguments the settings ask for. With resume, the current item continues where it was.</summary>
    static List<string> EngineArgsNow()
    {
        var args = Settings.EngineArgs();
        if ((SnapMode || PerformanceProbe.Enabled) && Environment.GetEnvironmentVariable("PYLON_SNAP_AUDIO") == null) args.Add("--aout=dummy");
        return args;
    }

    static Task<LibVLC?>? _prewarmed;
    static List<string>? _prewarmedArgs;

    /// <summary>Loads libVLC on a pool thread while the window is still being built (about 0.9 s that used to run after it).</summary>
    public static void PrewarmEngine()
    {
        var args = _prewarmedArgs = EngineArgsNow();
        _prewarmed = Task.Run(() =>
        {
            try { Core.Initialize(); return new LibVLC([.. args]); }
            catch (VLCException) { return null; }
        });
    }

    void CreateEngine(bool resume)
    {
        AudioChain.ForgetDevices();
        var args = EngineArgsNow();
        if (_rescan) { args.Add("--reset-plugins-cache"); _rescan = false; }
        var oldMp = _mp;
        var oldVlc = Vlc;
        var time = oldMp?.Time ?? 0;
        var playing = oldMp?.IsPlaying ?? false;
        var muted = oldMp?.Mute ?? false;

        var pre = _prewarmed;
        _prewarmed = null;
        try
        {
            Vlc = pre != null && _prewarmedArgs!.SequenceEqual(args) && pre.GetAwaiter().GetResult() is { } warm ? warm : new LibVLC(args.ToArray());
        }
        catch (VLCException)
        {
            // a bad "additional command line option" must not leave the player without an engine
            Vlc = new LibVLC("--no-video-title-show", "--no-osd");
            Osd(L.T("Some settings were rejected by libVLC"));
        }
        HookLog();
        EndCrossfade();
        _mp = NewPlayer();
        _mp.Mute = muted;

        if (oldMp != null)
        {
            Video.MediaPlayer = null;
            var stopTask = _pendingStop;
            bool stopped;
            try { stopped = stopTask.Wait(2000); } catch (AggregateException) { stopped = true; }
            void Release()
            {
                oldMp.Stop();
                oldMp.Dispose();
                Task.Delay(4000).ContinueWith(_ => oldVlc.Dispose()); // after deferred Media disposals
            }
            if (stopped) Release(); else stopTask.ContinueWith(_ => Release());
            Video.MediaPlayer = _mp;
            Sidebar.Shutdown();
            StartCastDiscovery();
        }
        ApplyVolume();
        if (resume && _index >= 0) PlayAt(_index, startAt: time, autoplay: playing);
    }

    void ReloadEngine() => CreateEngine(resume: true);

    Player NewPlayer()
    {
        var mp = new Player(Vlc);
        AudioChain.Apply(mp, (SnapMode || PerformanceProbe.Enabled) && Environment.GetEnvironmentVariable("PYLON_SNAP_AUDIO") == null ? "adummy" : null);
        // the output device is chosen before anything plays: switching it on a playing stream left libVLC's clock off by a
        // quarter second for good, so it dropped and resampled audio every 200 ms (crackling sound, a busy core)
        var device = Settings.Str("audio.device");
        if (device != "System default" && AudioChain.DeviceId(mp, device) is { } id)
        {
            mp.SetOutputDevice(id);
            AudioChain.SetDeviceVar(mp, id); // and for the output a stream's display branch opens (a host heard it on the speakers)
        }
        // libVLC raises events on its own thread; never call back into libVLC from there. A song fading out in a
        // crossfade is no longer the main player: its events are ignored.
        mp.EndReached += (_, _) => Dispatcher.BeginInvoke(() => { if (mp == _mp) OnEnded(); });
        mp.TimeChanged += (_, e) => { if (mp == _mp) (_heardMs, _heardAt) = (e.Time, Stopwatch.GetTimestamp()); };
        mp.EncounteredError += (_, _) => Dispatcher.BeginInvoke(() => { if (mp == _mp) OnError(); });
        mp.Playing += (_, _) => Dispatcher.BeginInvoke(() => { if (mp == _mp) OnPlaying(); });
        void VideoShown(long? generation = null)
        {
            var request = _playRequest;
            Dispatcher.BeginInvoke(async () =>
            {
                if (mp != _mp || request != _playRequest || generation is { } g && g != mp.OwnGeneration) return;
                if (_mini) SizeMini(); else FitToVideo();
                FitVideo(); OpenSeekPreview(); NoteVideoSetup();
                await Task.Delay(400);
                if (mp == _mp && request == _playRequest && AmbientOn) GrabAmbient();
            });
        }
        mp.Vout += (_, e) => { if (e.Count > 0) VideoShown(); };
        mp.OwnEnded += generation =>
        {
            var request = _ownPlayRequest;
            Dispatcher.BeginInvoke(() => { if (mp == _mp && generation == mp.OwnGeneration && request == _playRequest && _stoppedRequest != _playRequest) OnEnded(); });
        };
        mp.OwnPlaying += generation =>
        {
            var request = _ownPlayRequest;
            Dispatcher.BeginInvoke(() => { if (mp == _mp && generation == mp.OwnGeneration && request == _playRequest && _stoppedRequest != _playRequest) { OnPlaying(); VideoShown(generation); } });
        };
        mp.OwnRefused += (generation, why) =>
        {
            var request = _ownPlayRequest;
            Dispatcher.BeginInvoke(() =>
            {
                if (mp != _mp || generation != mp.OwnGeneration || request != _playRequest || _stoppedRequest == _playRequest || !mp.OnOwnEngine) return;
                Perf.Mark("own engine refused: " + why);
                _pipeline.Fallback = why;
                Osd(L.F("Playing through libVLC: {0}", L.T(why)), 6);
                _ownRefused = CurrentPath;
                PlayAt(_index, startAt: Math.Max(0, mp.Time), autoplay: !mp.OwnPaused);
            });
        };
        return mp;
    }

    // ───────── tray, track card, ducking ─────────

    TrayIcon? _tray;
    readonly DispatcherTimer _duck;
    bool _duckPaused;
    int _quietTicks;

    void ApplyTray()
    {
        // in the background the tray icon is the way back in and out, whatever the setting says
        if (!(Settings.Bool("ui.tray") || KeepInBackground && !IsVisible) || SnapMode)
        {
            _tray?.Dispose();
            _tray = null;
            if (!IsVisible && IsLoaded) ShowFromTray(); // never leave the window unreachable
            return;
        }
        if (_tray != null) return;
        _tray = new TrayIcon(_index >= 0 ? MiniTitle.Text : "Pylon");
        _tray.Click += ShowFromTray;
        _tray.RightClick += () =>
        {
            SetForegroundWindow(new WindowInteropHelper(this).Handle); // lets the menu close when clicking elsewhere
            var cm = new ContextMenu { Placement = PlacementMode.MousePoint };
            foreach (var item in new object[]
            {
                Item(_mp.IsPlaying ? "Pause" : "Play", _mp.IsPlaying ? "pause" : "play", null, TogglePlay),
                Item("Previous item", "skip-back", null, Previous),
                Item("Next item", "skip-forward", null, Next),
                new Separator(),
                Item("Lyrics only", "microphone-stage-duotone", null, OpenLyricsWindow),
                Item("Show Pylon", "app-window", null, ShowFromTray),
                Item("Quit Pylon", "sign-out", null, Quit),
            }) cm.Items.Add(item);
            cm.IsOpen = true;
        };
    }

    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr hwnd);

    void ShowFromTray()
    {
        Show();
        ShowInTaskbar = true;
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
    }

    /// <summary>Settings → Interface → "Show a popup when the track changes", once the cover has had a moment to load.</summary>
    async void MaybeTrackPopup(int index)
    {
        var mode = Settings.Str("ui.popup");
        if (mode == "Never") return;
        await Task.Delay(800);
        if (_index != index || (mode == "When minimized" && IsVisible && WindowState != WindowState.Minimized)) return;
        TrackPopup.Show(ArtImage.Source, _title, _artist, Settings.Num("ui.popuptime"), ShowFromTray);
    }

    /// <summary>"Pause when another app uses audio": pauses while something else makes sound, resumes 3 s after it stops.</summary>
    void DuckTick()
    {
        if (!Settings.Bool("playback.duck")) { _duckPaused = false; return; }
        if (!_mp.IsPlaying && !_duckPaused) return;
        var others = OtherAudio.Playing();
        if (_mp.IsPlaying && others)
        {
            _mp.SetPause(true);
            _duckPaused = true;
            _quietTicks = 0;
            Osd(L.T("Paused while another app plays sound"));
        }
        else if (_duckPaused && !others && ++_quietTicks >= 3)
        {
            _duckPaused = false;
            _mp.SetPause(false);
        }
        else if (others) _quietTicks = 0;
    }

    // ───────── crossfade, soft pause ─────────

    MediaPlayer? _tail;           // the song fading out, or playing out its last moment (gapless)
    float _tailGain = 1;          // its measured level
    DispatcherTimer? _fade, _gapless;
    long _heardMs, _heardAt;      // the main player's last clock tick and when it came (its clock moves in ~0.3 s steps)
    const int Prebuffer = 150;    // music on waveOut starts paused this long (StartMedia)
    int _prebufferId;             // another song meanwhile cancels the start
    bool _prebuffering;           // the song is still filling its buffer: play / pause now keeps it paused
    const int StartLag = 50 + Prebuffer; // from Play() to the first sample heard on a fresh player (ms; tuned on recorded marker tones)

    /// <summary>Where playback is now, between the clock's ticks.</summary>
    long HeardMs => _heardMs + (_mp.IsPlaying ? (long)((Stopwatch.GetTimestamp() - _heardAt) * 1000.0 / Stopwatch.Frequency * _mp.Rate) : 0);
    bool _fadeStarting;
    string? _skipLead;            // the song a smart crossfade started: it begins past its silence once it plays

    /// <summary>
    /// Music only, a crossfade into the next song in the queue (a local audio file): this one keeps playing on its own
    /// player and fades out while the next starts on a fresh main player and fades in (equal power). Smart: it starts
    /// where the song goes quiet, not at the very end of the file, and the next song starts past its silence (both from
    /// the cached waveform). Not between two songs of one album unless asked: live and mixed albums flow from track to
    /// track on their own. Each player's loudness is its own gain (<see cref="AudioChain.SetGain"/>); the volume slider
    /// would move both. Everything else goes through PlayAt.
    /// </summary>
    void MaybeCrossfade()
    {
        if (_tail != null || _stoppedRequest == _playRequest || !_isAudio || !_mp.IsPlaying || _sleepEndOfItem || CurrentPath is not { } cur) return;
        if (Settings.Str("playback.repeat") == "One" || Settings.Bool("playback.stopeach")) return;
        var next = NextIndex(+1);
        if (next < 0 || next >= _queue.Count || _queue[next].Contains("://") || !AudioExt.Contains(Path.GetExtension(_queue[next]))) return;
        var secs = Settings.Num("playback.crossfade");
        long len = _mp.Length, now = _mp.Time;
        // short clips aren't crossfaded: they play out (without a gap, below)
        if (secs > 0 && len >= secs * 3000 && (Settings.Bool("playback.albumfade") || !SameAlbum(cur, _queue[next])))
        {
            var end = len;
            if (Settings.Bool("playback.smartfade") && Waveform.Cached(cur) is { } wave) end = Math.Min(len, (long)(Waveform.Music(wave).End * len) + 300);
            var left = end - now;
            // the gain reaches the ear ~0.4 s after it is set: the fade runs that much ahead, or the old song was still at a
            // fifth of its level when its file ended (a click, measured on waveOut)
            if (left <= secs * 1000 && left >= 500) StartTransition(next, Math.Max(300, left - 450), fade: true);
        }
        else if (AudioChain.Output == "waveout" && Settings.Bool("playback.gapless") && _gapless == null && len - HeardMs is > 0 and < 1200)
        {
            // without a gap: the next song starts on a fresh player StartLag before this one's last sample, which plays out
            // on the old one (waveOut only: DirectSound throws the buffered end away). The refresh is too coarse for this.
            _gapless = new DispatcherTimer(TimeSpan.FromMilliseconds(Math.Max(0, len - HeardMs - StartLag)), DispatcherPriority.Send, (_, _) =>
            {
                _gapless?.Stop();
                _gapless = null;
                if (_tail == null && _stoppedRequest != _playRequest && CurrentPath == cur && _mp.IsPlaying && NextIndex(+1) == next && _mp.Length - HeardMs < 1200)
                    StartTransition(next, Math.Max(0, _mp.Length - HeardMs) + 400, fade: false);
            }, Dispatcher);
            _gapless.Start();
        }
    }


    void StartTransition(int next, long durationMs, bool fade)
    {
        SaveProgress(finished: true);
        _tailGain = _trackGain;
        var tail = _tail = _mp;
        _mp = NewPlayer();
        _mp.Mute = tail.Mute;
        if (fade) AudioChain.SetGain(_mp, 0); // silent from its first sample
        _heardMs = 0;
        Video.MediaPlayer = _mp;    // the view must never keep the player that is about to be disposed
        if (fade && Settings.Bool("playback.smartfade")) _skipLead = _queue[next];
        _fadeStarting = true;
        PlayAt(next, autoplay: true);
        _fadeStarting = false;
        if (!fade) AudioChain.SetGain(_mp, _trackGain); // StartMedia leaves the gain to the fade while a song plays out
        ApplyVolume();

        var clock = Stopwatch.StartNew();
        var duration = durationMs / 1000.0;
        var tailGain = _tailGain;
        _fade = new DispatcherTimer(TimeSpan.FromMilliseconds(30), DispatcherPriority.Render, (_, _) =>
        {
            var k = Math.Clamp(clock.Elapsed.TotalSeconds / duration, 0, 1);
            if (fade)
            {
                AudioChain.SetGain(_mp, (float)Math.Sin(k * Math.PI / 2) * _trackGain);
                AudioChain.SetGain(tail, (float)Math.Cos(k * Math.PI / 2) * tailGain);
            }
            // the old player stops once what it still has in the output (~0.4 s) has played at the faded level: stopped at
            // once, its last moment was cut off (a click)
            if (k >= 1 && clock.Elapsed.TotalSeconds >= duration + 0.8) EndCrossfade();
        }, Dispatcher);
    }

    /// <summary>Finishes a crossfade at once (it ran out, or the user did something else).</summary>
    void EndCrossfade()
    {
        _gapless?.Stop();
        _gapless = null;
        _fade?.Stop();
        _fade = null;
        if (_tail is not { } tail) return;
        _tail = null;
        if (_mp != null) AudioChain.SetGain(_mp, _trackGain);
        Task.Run(() => { tail.Stop(); tail.Dispose(); }); // Stop() blocks on the decoder threads
    }

    /// <summary>Two files of one album: the same album tag, in the same folder.</summary>
    static bool SameAlbum(string a, string b) =>
        Library.Data.Meta.GetValueOrDefault(a)?.Album is { Length: > 0 } x && Library.Data.Meta.GetValueOrDefault(b)?.Album is { } y
        && x.Equals(y, StringComparison.OrdinalIgnoreCase)
        && string.Equals(Path.GetDirectoryName(a), Path.GetDirectoryName(b), StringComparison.OrdinalIgnoreCase);

    /// <summary>A song a smart crossfade started: on past its silence (one waveform bin early, so no first note is cut).</summary>
    void SkipLeadingSilence()
    {
        if (_skipLead == null || _skipLead != CurrentPath) return;
        _skipLead = null;
        if (Waveform.Cached(CurrentPath) is not { } wave || _mp.Length <= 0) return;
        var lead = (long)(Math.Max(0, Waveform.Music(wave).Start - 1.0 / Waveform.Bins) * _mp.Length);
        if (lead > 1000 && _mp.Time < lead - 500) _mp.Time = lead;
    }

    bool SoftFades => _isAudio && Settings.Bool("playback.softpause") && _party == null && !_hosting;
    int _softId;
    bool _softPausing;

    /// <summary>
    /// Music: pause, resume and skip ramp the volume over ~150 ms instead of cutting the sound mid-wave (a click). The
    /// player's volume, not its gain: the output applies volume at once, while gain reaches the samples ~0.4 s ahead of
    /// what is heard, so a gain ramp was still in the buffer when the pause cut it. One volume unit at a time on a precise
    /// clock: six 25 ms steps were each a jump in the wave and were heard as crackle (measured: leftover -19 dB against -71 dB).
    /// Only whole percents on the way (the gain's fraction would restart the chain each step); the exact level at the end.
    /// </summary>
    async Task SoftVolume(double from, double to)
    {
        var (id, mp, level) = (++_softId, _mp, VolumeLevel);
        await Task.Run(() =>
        {
            // one volume unit at a time (the finest libVLC takes), evenly over 150 ms
            int v0 = AudioChain.SplitVolume(level * from).Whole, v1 = AudioChain.SplitVolume(level * to).Whole, steps = Math.Max(1, Math.Abs(v1 - v0));
            var clock = Stopwatch.StartNew();
            for (var k = 1; k <= steps && id == _softId; k++)
            {
                while (clock.Elapsed.TotalMilliseconds < k * 150.0 / steps) Thread.Yield();
                AudioChain.SetWholeVolume(mp, v0 + (v1 - v0) * k / steps);
            }
        });
        if (id == _softId && mp == _mp && to > 0) ApplyVolume();
    }

    EventHandler<LogEventArgs>? _logHandler;
    LibVLC? _loggedVlc;
    readonly PlaybackDiagnostics _playbackDiagnostics = new();
    PlaybackFailure? _lastPlaybackFailure;
    string _lastFailedName = "";

    void HookLog()
    {
        if (_logHandler != null && _loggedVlc != null) _loggedVlc.Log -= _logHandler;
        _logHandler = null;
        _log?.Dispose();
        _log = null;
        if (Settings.Bool("general.log")) try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Settings.Str("general.logfile"))!);
            _log = new StreamWriter(Settings.Str("general.logfile"), append: true) { AutoFlush = true };
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { }
        var min = Settings.Str("general.loglevel") switch
        {
            "Everything" => LogLevel.Debug,
            "Warnings" => Settings.Bool("general.minor") ? LogLevel.Notice : LogLevel.Warning,
            _ => LogLevel.Error,
        };
        var html = Settings.Str("general.logformat") == "HTML";
        var log = _log;
        _logHandler = (_, e) =>
        {
            _pipeline.Observe(e.Module ?? "", e.Message);
            if (e.Level >= LogLevel.Warning) _playbackDiagnostics.Add(e.Module ?? "VLC", e.Message);
            if (e.Level < min || log == null) return;
            var line = $"{DateTime.Now:HH:mm:ss.fff} [{e.Level}] {e.Module}: {e.Message}";
            try { lock (log) log.WriteLine(html ? $"<div>{System.Net.WebUtility.HtmlEncode(line)}</div>" : line); }
            catch (Exception ex) when (ex is IOException or ObjectDisposedException) { } // disk full, or the log was just switched
        };
        _loggedVlc = Vlc;
        Vlc.Log += _logHandler;
    }

    // ───────────────────────── queue / playback API ─────────────────────────

    public async void Open(IEnumerable<string> items, bool append = false)
    {
        var deep = Settings.Str("library.subfolders") != "Only this folder";
        var list = items.ToList();
        // "Open in Pylon" on a Watch Together room's page: pylon://join/?url=<room>
        if (list.FirstOrDefault(p => p.StartsWith("pylon://", StringComparison.OrdinalIgnoreCase)) is { } link)
        {
            list.Remove(link);
            if (Uri.TryCreate(link, UriKind.Absolute, out var u) && System.Web.HttpUtility.ParseQueryString(u.Query)["url"] is { Length: > 0 } room
                && Uri.TryCreate(room, UriKind.Absolute, out var r) && r.Scheme is "http" or "https")
                JoinParty(room);
            if (list.Count == 0) return;
        }
        // libVLC on Windows rejects "C:/x/y" — normalize every local path; the walk (folders, slow or sleeping disks,
        // network shares) runs off the UI thread; a newer Open that finishes first wins over a stale one
        var token = ++_openToken;
        Perf.Mark("open: begin");
        List<string> Expand() => list.Select(p => p.Contains("://") ? p : Path.GetFullPath(p))
            .SelectMany(p => Directory.Exists(p) ? Library.MediaFiles(p, deep) : [p]).ToList();
        bool Plain(string p) => p.Contains("://") || (Path.GetExtension(p) is { Length: > 0 } x && (AudioExt.Contains(x) || VideoExt.Contains(x)));
        var expanded = list.All(Plain) ? list.Select(p => p.Contains("://") ? p : Path.GetFullPath(p)).ToList() : await Task.Run(Expand);
        Perf.Mark("open: expanded");
        if (token != _openToken || expanded.Count == 0) return;
        if (append && _index >= 0) Enqueue(expanded);
        else PlayList(expanded, 0);
        if (Settings.Bool("ui.front")) { Activate(); Topmost = true; Topmost = Settings.Bool("ui.ontop"); }
    }

    public void PlayList(IList<string> items, int start)
    {
        if (items.Count == 0) return;
        RememberQueueEdit(new QueueSplice(0, _queue.ToArray(), items.ToArray()));
        T("remember");
        SaveProgress();
        _radio = null; // another list: the radio stops topping up
        T("saved");
        _queue.Clear();
        _queue.AddRange(items);
        BuildShuffle();
        T("shuffle");
        PlayAt(start);
        T("playat returned");
    }

    public void Enqueue(IEnumerable<string> items)
    {
        var added = items.ToArray();
        RememberQueueEdit(new QueueSplice(_queue.Count, [], added));
        var wasEmpty = _index < 0;
        _queue.AddRange(added);
        BuildShuffle();
        if (wasEmpty) PlayAt(0);
        else Osd(L.T("Added to queue"));
        Sidebar.Render();
    }

    /// <summary>Right after the current item ("Play next").</summary>
    public void PlayNext(IEnumerable<string> items)
    {
        if (_index < 0) { Enqueue(items); return; }
        var added = items.ToArray();
        RememberQueueEdit(new QueueSplice(_index + 1, [], added));
        _queue.InsertRange(_index + 1, added);
        BuildShuffle();
        Osd(L.T("Plays next"));
        Sidebar.Render();
    }

    /// <summary>Drag and drop in Now Playing: the playing item keeps playing wherever it moves.</summary>
    public void MoveInQueue(int from, int to)
    {
        if (from == to || from < 0 || to < 0 || from >= _queue.Count || to >= _queue.Count) return;
        var item = _queue[from];
        RememberQueueEdit(new QueueSplice(from, [item], []), new QueueSplice(to, [], [item]));
        _queue.RemoveAt(from);
        _queue.Insert(to, item);
        if (_index == from) _index = to;
        else if (from < _index && to >= _index) _index--;
        else if (from > _index && to <= _index) _index++;
        BuildShuffle();
        Sidebar.Render();
    }

    public async void PlayQueueAt(int i)
    {
        SaveProgress();
        if (SoftFades && _mp.IsPlaying && _tail == null && i >= 0 && i < _queue.Count) // music: the song fades out first
        {
            var id = _softId + 1;
            await SoftVolume(1, 0);
            if (id != _softId) return;
        }
        PlayAt(i);
        ApplyVolume();
    }

    public void RemoveFromQueue(int i)
    {
        if (i < 0 || i >= _queue.Count) return;
        RememberQueueEdit(new QueueSplice(i, [_queue[i]], []));
        _queue.RemoveAt(i);
        BuildShuffle();
        if (i < _index) _index--;
        else if (i == _index) PlayAt(Math.Min(i, _queue.Count - 1), stopAtEnd: true);
    }

    public void ClearQueue()
    {
        ++_prebufferId; _prebuffering = false;
        if (_queue.Count > 0) RememberQueueEdit(new QueueSplice(0, _queue.ToArray(), []));
        CancelLyricsWork();
        StreamRelay.Reset();
        SaveProgress();
        _mp.Stop();
        _queue.Clear();
        _radio = null;
        ShowIdle();
    }

    void BuildShuffle()
    {
        _shuffle = Enumerable.Range(0, _queue.Count).OrderBy(_ => Random.Shared.Next()).ToList();
    }

    int NextIndex(int dir)
    {
        if (_queue.Count == 0) return -1;
        if (!Settings.Bool("playback.shuffle") || _radio != null) return _index + dir; // a radio plays in its order
        var pos = _shuffle.IndexOf(_index) + dir;
        return pos >= 0 && pos < _shuffle.Count ? _shuffle[pos] : -1;
    }

    long _playRequest;
    long _openToken;
    long _stoppedRequest = -1;
    long _ownPlayRequest = -1;
    bool _openingMedia;
    Task _pendingStop = Task.CompletedTask;

    void FinishOpening()
    {
        _openingMedia = false;
        CancelOpeningBtn.Visibility = Visibility.Collapsed;
        StageCancelOpeningBtn.Visibility = Visibility.Collapsed;
    }

    void CancelOpening_Click(object sender, RoutedEventArgs e) => Stop();

    async void ShowOpeningIfSlow(long request)
    {
        await Task.Delay(800);
        if (request == _playRequest && _openingMedia && IsLoaded)
        {
            CancelOpeningBtn.Visibility = Visibility.Visible;
            StageCancelOpeningBtn.Visibility = Visibility.Visible;
        }
    }

    string? _liveAddress;

    async void WarnIfSilent(long request)
    {
        await Task.Delay(12000);
        if (request == _playRequest && IsLoaded && _mp.State is not (VLCState.Paused or VLCState.Error or VLCState.Ended or VLCState.Stopped or VLCState.NothingSpecial) && _mp.Time < 3000)
            Osd(L.T("No sound is coming from this address. The station may be down or blocked; check the proxy in Settings → Network."), 10);
    }

    async void PlayAt(int i, bool stopAtEnd = false, long startAt = -1, bool? autoplay = null)
    {
        if (i < 0 || i >= _queue.Count)
        {
            if (stopAtEnd) { _mp.Stop(); ShowIdle(); }
            return;
        }
        if (!_fadeStarting) EndCrossfade();
        var request = ++_playRequest;
        _pipeline.Reset();
        CancelLyricsWork(prefetch: false);
        if (_tail == null) StreamRelay.Reset();
        _queueResume = -1;
        _openingMedia = true;
        CancelOpeningBtn.Visibility = Visibility.Collapsed;
        StageCancelOpeningBtn.Visibility = Visibility.Collapsed;
        ShowOpeningIfSlow(request);
        _index = i;
        _switch = Stopwatch.StartNew();
        Perf.Mark("playat: begin");
        await _pendingStop;
        Perf.Mark("playat: after stop");
        if (request != _playRequest) return;
        if (!SnapMode && Settings.Bool("audio.enable") && Settings.Str("audio.device") != "System default"
            && AudioChain.DeviceId(_mp, Settings.Str("audio.device")) == null)
        {
            RecoverAudioOutput(_mp.AudioOutputDeviceEnum.Select(d => AudioChain.DeviceName(d.Description)).Distinct().ToArray(),
                Math.Max(0, startAt), autoplay ?? Settings.Bool("playback.autoplay"));
            return;
        }
        TopUpRadio(); // when the switch is made, not when the song sounds: skipping fast never got there
        // leaving a video: libVLC's stop joins its video output, up to half a second (longer when that video was itself still
        // starting), and inside Play() it froze the window on every quick switch. Stopped off the UI thread first, Play() is
        // a few milliseconds. Not while casting or watching together: their stream has to run on from item to item.
        if (_cast == null && _tail == null && !_isAudio && _mp.State is VLCState.Playing or VLCState.Paused or VLCState.Opening or VLCState.Buffering)
        {
            var player = _mp;
            await Task.Run(player.Stop);
            if (request != _playRequest || _index != i || player != _mp) return; // another switch came meanwhile: it plays instead
        }
        var src = _queue[i];
        var isUrl = src.Contains("://");
        Perf.Mark("playat: media next");
        if (isUrl && YtDlp.Handles(src) && await PlaySite(i, src, startAt, autoplay, request)) return;
        if (request != _playRequest || _index != i || _queue.ElementAtOrDefault(i) != src) return; // moved on while yt-dlp was busy
        var media = isUrl ? new Media(Vlc, new Uri(StreamRelay.Open(src))) : new Media(Vlc, src, FromType.FromPath);
        try
        {
            var parse = isUrl ? MediaParseOptions.ParseNetwork : MediaParseOptions.ParseLocal | MediaParseOptions.FetchLocal;
            if (Settings.Bool("library.netmeta")) parse |= MediaParseOptions.FetchNetwork;
            var parsing = media.Parse(parse, 3000);
            var ext = isUrl ? "" : Path.GetExtension(src);
            if (!isUrl && (AudioExt.Contains(ext) || VideoExt.Contains(ext)))
            {
                // a known local file starts playing at once; its tags and cover fill in when parsing is done (~0.1 s)
                _metaPending = true;
                StartMedia(media, src, isUrl, startAt, autoplay ?? Settings.Bool("playback.autoplay"));
                await parsing;
                T("parsed");
                _switchParsed = _switch?.ElapsedMilliseconds ?? 0;
                _metaPending = false;
                if (request != _playRequest || _index != i || CurrentPath != src) return;
                ApplyMeta(media, src, isUrl, parsed: true);
                T("applymeta parsed");
                return;
            }
            await parsing;
            _switchParsed = _switch?.ElapsedMilliseconds ?? 0;
            if (request != _playRequest || _index != i || _queue.ElementAtOrDefault(i) != src) return; // user moved on while we were parsing
            _liveAddress = isUrl && media.Duration <= 0 && media.ParsedStatus != MediaParsedStatus.Timeout ? src : null;
            StartMedia(media, src, isUrl, startAt, autoplay ?? Settings.Bool("playback.autoplay"));
            if (isUrl) WarnIfSilent(request);
        }
        finally { Library.DisposeLater(media); }
    }

    bool _metaPending, _ytDlpDeclined;
    int _missedInRow; // songs not found on YouTube one after another

    /// <summary>
    /// The next two web items (Spotify imports, YouTube) are resolved while this one plays, so the switch to them is
    /// immediate: yt-dlp takes a few seconds per song. In play order, shuffle included.
    /// </summary>
    void LookAhead()
    {
        if (!YtDlp.Available || _queue.Count == 0) return;
        var order = Settings.Bool("playback.shuffle") && _radio == null && _shuffle.Count == _queue.Count ? _shuffle : Enumerable.Range(0, _queue.Count).ToList();
        var at = order.IndexOf(_index);
        var q = Settings.Str("playback.quality");
        for (var k = 1; k <= 2 && at >= 0; k++)
        {
            var next = _queue[order[(at + k) % order.Count]];
            if (next.Contains("://") && YtDlp.Handles(next) && !YtDlp.IsPlaylistPage(next))
                _ = YtDlp.ResolveItemAsync(next, q == "Best available" ? 0 : int.Parse(q.TrimEnd('p')), audioOnly: !Settings.Bool("video.enable"));
        }
    }

    /// A web page (YouTube and the rest) through yt-dlp: a playlist or channel turns into its videos, a video into its
    /// stream addresses. True when it took care of the item (or the user moved on); false lets libVLC try the address.
    /// </summary>
    async Task<bool> PlaySite(int i, string src, long startAt, bool? autoplay, long request)
    {
        // a song from a Spotify import that isn't on disk: only yt-dlp can find it (libVLC can't open "ytsearch://")
        var search = src.StartsWith("ytsearch://");
        if (!YtDlp.Available && (_ytDlpDeclined || !await OfferYtDlp())) return search;
        Osd(search ? L.F("Looking for it on YouTube: {0}", Uri.UnescapeDataString(src["ytsearch://".Length..])) : L.T("Loading…"), 30);
        if (await YtDlp.ExpandAsync(src) is { Count: > 0 } items)
        {
            if (request != _playRequest || _index != i || _queue.ElementAtOrDefault(i) != src) return true;
            _queue.RemoveAt(i);
            _queue.InsertRange(i, items.Select(x => x.Url));
            foreach (var (url, title) in items) if (title.Length > 0 && Library.HistoryOf(url) == null) Library.Titles[url] = title;
            BuildShuffle();
            PlayAt(i, startAt: startAt, autoplay: autoplay);
            return true;
        }
        var q = Settings.Str("playback.quality");
        var s = await YtDlp.ResolveItemAsync(src, q == "Best available" ? 0 : int.Parse(q.TrimEnd('p')), audioOnly: !Settings.Bool("video.enable"));
        if (request != _playRequest || _index != i || _queue.ElementAtOrDefault(i) != src) return true;
        // a failed search stops here with the reason (YouTube blocked, "confirm you're not a bot"…) instead of handing
        // the address to libVLC, which failed too and went on to the next song: a chain of waits that looked like a hang
        if (s == null)
        {
            FinishOpening();
            // an age check or "confirm you're not a bot": the first time, ask which browser's sign-in to use, then try again
            // asked again when the sign-in chosen earlier didn't work (out of date, or a profile that isn't signed in), but
            // not again and again for the same choice
            if (YtDlp.WantsSignIn(YtDlp.LastError) && _askedFor != Settings.Str("net.cookies"))
            {
                var tried = Settings.Str("net.cookies") is { Length: > 0 } c && c != "Off" ? c : null;
                _askedFor = Settings.Str("net.cookies");
                if (AskCookies(tried)) { YtDlp.Forget(src); PlayAt(i, startAt: startAt, autoplay: autoplay); return true; }
            }
            // the chosen browser's cookies couldn't be read (it's open, or a newer Chrome / Edge keeps them locked)
            var cookieTrouble = YtDlp.LastError is { } err && err.Contains("cookie", StringComparison.OrdinalIgnoreCase) && !YtDlp.WantsSignIn(err);
            Osd(cookieTrouble ? L.T("Couldn't read the browser's sign-in. Close the browser and try again, or choose Firefox or a cookies.txt file in Settings → Network.")
                : YtDlp.LastError ?? L.T(search ? "Not found on YouTube" : "yt-dlp couldn't open this page"), 8);
            // a song that isn't there is skipped, so a playlist plays on; three in a row means YouTube itself is unreachable
            // (offline, "confirm you're not a bot"): then it stops instead of running through the whole list
            if (search && ++_missedInRow < 3)
            {
                await Task.Delay(1500);
                if (request == _playRequest && _index == i && _queue.ElementAtOrDefault(i) == src) NextInQueue();
            }
            return search;
        }
        _missedInRow = 0;
        // through a proxy the site's addresses only open from that proxy: Pylon fetches them for libVLC (StreamRelay)
        var media = new Media(Vlc, new Uri(StreamRelay.Wrap(s.Url, s.UserAgent, s.Referer)));
        try
        {
            if (s.Audio != null) media.AddSlave(MediaSlaveType.Audio, 4, StreamRelay.Wrap(s.Audio, s.UserAgent, s.Referer));
            if (s.UserAgent != null) media.AddOption(":http-user-agent=" + s.UserAgent);
            if (s.Referer != null) media.AddOption(":http-referrer=" + s.Referer);
            var known = Library.Data.Meta.GetValueOrDefault(src);
            media.SetMeta(MetadataType.Title, known?.Title ?? s.Title);
            if ((known?.Artist ?? s.Artist) is { } by) media.SetMeta(MetadataType.Artist, by);
            if ((known?.Art ?? s.Thumbnail) is { } art) media.SetMeta(MetadataType.ArtworkURL, art); // an imported song: its album cover, not the video's frame
            Osd("", 0);
            _liveAddress = s.Live || s.Url == src ? src : null;
            StartMedia(media, src, isUrl: true, s.Live ? -1 : startAt, autoplay ?? Settings.Bool("playback.autoplay"), audio: !s.HasVideo);
            WarnIfSilent(request);
        }
        finally { Library.DisposeLater(media); }
        return true;
    }

    string? _askedFor; // the sign-in setting already asked about this run: "Not now" isn't asked again for every song

    /// <summary>
    /// YouTube wants a signed-in viewer. Pylon asks where to take the sign-in from: the browser Windows opens links with,
    /// another installed one (with its profile when it has several), or a cookies.txt file. Stored in Settings → Network.
    /// </summary>
    bool AskCookies(string? tried = null)
    {
        var browsers = BrowserCookies.Installed();
        List<string> options = [.. browsers.Select(b => BrowserCookies.IsDefault(b) ? L.F("{0} (your main browser)", b) : b), L.T("A cookies.txt file…"), L.T("Not now")];
        // "Firefox:D:\…\profile" → "Firefox, profile"
        var what = tried == null ? null : tried.IndexOf(':') is var colon and > 0 ? $"{tried[..colon]}, {Path.GetFileName(tried[(colon + 1)..].TrimEnd('\\'))}" : tried;
        var pick = tried == null
            ? DialogWindow.Choose(this, "Sign in to YouTube", "YouTube wants you signed in",
                options, "For age-restricted videos and \"confirm you're not a bot\": Pylon can use the sign-in of a browser where you're logged in to YouTube. The cookies stay on this computer and go only to YouTube. Firefox works best; close Chrome or Edge before using them.")
            : DialogWindow.Choose(this, "Sign in to YouTube", L.F("The sign-in from {0} didn't work", what),
                options, "YouTube didn't accept it: it's out of date, or that profile isn't signed in. Open YouTube in the browser you use every day, check that you're signed in, and choose that browser and profile here (or a fresh cookies.txt).");
        if (pick < 0 || pick == options.Count - 1) return false;
        if (pick == options.Count - 2)
        {
            var dlg = new OpenFileDialog { Filter = "cookies.txt|*.txt|*.*|*.*" };
            if (dlg.ShowDialog(this) != true) return false;
            Settings.Set("net.cookiefile", dlg.FileName);
            Settings.Set("net.cookies", "cookies.txt");
            return true;
        }
        var browser = browsers[pick];
        var profiles = BrowserCookies.Profiles(browser);
        var profile = profiles.Count switch
        {
            0 => "",
            1 => profiles[0].Id,
            _ => DialogWindow.Choose(this, "Sign in to YouTube", L.F("Which {0} profile is signed in to YouTube?", browser), [.. profiles.Select(p => p.Name)]) is var k and >= 0 ? profiles[k].Id : null,
        };
        if (profile == null) return false;
        Settings.Set("net.cookies", profile is "" or "Default" ? browser : $"{browser}:{profile}");
        return true;
    }

    async Task<bool> OfferYtDlp()
    {
        if (!DialogWindow.OfferYtDlp(this)) { _ytDlpDeclined = true; return false; }
        var meter = new Meter();
        var ok = await YtDlp.InstallAsync(new Progress<double>(p => OsdProgress(L.F("Downloading yt-dlp… {0}%", (int)(p * 100)), p, meter, 5)));
        if (!ok) Osd(L.T("Couldn't download yt-dlp from GitHub. Check the connection (or VPN) and try again."), 6);
        return ok;
    }

    /// <summary>Title, artist, cover and everything derived from the tags; run again once a quick-started file is parsed.</summary>
    void ApplyMeta(Media media, string src, bool isUrl, bool parsed)
    {
        if (parsed && !isUrl && VideoExt.Contains(Path.GetExtension(src)) && media.Tracks.Length > 0 && media.Tracks.All(t => t.TrackType != TrackType.Video))
        {
            _isAudio = true; // e.g. an .mp4 that only holds music
            Seek.Waveform = MiniSeek.Waveform = true;
            ApplyLayout();
            UpdateControlButtons();
        }
        var title = media.Meta(MetadataType.Title);
        if (isUrl && Library.Titles.TryGetValue(src, out var named)) title = named;
        if (string.IsNullOrWhiteSpace(title)) title = Library.DisplayName(src);
        var artist = media.Meta(MetadataType.Artist);
        var tagless = string.IsNullOrWhiteSpace(artist);
        if (tagless && !isUrl)
        {
            // recognized earlier (kept in the library), else "Artist - Title" from the file name
            if (Library.Data.Meta.GetValueOrDefault(src) is { Artist.Length: > 0 } known) (title, artist) = (known.Title ?? title, known.Artist);
            else (title, artist) = Library.FromFileName(src, title);
        }
        _title = title;
        _artist = string.IsNullOrWhiteSpace(artist) ? null : artist;
        _track = (title, _artist, media.Meta(MetadataType.Album), media.Duration / 1000.0);
        _tags = string.Join("\n", Enum.GetValues<MetadataType>().Select(t => media.Meta(t)).Where(v => !string.IsNullOrEmpty(v)));
        if (_cast != null) _cast.Title = title;
        SessionTrack(_isAudio, title, _artist, _track.Album, media.Meta(MetadataType.ArtworkURL));
        TitleText.Text = Settings.Bool("ui.titlefile") ? title : "Pylon";
        MiniTitle.Text = string.IsNullOrWhiteSpace(artist) ? title : $"{title} - {artist}";
        Title = $"{title} - Pylon";
        MusicCaption.Text = MiniTitle.Text;
        if (_tray != null) _tray.Tip = MiniTitle.Text;
        SetArtwork(media.Meta(MetadataType.ArtworkURL));
        if (!parsed) return;
        if (ArtImage.Source == null && _isAudio && !isUrl) EmbeddedCover(src);
        // no tags: name it by its sound (AcoustID); the result is kept in the library
        if (_isAudio && !isUrl && tagless && Library.Data.Meta.GetValueOrDefault(src) is not { Artist.Length: > 0 } && Settings.Bool("library.netmeta")) RecognizeSong(src, quiet: true);
        if (Library.HistoryOf(src) is { } h) Library.Remember(src, title, _artist, h.Time, media.Duration, _isAudio);
        _lyricsFor = null;
        ApplyLyricsLayout(); // now with the real title and artist
        Sidebar.RenderPlayback();
    }

    /// <summary>An MP4 / MOV whose samples sit in fragments (moov holds an mvex box): reads a few box headers, no more.</summary>
    public static bool IsFragmentedMp4(string path)
    {
        if (Path.GetExtension(path).ToLowerInvariant() is not (".mp4" or ".m4v" or ".mov" or ".3gp")) return false;
        try
        {
            using var f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 4096);
            var head = new byte[16];
            long BoxSize(out string type, long at)
            {
                f.Position = at;
                if (f.Read(head, 0, 8) < 8) { type = ""; return 0; }
                type = System.Text.Encoding.ASCII.GetString(head, 4, 4);
                long size = (uint)(head[0] << 24 | head[1] << 16 | head[2] << 8 | head[3]);
                if (size == 1 && f.Read(head, 8, 8) == 8) size = (long)System.Buffers.Binary.BinaryPrimitives.ReadUInt64BigEndian(head.AsSpan(8));
                return size < 8 ? 0 : size;
            }
            for (long at = 0, n = 0; at < f.Length && n < 16; n++) // ftyp, (free), moov...
            {
                var size = BoxSize(out var type, at);
                if (size == 0) return false;
                if (type == "moof") return true;
                if (type == "moov")
                    for (long c = at + 8, m = 0; c < at + size && m < 64; m++)
                    {
                        var cs = BoxSize(out var child, c);
                        if (cs == 0) break;
                        if (child == "mvex") return true;
                        c += cs;
                    }
                at += size;
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return false;
    }

    void StartMedia(Media media, string src, bool isUrl, long startAt, bool autoplay, bool? audio = null)
    {
        ++_prebufferId; _prebuffering = false;
        if (startAt <= 0) _scrobbleFor = null;
        if (_recording && CurrentPath != _recordSrc) EndRecording();
        else if (_recording && File.Exists(_recordFile)) _recordFile = _recordFile![..^3] + "+.ts";
        _errorAttempt++;
        _playbackDiagnostics.Clear();
        var ext = isUrl ? "" : Path.GetExtension(src);
        _isAudio = audio ?? (AudioExt.Contains(ext) || (media.Tracks.Length > 0 && media.Tracks.All(t => t.TrackType != TrackType.Video)));
        _lyricsFor = null;
        _remoteForced = false; // something of Pylon's own plays: the stage is Pylon's again
        Perf.Mark("start media");
        T("start media");
        ApplyMeta(media, src, isUrl, parsed: false);
        var title = _title;
        T("applymeta");
        var folder = isUrl ? null : Path.GetFileName(Path.GetDirectoryName(src));
        FolderText.Text = folder;
        FolderBtn.Visibility = string.IsNullOrEmpty(folder) ? Visibility.Collapsed : Visibility.Visible;

        Seek.Waveform = MiniSeek.Waveform = _isAudio;
        Seek.SetWaveSeed(src);
        MiniSeek.SetWaveSeed(src);
        if (_isAudio && !isUrl && (Settings.Bool("ui.realwave") || Measured)) LoadWaveform(src);
        ClearLoop();
        _is360 = false;
        T("waveform+seek");
        _view.Reset(animate: false);
        _chapters = [];
        UpdateMarks();

        // continue where you left off: Never / Ask (mockup banner) / Always
        var h = Library.HistoryOf(src);
        var resumable = h is { Time: > 10_000, Progress: < 0.95 } && !_isAudio && Settings.Bool("privacy.position");
        _resumeAt = 0;
        if (startAt < 0 && resumable)
        {
            switch (Settings.Str("playback.resume"))
            {
                case "Always": startAt = h!.Time; break;
                case "Ask": _resumeAt = h!.Time; break;
            }
        }
        if (_resumeAt > 0) Motion.In(ResumeBanner, dy: 24, scale: 0.96);
        else ResumeBanner.Visibility = Visibility.Collapsed;
        ResumeText.Text = L.F("You’ve watched till {0} already.", Fmt(_resumeAt));
        if (_resumeAt > 0) { _resumeTimer.Stop(); _resumeTimer.Start(); }

        if (startAt > 0) media.AddOption(FormattableString.Invariant($":start-time={startAt / 1000.0:0.###}"));
        // waveOut starts playing with almost nothing buffered: with the computer busy it ran dry for 5-10 ms in the first
        // 0.15 s now and then (in 1-2 starts of 3, in libVLC on its own too). Music starts paused for a moment and has a
        // buffer by then (3 starts in 4 clean; the rest past 0.1 s)
        _prebuffering = false;
        var prebuffer = autoplay && _isAudio && AudioChain.Output == "waveout";
        if (!autoplay || prebuffer) media.AddOption(":start-paused");
        if (_second != null) SetSecondSubtitle(null, null); // it belonged to the previous video
        if (_isAudio) media.AddOption(":no-sub-autodetect-file"); // music: libVLC tried every .ttml / .lrc beside it as a subtitle
        // fragmented MP4 (OBS recordings and replays, DASH downloads): libVLC's own MP4 reader starts decoding mid-group
        // after a seek, so the picture froze until the next keyframe (up to 2 s) while the sound already played on.
        // libavformat (FFmpeg's reader, as in MPC-HC) seeks to the keyframe and catches up: ~0.1 s instead of 0.6-1.6 s.
        if (!isUrl && !_isAudio && (IsFragmentedMp4(src) || Keyframes.IsTs(src))) media.AddOption(":demux=avformat"); // TS: see Keyframes
        foreach (var sub in Library.Data.Subtitles.GetValueOrDefault(src) ?? [])
            if (File.Exists(sub)) media.AddSlave(MediaSlaveType.Subtitle, 4, new Uri(sub).AbsoluteUri);
        // recording and network streaming both duplicate what's playing; local playback stays on the display branch
        var branches = new List<string>();
        if (_recording && _recordFile != null) branches.Add($"std{{access=file,mux=ts,dst='{_recordFile.Replace("'", "")}'}}");
        if (_cast != null) branches.Add(_cast.SoutBranch);
        if (branches.Count > 0)
        {
            media.AddOption($":sout=#duplicate{{dst=display,{string.Join(",", branches.Select(b => "dst=" + b))}}}");
            media.AddOption(":sout-keep"); // the network stream stays open from one item to the next
        }

        _rateApplied = false;
        _trackGain = MeasuredGain(src) ?? 1;
        if (_tail == null) AudioChain.SetGain(_mp, _trackGain); // during a crossfade the fade brings it in
        if (!_isAudio && _mp.Hwnd == IntPtr.Zero) { Video.ApplyTemplate(); Video.MediaPlayer = null; Video.MediaPlayer = _mp; } // never let libVLC open its own window
        Perf.Mark($"play, video hwnd {_mp.Hwnd}");
        var playAt = Stopwatch.StartNew();
        if (!isUrl && OwnEngineFits(src))
        {
            _mp.Media = media; // its tags and tracks still come from libVLC's parsing
            ApplyVolume();
            var device = Settings.Str("audio.device");
            var added = Library.Data.Subtitles.GetValueOrDefault(src)?.Where(File.Exists).ToList() ?? [];
            var files = Settings.Bool("subs.autoload") ? SubText.Beside(src) : added; // Beside puts the ones added in Pylon first
            _ownPlayRequest = _playRequest;
            _mp.PlayOwn(src, Math.Max(0, startAt), !autoplay, device == "System default" ? null : device.Split(" ($")[0],
                new TrackChoice(Settings.Int("playback.audiotrack"), Settings.Lang("audio.lang"), Settings.Int("playback.subtrack"), Settings.Lang("subs.lang"), Settings.Bool("subs.enable")), files, added.Count);
        }
        else _mp.Play(media);
        _switchStartMedia = playAt.ElapsedMilliseconds;
        T("play called");
        if (prebuffer)
        {
            var (mp, id) = (_mp, ++_prebufferId);
            _prebuffering = true;
            _ = Task.Delay(Prebuffer).ContinueWith(_ => Dispatcher.BeginInvoke(() =>
            {
                if (mp != _mp || id != _prebufferId) return;
                _prebuffering = false;
                mp.SetPause(false);
            }));
        }
        if (Perf.Enabled && !_isAudio && !_mp.OnOwnEngine) // libVLC crashes on the statistics of a media it doesn't play
            new DispatcherTimer(TimeSpan.FromMilliseconds(5), DispatcherPriority.Send, (t, _) =>
            {
                if (media.Statistics.DisplayedPictures == 0) return;
                ((DispatcherTimer)t!).Stop();
                Perf.Mark("first video picture");
            }, Dispatcher).Start();
        MaybeTrackPopup(_index);
        Library.Remember(src, title, _artist, h?.Time ?? 0, media.Duration, _isAudio);
        Library.CountPlay(src);
        T("library remember");
        LookAhead();
        LyricsAhead();
        _preview.Open(null);
        T("lookahead"); // it opens when the picture's shape is known: OpenSeekPreview
        if (Settings.Bool("osd.filename") && !_isAudio) Osd(title, Settings.Num("osd.filetime"));
        ApplyLayout();
        T("layout");
        UpdateControlButtons();
        Sidebar.RenderPlayback();
        T("sidebar");
        if (_mini) SizeMini();
    }

    Stopwatch? _switch;
    internal static List<string>? Trace;
    static Stopwatch? _traceClock;
    [System.Diagnostics.Conditional("DEBUG")] internal static void T(string what) { if (Trace != null) Trace.Add($"{_traceClock!.ElapsedMilliseconds} {what}"); }

    long _switchParsed, _switchStartMedia;
    public string SwitchTiming = "";

    string? _ownRefused;
    bool _afterOwnEngine;
    static readonly bool ShowEngine = Environment.GetEnvironmentVariable("PYLON_SHOW_ENGINE") != null; // while trying the engine: which one plays

    /// <summary>Whether this file can go on Pylon's own engine: nothing asked for that only libVLC has.</summary>
    bool OwnEngineFits(string src)
    {
        if (!Settings.Bool("playback.ownengine") || !Player.SupportsOwnVolume(VolumeLevel, _trackGain) || _cast != null || _recording || _party != null || _hosting || _tail != null || _second != null || src == _ownRefused) return false;
        if (SnapMode && Environment.GetEnvironmentVariable("PYLON_SNAP_AUDIO") == null) return false; // tests stay silent unless they ask
        if (AudioChain.HasEffects || !Settings.Bool("video.enable") || !Settings.Bool("audio.enable")) return false;
        string[] plain = ["video.hdr", "video.upscale", "video.aspect", "video.crop", "video.zoom", "video.scale", "audio.speakers", "audio.delay", "fxv.hue", "fxv.brightness", "fxv.contrast", "fxv.saturation", "fxv.gamma", "fxv.crop.t", "fxv.crop.b", "fxv.crop.l", "fxv.crop.r",
            "subs.encoding", "subs.matching", "subs.folders", "subs.direction"];
        if (plain.Any(key => Settings.Str(key) != Settings.Find(key)?.Default) || Settings.Str("video.deint") == "On") return false;
        if (Library.Data.Subtitles.GetValueOrDefault(src)?.Any(f => !TextSubtitle(f)) == true) return false;
        if (Settings.Bool("subs.autoload") && StyledSubtitleBeside(src)) return false;
        return VideoEngine.Load();
    }

    /// <summary>The setting was turned on: its libraries come now, with the user's consent, or the setting goes back off.</summary>
    async void EnsureOwnEngine()
    {
        if (!Settings.Bool("playback.ownengine") || _engineLibsBusy) return; // turned off and on during the download: one download, not two into the same file
        if (!VideoEngine.LibsInstalled)
        {
            _engineLibsBusy = true;
            try { await InstallEngineLibs(); }
            finally { _engineLibsBusy = false; }
            if (!VideoEngine.LibsInstalled) return;
        }
        _ = Task.Run(VideoEngine.Warm);
    }

    bool _engineLibsBusy;

    /// <summary>The download was already agreed to (the welcome window): don't ask again.</summary>
    public static bool EngineAgreed;

    async Task InstallEngineLibs()
    {
        {
            if (!SnapMode && !EngineAgreed && !DialogWindow.OfferTool(this, "FFmpeg", "Pylon's own video engine",
                    "The engine needs FFmpeg's libraries, free and open-source. Pylon can download them now (about 80 MB from github.com/BtbN/FFmpeg-Builds); they're only used for this engine."))
            {
                Settings.Set("playback.ownengine", "false");
                return;
            }
            Osd(L.T("Downloading FFmpeg…"), 120);
            var libsMeter = new Meter();
            if (!await Ffmpeg.InstallEngineLibsAsync(new Progress<double>(p => OsdProgress(L.F("FFmpeg {0}%", (int)(p * 100)), p, libsMeter, 120))))
            {
                Osd(L.T("Couldn't download FFmpeg"), 3);
                Settings.Set("playback.ownengine", "false");
                return;
            }
            Osd(L.T("The engine is ready: it starts with the next video"), 3);
        }
    }

    static bool TextSubtitle(string file) => Path.GetExtension(file).ToLowerInvariant() is ".srt" or ".vtt";

    /// <summary>A subtitle file libVLC would load that the engine draws poorly or not at all: styled ones, pictures.</summary>
    static bool StyledSubtitleBeside(string src)
    {
        var dir = Path.GetDirectoryName(src);
        if (dir == null) return false;
        var stem = Path.GetFileNameWithoutExtension(src);
        string[] kinds = [".ass", ".ssa", ".sub", ".idx", ".sup"];
        try { return Directory.EnumerateFiles(dir, stem + "*").Any(f => kinds.Contains(Path.GetExtension(f).ToLowerInvariant())); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }

    void OnPlaying()
    {
        Perf.Mark("playing");
        if (_stoppedRequest == _playRequest) return;
        FinishOpening();
        SkipLeadingSilence();
        if (_switch != null) { SwitchTiming = $"parsed {_switchParsed} ms, StartMedia blocked the UI {_switchStartMedia} ms, playing {_switch.ElapsedMilliseconds} ms"; _switch = null; }
        LoadChapters();
        Detect360();
        if (!_rateApplied)
        {
            _rateApplied = true;
            if (Math.Abs(Settings.Num("playback.speed") - 1) > 0.01) _mp.SetRate((float)Settings.Num("playback.speed"));
            ApplyVideoSettings();
            ApplyAudioSettings();
            RestorePlaybackChoices();
            if (!_isAudio && Settings.Bool("video.fullscreen") && !_fullscreen && !_mini) ToggleFullscreen();
        }
        KeepAwake(!_isAudio && Settings.Bool("video.screensaver"));
        if (_mp.OnOwnEngine) StartOwnSubtitles();
        else if (_afterOwnEngine) ApplyVolume(); // the engine left the session's volume at 100 %
        _afterOwnEngine = _mp.OnOwnEngine;
        ErrorLog.Note("audio level", FormattableString.Invariant($"engine={(_mp.OnOwnEngine ? "Pylon" : "libVLC")}; requested={VolumePercent}%; output={AudioChain.Output}; libVLC volume={_mp.Volume}; track gain={_trackGain:0.###}; muted={_mp.Mute}"));
        if (ShowEngine && !_isAudio) Osd(_mp.OnOwnEngine ? "Движок: Pylon" : "Движок: libVLC", 4);
        NoticePartialPlayback(_errorAttempt, _mp, CurrentPath);
    }

    async void NoticePartialPlayback(long attempt, Player player, string? path)
    {
        await Task.Delay(2000);
        if (!IsLoaded || attempt != _errorAttempt || player != _mp || path == null || path != CurrentPath || !_mp.IsPlaying || _mp.OnOwnEngine) return;
        var messages = _playbackDiagnostics.Snapshot();
        if (!PlaybackDiagnostics.HasDecoderFailure(messages)) return;
        if (_mp.Media is not { } media) return;
        var stats = media.Statistics;
        var missingAudio = Settings.Bool("audio.enable") && stats.DecodedAudio == 0 && media.Tracks.Any(t => t.TrackType == TrackType.Audio);
        var missingVideo = Settings.Bool("video.enable") && stats.DecodedVideo == 0 && media.Tracks.Any(t => t.TrackType == TrackType.Video);
        if (!missingAudio && !missingVideo) return;
        var reason = "Playback continues, but the engine could not decode one or more tracks. See Last playback error for details.";
        _lastPlaybackFailure = new(reason, string.Join("\n", messages));
        _lastFailedName = Library.DisplayName(path);
        Osd(L.T(reason), 10);
    }

    void OnEnded()
    {
        if (_stoppedRequest == _playRequest) return;
        SaveProgress(finished: true);
        KeepAwake(false);
        if (_sleepEndOfItem) { _sleepEndOfItem = false; Refresh(); Osd(L.T("Sleep timer: stopped")); return; }
        if (Settings.Str("playback.repeat") == "One") { PlayAt(_index, startAt: 0); return; }
        if (Settings.Bool("playback.stopeach")) { Refresh(); return; }
        var next = NextIndex(+1);
        if (next < 0 && Settings.Str("playback.repeat") == "All" && _queue.Count > 0)
        {
            BuildShuffle();
            next = Settings.Bool("playback.shuffle") ? _shuffle[0] : 0;
        }
        if (next >= 0 && next < _queue.Count) { PlayAt(next); return; }
        if (!_isAudio && Settings.Bool("playback.nextepisode") && NextInFolder() is { } episode) { PlayEpisode(episode); return; }
        switch (Settings.Str("playback.finish"))
        {
            case "Clear the queue": ClearQueue(); break;
            case "Close Pylon": Close(); break;
            default: _mp.Stop(); ShowIdle(); break;
        }
    }

    string? _retried;

    long _errorAttempt;
    long _reportedErrorAttempt = -1;

    async void OnError()
    {
        if (_stoppedRequest == _playRequest) return;
        FinishOpening();
        // a web address YouTube turned down (a 403 now and then, or one that ran out while waiting): fetched again once
        // before giving up on the song
        if (CurrentPath is { } web && YtDlp.Handles(web) && _retried != web)
        {
            _retried = web;
            YtDlp.Forget(web);
            PlayAt(_index, startAt: Math.Max(0, _mp.Time));
            return;
        }
        if (CurrentPath is not { } failedPath) return;
        var attempt = _errorAttempt;
        if (_reportedErrorAttempt == attempt) return;
        _reportedErrorAttempt = attempt;
        var player = _mp;
        var name = Library.DisplayName(failedPath);
        var tracks = string.Join("; ", (_mp.Media?.Tracks ?? []).Select(t => $"{t.TrackType}: {FourCC(t.Codec)}"));
        var messages = _playbackDiagnostics.Snapshot();
        var failure = await Task.Run(() => PlaybackDiagnostics.Inspect(failedPath, messages));
        if (!IsLoaded || Dispatcher.HasShutdownStarted || attempt != _errorAttempt || CurrentPath != failedPath || _mp != player) return;
        failure = failure with { Details = $"Engine: {(_mp.OnOwnEngine ? "Pylon" : "libVLC")}\nTracks: {(tracks.Length > 0 ? tracks : "not identified")}\n" + failure.Details };
        _lastPlaybackFailure = failure;
        _lastFailedName = name;
        ErrorLog.Note("playback error", L.T(failure.Reason) + "\n" + failure.Details);
        if (!SnapMode && IsVisible && (_queue.Count == 1 || Settings.Bool("general.errors")))
            DialogWindow.PlaybackError(_settings is { IsVisible: true } ? _settings : this, name, failure);
        else Osd(L.F("Can't open {0}", name) + "\n" + L.T(failure.Reason), 8);
        if (attempt != _errorAttempt || CurrentPath != failedPath || _mp != player) return;
        var next = NextIndex(+1);
        if (next >= 0 && next < _queue.Count) PlayAt(next);
    }

    /// <summary>Stores position for history / "Continue watching".</summary>
    void SaveProgress(bool finished = false)
    {
        if (CurrentPath is not { } path || _mp.Length <= 0) return;
        var t = finished ? _mp.Length : _mp.Time;
        if (t <= 0) return;
        Library.Remember(path, _title, _artist, t, _mp.Length, _isAudio);
    }

    /// <summary>
    /// The cover from a file or a web address. A web cover (Spotify, YouTube, Deezer) is fetched in the background: given
    /// to WPF directly it downloads on its own, can't be frozen, and the player showed no cover while the list and
    /// Discord had one.
    /// </summary>
    void SetArtwork(string? url)
    {
        if (url == null) { SetArtwork((BitmapSource?)null); return; }
        var web = url.StartsWith("http", StringComparison.OrdinalIgnoreCase);
        var path = CurrentPath;
        if (web) SetArtwork((BitmapSource?)null); // not the previous song's cover meanwhile; a file's comes a moment later
        _ = Load();

        async Task Load()
        {
            // a 900 px decode took the UI thread for tens of milliseconds on every track change
            var art = await Task.Run(() => web ? Library.LoadImage(url, 900) : LoadFull(url)) as BitmapSource;
            if (CurrentPath == path && (art != null || !web)) SetArtwork(art);
        }
    }

    /// <summary>A cover found after the song started (Deezer, while a playlist's covers are filled in): shown at once.</summary>
    void ArtFound()
    {
        if (ArtImage.Source == null && CurrentPath is { } p && Library.Data.Meta.GetValueOrDefault(p)?.Art is { } art) SetArtwork(art);
    }

    void SetArtwork(BitmapSource? bmp)
    {
        ArtImage.Source = bmp;
        ArtBackdrop.SetImage(bmp);
        Scene.SetCover(bmp);
        LyricsPane.SetCover(bmp);
        // the visualizer under the cover takes the cover's color too, like the full-screen one; the theme's accent without one
        var accent = (TryFindResource("Accent") as SolidColorBrush)?.Color ?? Colors.Orange;
        MusicSpectrum.Tint = bmp != null && _isAudio ? SceneView.Palette(bmp, accent).Item1 : null;
        ApplyMusicBg();
        ArtPlaceholder.Visibility = bmp == null ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>"Recognize song" (or a song without tags): title, artist, album and cover from its sound.</summary>
    readonly HashSet<string> _recognizeTried = [];

    async void RecognizeSong(string src, bool quiet = false)
    {
        // automatic runs: once per file per session (a song AcoustID doesn't know stays unknown)
        if (!Recognize.Possible || quiet && !_recognizeTried.Add(src)) return;
        if (!quiet) Osd(L.T("Listening…"), 15);
        var result = await Recognize.IdentifyDetailedAsync(src);
        var song = result.Song;
        if (CurrentPath != src) return;
        if (song == null) { if (!quiet) Osd(L.T(result.Message), 8); return; }
        // the Cover Art Archive has no picture for many releases: iTunes by the name we now know
        if (song.Cover == null && await Covers.FindAsync(song.Artist, song.Title, song.Album) is { } found) song = song with { Cover = found };
        if (CurrentPath != src) return;
        var meta = Library.Data.Meta.GetValueOrDefault(src) ?? new TrackMeta();
        (meta.Title, meta.Artist, meta.Album) = (song.Title, song.Artist, song.Album ?? meta.Album);
        if (song.Cover != null) meta.Art = new Uri(song.Cover).AbsoluteUri;
        try { meta.Stamp = File.GetLastWriteTimeUtc(src).Ticks; } catch (IOException) { } // the tag indexer keeps it until the file changes
        Library.Data.Meta[src] = meta;
        _title = song.Title;
        _artist = song.Artist;
        _track = (song.Title, song.Artist, song.Album, _track.Duration);
        MiniTitle.Text = MusicCaption.Text = $"{song.Title} - {song.Artist}";
        TitleText.Text = Settings.Bool("ui.titlefile") ? song.Title : "Pylon";
        Title = $"{song.Title} - Pylon";
        if (meta.Art != null) SetArtwork(meta.Art);
        SessionTrack(true, song.Title, song.Artist, song.Album, meta.Art);
        Library.Remember(src, song.Title, song.Artist, _mp.Time, _mp.Length, true);
        Library.Touch();
        _lyricsFor = null;
        ApplyLyricsLayout(); // lyrics by the real name now
        Osd($"{song.Title} - {song.Artist}", 3);
    }

    /// <summary>A song without embedded art gets one from iTunes (Covers), on screen and in the Windows media flyout.</summary>
    /// <summary>
    /// The picture inside the file when libVLC named none: its parse gives up after 3 s (a sleeping disk spinning up, a busy
    /// preparser) and isn't repeated, so a song with embedded art showed the placeholder. Windows' thumbnail reads that art;
    /// only then the internet, when allowed.
    /// </summary>
    async void EmbeddedCover(string src)
    {
        var art = await Task.Run(() => Library.ShellThumbnail(src, 900));
        if (CurrentPath != src || ArtImage.Source != null) return;
        if (art != null) SetArtwork(art);
        else if (Settings.Bool("library.netmeta")) FetchCover(src);
    }

    async void FetchCover(string src)
    {
        var file = await Covers.FindAsync(_track.Artist, _track.Title, _track.Album);
        if (CurrentPath != src || ArtImage.Source != null) return;
        if (file == null) { RecognizeSong(src, quiet: true); return; } // names that find nothing may be wrong: ask the sound
        
        var url = new Uri(file).AbsoluteUri;
        SetArtwork(url);
        SessionTrack(true, _title, _artist, _track.Album, url);
    }

    static BitmapImage? LoadFull(string url)
    {
        try
        {
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.UriSource = new Uri(url);
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.DecodePixelWidth = 900;
            bmp.EndInit();
            bmp.Freeze();
            return bmp;
        }
        catch { return null; } // unreadable art just falls back to the placeholder
    }

    void ShowIdle()
    {
        EndRecording();
        _index = -1;
        TitleText.Text = MiniTitle.Text = "Pylon";
        Title = "Pylon";
        FolderBtn.Visibility = Visibility.Collapsed;
        ResumeBanner.Visibility = Visibility.Collapsed;
        TimeText.Text = DurationText.Text = "--:--:--";
        Seek.Value = MiniSeek.Value = 0;
        ClearLoop();
        _chapters = [];
        UpdateMarks();
        _is360 = false;
        _session?.Clear();
        _preview.Open(null);
        KeepAwake(false);
        ApplyLayout();
        UpdateControlButtons();
        Sidebar.RenderPlayback();
    }

    void Refresh()
    {
        SyncSeekPulse();
        MaybeCrossfade();
        if (_hosting) UpdatePartyPill(); // the number of viewers
        UpdateDiscord();
        UpdateScrobble();
        UpdateSkip();
        UpdateMiniLyrics();
        long len = _mp.Length, t = Math.Max(0, _mp.Time);
        if (len > 0)
        {
            CheckRecordingLength(len);
            if (!_mp.IsPlaying) ShowPosition((double)t / len); // while playing, SmoothSeek moves the thumb every frame
        }
        if (_index >= 0)
        {
            TimeText.Text = Fmt(t);
            DurationText.Text = len <= 0 ? "--:--:--" : _showRemaining ? "-" + Fmt(len - t) : Fmt(len);
            MiniTime.Text = len > 0 ? $"{Fmt(t)} / {Fmt(len)}" : Fmt(t);
        }
        PlayBtn.IsChecked = MiniPlay.IsChecked = _mp.IsPlaying;
        UpdateThumbPlay();
        _session?.SetState(_mp.IsPlaying, _index >= 0);
        if (_ticks % 5 == 0 && _index >= 0) _session?.SetTimeline(TimeSpan.FromMilliseconds(t), TimeSpan.FromMilliseconds(len));
        var spectrum = Spectrum.On;
        AudioTap.Volume = VolumeLevel;
        MusicSpectrum.Active = _mp.IsPlaying && spectrum; // music only: video has no visualizer
        MusicSpectrum.Idle = !_mp.IsPlaying && _index >= 0 && spectrum; // paused: keeps breathing
        Scene.Active = _mp.IsPlaying && _isAudio && SceneView.On;
        Scene.Idle = !_mp.IsPlaying && _index >= 0 && _isAudio && SceneView.On;
        SpeedText.Text = $"{_mp.Rate:0.##}×";
        if (++_ticks % 25 == 0 && _mp.IsPlaying) SaveProgress(); // every ~5 s
    }

    static string Fmt(long ms)
    {
        var time = TimeSpan.FromMilliseconds(Math.Max(0, ms));
        return ((long)time.TotalHours).ToString("00") + time.ToString(@"\:mm\:ss");
    }

    // ───────────────────────── actions (buttons, hotkeys, menus) ─────────────────────────

    public async void TogglePlay()
    {
        if (_party != null && _partyHttp != null) { _ = PartySend($"api/toggle?n={Uri.EscapeDataString(PartyName)}"); return; } // the host leads: pause for everyone
        if (RemoteShown) { RemotePane.TogglePlay(); return; }
        if (_index < 0) { if (_queue.Count > 0) PlayAt(0); else OpenFiles(); return; }
        if (RecoverDeferredOutput()) return;
        if (_mp.Media == null && !_mp.OnOwnEngine) { PlayAt(_index, startAt: Math.Max(0, _queueResume)); return; }
        if (_stoppedRequest == _playRequest) { PlayAt(_index, startAt: 0); return; }
        EndCrossfade();
        _duckPaused = false;
        if (_prebuffering) { _prebuffering = false; _prebufferId++; PlayBtn.IsChecked = MiniPlay.IsChecked = false; return; } // paused while it was still filling: stays paused
        if (_softPausing) { _softPausing = false; _ = SoftVolume(0, 1); PlayBtn.IsChecked = MiniPlay.IsChecked = true; return; } // pressed again while fading out
        if (_hosting) PartyPaused(_mp.IsPlaying, _partyFrom ?? PartyName); // a watch party: everyone sees who paused
        var pausing = _mp.IsPlaying;
        if (pausing) SaveProgress();
        if (pausing && SoftFades)
        {
            PlayBtn.IsChecked = MiniPlay.IsChecked = false;
            _softPausing = true;
            var id = _softId + 1;
            await SoftVolume(1, 0);
            if (id != _softId || !_softPausing) return; // played again meanwhile
            _softPausing = false;
            var paused = _mp;
            paused.SetPause(true);
            // back at its level for whatever plays it next, once the output has really stopped: set at once, a few ms of
            // full sound slipped out after the fade (a click)
            await Task.Delay(200);
            if (paused == _mp && id == _softId && !_mp.IsPlaying) ApplyVolume();
            return;
        }
        if (pausing) _mp.SetPause(true);
        else if (_mp.State is VLCState.Ended or VLCState.Stopped) PlayAt(_index, startAt: 0);
        else
        {
            if (SoftFades) { AudioChain.SetVolume(_mp, 0); _ = SoftVolume(0, 1); }
            _mp.SetPause(false);
        }
        PlayBtn.IsChecked = MiniPlay.IsChecked = !_mp.IsPlaying; // optimistic; Refresh() corrects it
    }

    public void Stop()
    {
        ++_prebufferId; _prebuffering = false;
        CancelLyricsWork();
        StreamRelay.Reset();
        _stoppedRequest = ++_playRequest;
        FinishOpening();
        SaveProgress();
        EndCrossfade();
        var player = _mp;
        var pending = _pendingStop;
        _pendingStop = Task.Run(async () => { try { await pending; } catch (Exception) { } player.Stop(); });
        KeepAwake(false);
        Osd(L.T("Stopped"));
        EndRecording();
    }

    void EndRecording()
    {
        if (!_recording) return;
        _recording = false;
        RecordBtn.IsChecked = false;
        Osd(L.F("Saved {0}", Path.GetFileName(_recordFile)), 3);
    }

    public void Next()
    {
        if (RemoteShown) RemotePane.Next();
        else NextInQueue();
    }

    void NextInQueue()
    {
        if (NextIndex(+1) is var n && n >= 0 && n < _queue.Count) PlayQueueAt(n);
        else if (FolderStep(+1)) { }
        else PlayQueueAt(Settings.Str("playback.repeat") == "All" ? 0 : -1);
    }

    public void Previous()
    {
        if (RemoteShown) { RemotePane.Previous(); return; }
        if (_mp.Time > 3000) SeekTo(0); // restart first, previous on a second press
        else if (NextIndex(-1) is var n && n >= 0) PlayQueueAt(n);
        else FolderStep(-1);
    }

    /// <summary>One file alone in the queue: next / previous go through its folder, the way a file opened from Explorer is browsed.</summary>
    bool FolderStep(int dir)
    {
        if (_queue.Count != 1 || _radio != null || InFolder(dir) is not { } file) return false;
        SaveProgress();
        _queue[0] = file;
        BuildShuffle();
        PlayAt(0);
        return true;
    }

    public void NextFrame() => _mp.NextFrame();

    /// <summary>Edit a file's tags; the playing one is stopped for the save and goes on where it was. The library index follows.</summary>
    public void EditTags(string path)
    {
        var current = string.Equals(path, CurrentPath, StringComparison.OrdinalIgnoreCase);
        long at = 0;
        var playing = false;
        if (!DialogWindow.EditTags(this, path,
                release: () => { if (!current) return; at = _mp.Time; playing = _mp.IsPlaying; _mp.Stop(); },
                resume: () => { if (current) PlayAt(_index, startAt: at, autoplay: playing); })) return;
        try
        {
            using var f = TagLib.File.Create(path);
            var m = Library.Data.Meta.GetValueOrDefault(path) ?? new TrackMeta();
            (m.Title, m.Artist, m.Album, m.Genre, m.Art) = (f.Tag.Title, f.Tag.JoinedPerformers, f.Tag.Album, f.Tag.JoinedGenres, null); // the cover is read again
            m.Stamp = File.GetLastWriteTimeUtc(path).Ticks;
            m.DurationMs = (long)f.Properties.Duration.TotalMilliseconds;
            Library.Data.Meta[path] = m;
        }
        catch (Exception e) when (e is IOException or TagLib.UnsupportedFormatException or TagLib.CorruptFileException) { Library.Data.Meta.Remove(path); }
        Library.Touch();
        Sidebar.Render();
    }

    /// <summary>
    /// One frame back. libVLC 3 only steps forward, so: pause, then a precise seek one frame earlier (the decoder runs
    /// from the keyframe before it and shows exactly that frame).
    /// </summary>
    public void PreviousFrame()
    {
        if (_index < 0 || _isAudio) return;
        if (_mp.IsPlaying) _mp.SetPause(true);
        var fps = _mp.Media?.Tracks.FirstOrDefault(t => t.TrackType == TrackType.Video) is { } v && v.Data.Video.FrameRateDen > 0
            ? v.Data.Video.FrameRateNum / (double)v.Data.Video.FrameRateDen : 25;
        _mp.Time = Math.Max(0, _mp.Time - (long)Math.Ceiling(1000 / fps));
    }

    public void Jump(long deltaMs)
    {
        if (!_mp.IsSeekable && _party == null) return;
        SeekTo(SeekBase + deltaMs); // held arrow keys add up instead of starting from a time libVLC hasn't caught up with
        Osd($"{Fmt(_seekTarget)} / {Fmt(_mp.Length)}");
    }

    /// <summary>Skip amounts from Settings → Controls (very short / short / medium / long).</summary>
    public void Skip(int level, int dir) => Jump(dir * (long)(Settings.Num($"controls.skip{level}") * 1000));

    static readonly float[] Rates = [0.25f, 0.5f, 0.75f, 1f, 1.25f, 1.5f, 1.75f, 2f, 3f, 4f];

    public void ChangeRate(int dir)
    {
        var cur = Array.FindIndex(Rates, r => r >= _mp.Rate - 0.01f);
        SetRate(dir == 0 ? 1f : Rates[Math.Clamp((cur < 0 ? 3 : cur) + dir, 0, Rates.Length - 1)]);
    }

    void SetRate(float rate)
    {
        rate = Math.Clamp(rate, 0.25f, 4f);
        _mp.SetRate(rate);
        RememberPlaybackChoices();
        Osd(L.F("Speed {0}×", rate.ToString("0.##")));
    }

    double _volumeMaximum = 125;
    static double ReadMaxVolume() => double.TryParse(Settings.Str("audio.maxvol").TrimEnd('%'), out var m) && double.IsFinite(m) && m is >= 100 and <= 300 ? m : 125;
    double MaxVolume => _volumeMaximum;
    double VolumeLevel => Volume.Value * MaxVolume / 100; // 1 = 100 %
    int VolumePercent => (int)Math.Round(Volume.Value * MaxVolume);

    void ApplyVolume()
    {
        Volume.AutomationMaximum = MaxVolume;
        var fade = _sleepAt is { } at ? Math.Clamp((at - DateTime.Now).TotalSeconds / 10, 0, 1) : 1;
        AudioChain.SetVolume(_mp, VolumeLevel * fade);
        _mp.SetOwnVolume(VolumeLevel * fade, _trackGain);
        UpdateVolumeIcon();
    }

    void UpdateVolumeMaximum()
    {
        var previous = _volumeMaximum;
        _volumeMaximum = ReadMaxVolume();
        Volume.AutomationMaximum = _volumeMaximum;
        Volume.Value = AudioChain.ResizeVolumeSlider(Volume.Value, previous, _volumeMaximum);
        ApplyVolume();
    }

    void SetMute(bool mute)
    {
        _mp.Mute = mute;
        Volume.Muted = mute;
        UpdateVolumeIcon();
        Osd(mute ? L.T("Muted") : L.F("Volume {0}%", VolumePercent));
    }

    public void ToggleMute() => SetMute(!_mp.Mute);

    public void SetVolume(double v)
    {
        Volume.Value = Math.Clamp(v, 0, 1);
        ApplyVolume();
    }

    public void NudgeVolume(int sign)
    {
        Volume.Value = Math.Clamp(Volume.Value + sign * Settings.Num("audio.step") / MaxVolume, 0, 1);
        ApplyVolume();
        if (_mp.Mute) SetMute(false);
        Osd(L.F("Volume {0}%", VolumePercent));
    }

    void UpdateVolumeIcon() => MuteBtn.Tag = MiniMute.Tag = _mp.Mute ? "speaker-x" : Volume.Value <= 0 ? "speaker-none" : Volume.Value < 0.4 ? "speaker-low" : "speaker-high";

    public void CycleAudioTrack()
    {
        var tracks = _mp.AudioTrackDescription.Where(t => t.Id >= 0).ToList();
        if (tracks.Count == 0) return;
        var next = tracks[(tracks.FindIndex(t => t.Id == _mp.AudioTrack) + 1) % tracks.Count];
        ChooseAudioTrack(next.Id);
        Osd(L.F("Audio: {0}", AudioTrackName(next)));
    }

    public void CycleSubtitle()
    {
        var tracks = _mp.SpuDescription.ToList();
        if (tracks.Count == 0) { Osd(L.T("No subtitles")); return; }
        var next = tracks[(tracks.FindIndex(t => t.Id == _mp.Spu) + 1) % tracks.Count];
        ChooseSubtitleTrack(next.Id);
        Osd(L.F("Subtitles: {0}", next.Name));
    }

    public void ShiftAudioDelay(double seconds)
    {
        _fileAudioDelay = Math.Clamp(Math.Round(_fileAudioDelay + seconds, 2), -10, 10);
        _mp.SetAudioDelay((long)(_fileAudioDelay * 1_000_000)); RememberPlaybackChoices();
        Osd(L.F("Audio delay {0} s", _fileAudioDelay.ToString("+0.00;-0.00;0")));
    }
    public void ShiftSubtitleDelay(double seconds)
    {
        _fileSubtitleDelay = Math.Clamp(Math.Round(_fileSubtitleDelay + seconds, 1), -600, 600);
        _mp.SetSpuDelay((long)(_fileSubtitleDelay * 1_000_000)); RememberPlaybackChoices();
        Osd(L.F("Subtitle delay {0} s", _fileSubtitleDelay.ToString("+0.0;-0.0;0")));
    }

    public void CycleAspect() => CycleSetting("video.aspect");
    public void CycleCrop() => CycleSetting("video.crop");
    public void ToggleDeinterlace() => Settings.Set("video.deint", Settings.Str("video.deint") == "On" ? "Off" : "On");

    void CycleSetting(string key)
    {
        var opts = Settings.Find(key)!.Options;
        var next = opts[(Array.IndexOf(opts, Settings.Str(key)) + 1) % opts.Length];
        Settings.Set(key, next);
        Osd($"{L.T(Settings.Find(key)!.Label)}: {L.T(next)}");
    }

    public void ShowPosition() => Osd($"{Fmt(_mp.Time)} / {Fmt(_mp.Length)}", 2);

    public void Snapshot()
    {
        if (_index < 0 || _isAudio) return;
        uint w = 0, h = 0;
        _mp.Size(0, ref w, ref h);
        var div = Settings.Str("video.snapsize") switch { "Half" => 2u, "Quarter" => 4u, _ => 1u };
        var dir = Settings.Str("video.snapdir");
        Directory.CreateDirectory(dir);
        var ext = Settings.Str("video.snapformat").ToLowerInvariant();
        var prefix = Settings.Str("video.snapprefix");
        string file;
        if (Settings.Bool("video.snapseq"))
        {
            var n = 1;
            while (File.Exists(file = Path.Combine(dir, $"{prefix}{n:00000}.{ext}"))) n++;
        }
        else file = Path.Combine(dir, $"{prefix}{DateTime.Now:yyyy-MM-dd-HH'h'mm'm'ss's'}.{ext}");
        var ok = _mp.TakeSnapshot(0, file, w / div, h / div);
        if (!ok) { Osd(L.T("Couldn't take a snapshot"), 2); return; }
        if (Settings.Bool("video.snappreview")) Osd(L.F("Snapshot saved: {0}", Path.GetFileName(file)), 2);
    }

    /// <summary>libVLC 3 has no record API: reopen the item at the same position with a duplicating stream output.</summary>
    public void ToggleRecord()
    {
        if (_index < 0) { RecordBtn.IsChecked = false; return; }
        var t = _mp.Time;
        _recording = !_recording;
        if (_recording)
        {
            var dir = Settings.Str("rec.dir");
            Directory.CreateDirectory(dir);
            var name = string.Concat(Path.GetFileNameWithoutExtension(Library.DisplayName(CurrentPath!)).Split(Path.GetInvalidFileNameChars()));
            _recordFile = Path.Combine(dir, $"recording-{DateTime.Now:yyyy-MM-dd-HH'h'mm'm'ss's'}-{name}.ts");
            _recordSrc = CurrentPath;
            Osd(L.T("Recording…"), 2);
        }
        else Osd(L.F("Saved {0}", Path.GetFileName(_recordFile)), 3);
        RecordBtn.IsChecked = _recording;
        PlayAt(_index, startAt: t, autoplay: true);
    }

    public void Escape()
    {
        if (_openingMedia) Stop();
        else if (_fullscreen) ToggleFullscreen();
        else if (_minimal) ToggleMinimal();
        else if (_mini) ToggleMiniplayer();
        else if (FxPanel.Visibility == Visibility.Visible) { FxPanel.Visibility = Visibility.Collapsed; ApplyLayout(); }
    }

    public void ToggleMinimal() { _minimal = !_minimal; ApplyLayout(); }
    public void ToggleLibrary() => ToggleSidebar();
    public void ToggleQueue() => ToggleSidebar(LibraryPanel.Section.Queue);

    public void FocusSearch()
    {
        if (!Motion.IsShown(Sidebar)) ToggleSidebar();
        Sidebar.OpenSearch();
    }

    public void ShowControlsNow() { if (_fullscreen) ShowControls(); }

    public void ToggleEffects()
    {
        if (Motion.IsShown(FxPanel)) HideEffects();
        else ShowEffects(video: !_isAudio && _index >= 0);
    }

    void HideEffects()
    {
        Motion.Out(FxPanel, () => { Motion.Set(FxHost, WidthProperty, 0); FxPanel.Visibility = Visibility.Collapsed; ApplyLayout(); }, dx: 24, spring: Spring.Smooth, animate: Motion.ByPointer);
    }

    void PanelHost_SizeChanged(object sender, SizeChangedEventArgs e) => ApplyStageMargin();

    void ShowEffects(bool video)
    {
        if (_fullscreen) ToggleFullscreen();
        if (_mini) ToggleMiniplayer();
        _minimal = false;
        FxPanel.ShowTab(video);
        Motion.Set(FxHost, WidthProperty, FxPanel.Width);
        Motion.In(FxPanel, dx: 24, spring: Spring.Smooth, animate: Motion.ByPointer);
        ApplyLayout();
    }

    public void OpenSettings() => OpenSettings(null);

    public void OpenSettings(string? category)
    {
        if (_settings is { IsLoaded: true }) { if (category != null) _settings.Show(category); _settings.Activate(); return; }
        _settings = new SettingsWindow(this, category);
        _settings.Show();
    }

    /// <summary>Texts are resolved when windows are built, so a new language needs a fresh start.</summary>
    void AskRestart()
    {
        Settings.Save();
        var lang = Settings.Str("general.language");
        var ru = lang == "Русский" || (lang == "System" && System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "ru");
        var text = ru ? "Перезапустить Pylon, чтобы сменить язык?" : "Restart Pylon to change the language?";
        if (MessageBox.Show(_settings is { IsLoaded: true } ? _settings : this, text, "Pylon", MessageBoxButton.YesNo) == MessageBoxResult.Yes) Restart();
    }

    public void Restart()
    {
        SingleInstance.Release();
        Process.Start(new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = false });
        Quit();
    }

    // ───────── background: closing hides, files open at once ─────────

    bool _quitting, _checked;

    // isolated test copies (PYLON_DATA, profiling) exit on close unless PYLON_BACKGROUND asks for this mode
    bool KeepInBackground => Settings.Bool("general.background") && !_quitting && !SnapMode
                             && (Environment.GetEnvironmentVariable("PYLON_BACKGROUND") != null || Environment.GetEnvironmentVariable("PYLON_DATA") == null && !Perf.Enabled);

    /// <summary>Really exits (tray menu, restart, update, Windows signing out).</summary>
    public void Quit()
    {
        _quitting = true;
        Close();
    }

    /// <summary>The window goes away but the process stays: WPF and libVLC loaded, the next file shows in ~0.2 s.</summary>
    void GoBackground()
    {
        if (_fullscreen) ToggleFullscreen();
        Hide();
        ShowInTaskbar = true;
        if (Left <= -30000) RestoreSavedBounds(); // drawn off-screen at autostart: back to where the user keeps it
        ClearQueue();
        ApplyTray();
        Dispatcher.BeginInvoke(() =>
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            SetProcessWorkingSetSize(Process.GetCurrentProcess().Handle, -1, -1); // to the standby list: back in ms, not from disk
        }, DispatcherPriority.ApplicationIdle);
    }

    /// <summary>A file came in or Pylon was started again: the window from the background (or from the tray, or minimized).</summary>
    public void Reveal()
    {
        ShowFromTray();
        if (!_checked && Settings.Bool("app.onboarded")) StartupChecks();
        else if (Updater.DueForCheck()) CheckForUpdates(manual: false); // a process that lives for days still updates
        ApplyTray();
    }

    void StartupChecks()
    {
        _checked = true;
        ShowWhatsNewIfUpdated();
        AskFileTypesOnce();
        StartUpdateChecks();
        YtDlp.UpdateIfDue();
    }

    void StartUpdateChecks()
    {
        if (_updateTimer != null) return;
        if (Settings.Bool("general.updates")) Dispatcher.InvokeAsync(async () => { await Task.Delay(5000); CheckForUpdates(manual: false); }, DispatcherPriority.ApplicationIdle);
        _updateTimer = new DispatcherTimer(TimeSpan.FromMinutes(5), DispatcherPriority.Background, (_, _) => { if (Updater.DueForCheck()) CheckForUpdates(manual: false); }, Dispatcher);
    }

    [DllImport("kernel32.dll")] static extern bool SetProcessWorkingSetSize(IntPtr process, nint min, nint max);

    bool _updating;
    DispatcherTimer? _updateTimer;

    /// <summary>Asks GitHub for a newer release. Silent on errors / no update unless the user asked.</summary>
    public async void CheckForUpdates(bool manual, Window? owner = null)
    {
        if (UpdateToast.Active) { if (manual) UpdateToast.Reveal(); return; }
        if (_updating) return; // set before the check: two calls during it gave two cards
        _updating = true;
        owner ??= this;
        try
        {
            if (!manual && !await Updater.WaitForAutomaticOfferAsync(owner)) return;
            Updater.Release? r;
            try
            {
                r = await Updater.CheckAsync();
                if (!manual && !await Updater.WaitForAutomaticOfferAsync(owner)) return;
                Updater.MarkChecked();
            }
            catch (Exception e) when (e is System.Net.Http.HttpRequestException or TaskCanceledException or System.Text.Json.JsonException or KeyNotFoundException)
            {
                if (manual) UpdateToast.ShowInfo(this, L.T("Couldn't check for updates. Check your internet connection."), "");
                return;
            }
            catch (Exception) when (!manual) { return; }
            if (r == null)
            {
                if (manual) UpdateToast.ShowInfo(this, L.T("You're up to date"), $"Pylon {Updater.Current.ToString(3)}");
                return;
            }
            if (!manual && UpdateToast.Muted(r)) return;
            var inPlace = Updater.IsInstalled && r.SetupUrl != null;
            var notes = await Updater.MissedAsync(r);
            var ahead = !manual && inPlace && Updater.CanStage && Settings.Str("general.updatemode") != "Notify only";
            UpdateToast.Offer(this, r, notes, inPlace, ahead, manual ? () => false : () => UpdateBlocked, () =>
            {
                SaveProgress();
                SingleInstance.Release();
                Quit(); // the updater applies the new version and starts it
            });
        }
        finally { _updating = false; }
    }

    bool UpdateBlocked => _recording || _fullscreen || _mini || OwnedWindows.OfType<Window>().Any(w => w.IsVisible && w.Title != "LibVLCSharp.WPF");

    /// <summary>Once, after installing (or updating to) this version: offer to make Pylon the default player, icons shown.</summary>
    async void AskFileTypesOnce()
    {
        if (Settings.Bool("app.assocasked") || !Updater.IsVelopackInstall || SnapMode) return;
        Settings.Set("app.assocasked", true);
        await Task.Delay(1500);
        while (OwnedWindows.Count > 0) await Task.Delay(500); // after "What's new" and the like
        DialogWindow.FileTypes(this);
    }

    /// <summary>First start after an update: show what this version brought (the release notes on GitHub).</summary>
    void ShowWhatsNewIfUpdated()
    {
        var current = Updater.Current;
        var last = Settings.Str("app.lastversion");
        Settings.Set("app.lastversion", current.ToString(3));
        Settings.Save(); // at once: the note shows on the first start after an update and never again
        // moved over from the Inno installer (the bridge installs silently, so "first run" isn't flagged): drop the old copy
        if (Updater.IsVelopackInstall && ShellRegistration.HasInnoInstall) _ = Task.Run(ShellRegistration.RemoveInnoInstall);
    }

    public void ShowAbout() => DialogWindow.About(this, Vlc.Version);

    // ───────────────────────── live settings ─────────────────────────

    void OnSettingChanged(string key)
    {
        // something only libVLC has was just asked for: over to it, in place
        if (_mp?.OnOwnEngine == true && CurrentPath is { } own && !OwnEngineFits(own)) PlayAt(_index, startAt: Math.Max(0, _mp.Time), autoplay: _mp.IsPlaying);
        switch (key)
        {
            case "*":
                ThemeManager.Apply(Settings.Str("general.theme"), Settings.Str("general.accent")); UpdateVolumeMaximum(); ApplyVideoSettings(); ApplyAudioSettings(); UpdateControlButtons();
                ApplyCorners(); Topmost = Settings.Bool("ui.ontop") || _mini; ApplyTray(); ApplyPriority(); ShellRegistration.Autostart(Settings.Bool("general.background"));
                _hideTimer.Interval = TimeSpan.FromSeconds(Math.Max(0.5, Settings.Num("ui.hideafter"))); Scene.Restyle(); Scene.Opacity = SceneView.Brightness; EnsureOwnEngine();
                PowerEffectsChanged();
                break;
            case "general.language": AskRestart(); break;
            case "general.theme" or "general.accent": ThemeManager.Apply(Settings.Str("general.theme"), Settings.Str("general.accent")); break;
            case "ui.corners": ApplyCorners(); break;
            case "general.log" or "general.logfile" or "general.loglevel" or "general.minor" or "general.logformat": HookLog(); break;
            case "ui.ontop": Topmost = Settings.Bool("ui.ontop") || _mini; break;
            case "ui.lite": ApplyLayout(); LyricsPane.Reblur(); break;
            case "lyrics.style":
                // the font row shows this style's own font
                var styleFont = Settings.Str("lyrics.font." + Settings.Str("lyrics.style")) is { Length: > 0 } sf ? sf : "Default";
                if (Settings.Str("lyrics.font") != styleFont) Settings.Set("lyrics.font", styleFont);
                break; // the lyrics views rebuild themselves
            case "lyrics.font":
                var fontKey = "lyrics.font." + Settings.Str("lyrics.style");
                if (Settings.Str(fontKey) != Settings.Str("lyrics.font")) Settings.Set(fontKey, Settings.Str("lyrics.font"));
                break;
            case "ui.scene" or "ui.scenefps" or "ui.scenegain" or "ui.scenecolors" or "ui.scenepalette": Scene.Restyle(); break;
            case "ui.sceneopacity": Scene.Opacity = SceneView.Brightness; break;
            case "ui.decorations" or "library.enabled" or "ui.cover" or "ui.spectrum" or "ui.spectrumstyle" or "ui.videobg" or "ui.musicbg" or "remote.auto" or "ui.livebg" or "ui.lyrics" or "ui.fscontrols" or "ui.fsopacity": ApplyLayout(); break;
            case "playback.ownengine": EnsureOwnEngine(); break;
            case "ui.titlefile": if (_index >= 0) TitleText.Text = Settings.Bool(key) ? _title : "Pylon"; break;
            case "playback.speed": SetRate((float)Settings.Num(key)); break;
            case "playback.shuffle": BuildShuffle(); UpdateControlButtons(); break;
            case "playback.repeat" or "controls.skipbtn": UpdateControlButtons(); break;
            case "playback.thumbs": OpenSeekPreview(); break;
            case "audio.eqpreset": Effects.ApplyPreset(Settings.Str(key)); ApplyEqualizer(edited: true); break;
            case "audio.eq": ApplyEqualizer(edited: true); break;
            case "audio.maxvol": UpdateVolumeMaximum(); break;
            case "audio.device": if (!_recoveringOutput) ReloadEngine(); break;
            case "audio.delay": _fileAudioDelay = Settings.Num(key); ApplyAudioSettings(); RememberPlaybackChoices(); break;
            case "audio.speakers": ApplyAudioSettings(); break;
            case "subs.delay": _fileSubtitleDelay = Settings.Num(key); _mp.SetSpuDelay((long)(_fileSubtitleDelay * 1_000_000)); RememberPlaybackChoices(); break;
            case "ui.autoeconomy": PowerEffectsChanged(); break;
            case "net.preset": ApplyNetworkPreset(); break;
            case "net.file" or "net.disc" or "net.stream" or "net.live": if (!_netPresetApplying) Settings.Set("net.preset", "Custom"); break;
            case "perf.realtime" or "perf.priority": ApplyPriority(); break;
            case "rec.cast": StartCastDiscovery(); break;
            case "ui.tray": ApplyTray(); break;
            case "general.background": ShellRegistration.Autostart(Settings.Bool(key)); break;
            case "ui.hideafter": _hideTimer.Interval = TimeSpan.FromSeconds(Math.Max(0.5, Settings.Num(key))); break;
        }
        if (key.StartsWith("fx.eq.")) ApplyEqualizer(edited: true);
        if (key.StartsWith("fxv.") || key.StartsWith("video.")) ApplyVideoSettings();
        if (key.StartsWith("ui.btn.")) UpdateControlButtons();
        if (key.StartsWith("hotkey.") || key.StartsWith("ghotkey.") || key == "*") Hotkeys.RegisterGlobal(this);
        if (key.StartsWith("hotkey.") || key is "controls.defaults" or "*") ApplyKeyTips();
        if (key == "library.enabled") UpdateControlButtons();
        if (key is "video.deint" or "audio.speakers" && Settings.Str(key) == "Automatic") { _engineTimer.Stop(); _engineTimer.Start(); }
        if (IsAudioFxKey(key)) { _fxTimer.Stop(); _fxTimer.Start(); } // live, no engine restart (debounced for slider drags)
        else if (Settings.IsEngineKey(key)) { _engineTimer.Stop(); _engineTimer.Start(); } // debounce slider drags
    }

    void ApplyVideoSettings()
    {
        if (_index < 0 || _isAudio) return;
        var adjust = new[] { ("fxv.hue", VideoAdjustOption.Hue), ("fxv.brightness", VideoAdjustOption.Brightness), ("fxv.contrast", VideoAdjustOption.Contrast), ("fxv.saturation", VideoAdjustOption.Saturation), ("fxv.gamma", VideoAdjustOption.Gamma) };
        var custom = adjust.Any(a => Math.Abs(Settings.Num(a.Item1) - double.Parse(Settings.Find(a.Item1)!.Default, System.Globalization.CultureInfo.InvariantCulture)) > 0.001);
        _mp.SetAdjustInt(VideoAdjustOption.Enable, custom ? 1 : 0);
        if (custom) foreach (var (key, opt) in adjust) _mp.SetAdjustFloat(opt, (float)Settings.Num(key));

        _mp.AspectRatio = Settings.Str("video.aspect") is var ar && ar != "Automatic" ? ar : null;
        uint w = 0, h = 0;
        _mp.Size(0, ref w, ref h);
        int t = Settings.Int("fxv.crop.t"), b = Settings.Int("fxv.crop.b"), l = Settings.Int("fxv.crop.l"), r = Settings.Int("fxv.crop.r");
        if (t + b + l + r > 0 && w > l + r && h > t + b) _mp.CropGeometry = $"{w - l - r}x{h - t - b}+{l}+{t}";
        else _mp.CropGeometry = Settings.Str("video.crop") is var crop && crop != "None" ? crop : null;

        ApplyVideoZoom();
        var mode = Settings.Str("video.deintmode") switch { "Automatic" => "blend", "Yadif (2x)" => "yadif2x", var m => m.ToLowerInvariant() };
        switch (Settings.Str("video.deint"))
        {
            case "On": _mp.SetDeinterlace(mode); break;
            case "Off": _mp.SetDeinterlace(null); break;
        }
        FitVideo(); // aspect / crop changes reshape the box
    }

    void ApplyAudioSettings()
    {
        var channel = Settings.Str("audio.speakers") switch
        {
            "Stereo" => AudioOutputChannel.Stereo, "Reverse stereo" => AudioOutputChannel.RStereo, "Left" => AudioOutputChannel.Left,
            "Right" => AudioOutputChannel.Right, "Dolby Surround" => AudioOutputChannel.Dolbys, _ => (AudioOutputChannel?)null,
        };
        if (channel is { } c) _mp.SetChannel(c);
        _mp.SetAudioDelay((long)(_fileAudioDelay * 1_000_000));
        _mp.SetSpuDelay((long)(_fileSubtitleDelay * 1_000_000));
        ApplyEqualizer();
    }

    /// <summary>
    /// Live equalizer through libVLC's API, unless other effects are on: that API would replace the whole filter chain
    /// with just the equalizer, so then the chain is rebuilt with the engine instead (debounced restart, resumes in place).
    /// </summary>
    /// <summary>Audio effects and the equalizer go through AudioChain.ApplyLive: no engine restart, no gap.</summary>
    static bool IsAudioFxKey(string key) =>
        key.StartsWith("fx.comp.") || key.StartsWith("fx.spat.") || key.StartsWith("fx.eq.")
        || key is "audio.eq" or "audio.eqpreset" or "audio.normalize" or "audio.normlevel" or "audio.night" or "audio.compressor"
            or "audio.spatial" or "audio.spatialmode" or "audio.pitch" or "audio.chorus" or "audio.karaoke" or "audio.eq2pass";

    void ApplyEqualizer(bool edited = false)
    {
        if (edited) { _fxTimer.Stop(); _fxTimer.Start(); }
        else ApplyFx();
    }

    void ApplyFx()
    {
        if (!AudioChain.ApplyLive(_mp)) { _engineTimer.Stop(); _engineTimer.Start(); return; } // libvlccore unreachable: restart instead
        if (_tail != null) AudioChain.ApplyLive(_tail); // a song fading out sounds the same
    }

    void ApplyNetworkPreset()
    {
        var v = Settings.Str("net.preset") switch
        {
            "Low latency" => new[] { 100, 300, 300, 100 },
            "Smooth" => [1000, 1000, 3000, 1000],
            "Normal" => [300, 300, 1000, 300],
            _ => null,
        };
        if (v == null) return;
        _netPresetApplying = true;
        Settings.Set("net.file", v[0]); Settings.Set("net.disc", v[1]); Settings.Set("net.stream", v[2]); Settings.Set("net.live", v[3]);
        _netPresetApplying = false;
    }

    static void ApplyPriority()
    {
        var p = Process.GetCurrentProcess();
        p.PriorityClass = Settings.Bool("perf.realtime") ? ProcessPriorityClass.High : Settings.Str("perf.priority") switch
        {
            "Below normal" => ProcessPriorityClass.BelowNormal, "Above normal" => ProcessPriorityClass.AboveNormal, "High" => ProcessPriorityClass.High, _ => ProcessPriorityClass.Normal,
        };
    }

    /// <summary>"Resize window to fit video": Never / On first video / Always.</summary>
    bool _fittedOnce;
    void FitToVideo()
    {
        var mode = Settings.Str("ui.fit");
        if (mode == "Never" || (mode == "On first video" && _fittedOnce) || _fullscreen || _mini || WindowState != WindowState.Normal) return;
        uint w = 0, h = 0;
        if (!_mp.Size(0, ref w, ref h) || w == 0 || h == 0) return;
        _fittedOnce = true;
        var work = SystemParameters.WorkArea;
        var dpi = VisualTreeHelper.GetDpi(this).DpiScaleX;
        double vw = Math.Min(w / dpi, work.Width * 0.9), vh = vw * h / w;
        if (vh > work.Height * 0.85) { vh = work.Height * 0.85; vw = vh * w / h; }
        var chromeW = ActualWidth - Stage.ActualWidth;
        var chromeH = ActualHeight - Stage.ActualHeight;
        Width = Math.Max(MinWidth, vw + chromeW);
        Height = Math.Max(MinHeight, vh + chromeH);
    }

    // ───────────────────────── layout / chrome ─────────────────────────

    bool _coverInside;

    void ApplyCoverInside()
    {
        var hide = _coverInside && !_mini;
        Scene.ArtStays = _mini;
        ArtImage.Opacity = ArtPlaceholder.Opacity = hide ? 0 : 1;
        if (hide) ArtFrame.Background = Brushes.Transparent;
        else ArtFrame.SetResourceReference(Border.BackgroundProperty, "BgB1");
    }

    void ApplyLayout()
    {
        var hasMedia = _index >= 0;
        bool video = hasMedia && !_isAudio;
        var remote = RemoteShown;
        IdleView.Visibility = hasMedia || remote ? Visibility.Collapsed : Visibility.Visible;
        RemotePane.Visibility = remote ? Visibility.Visible : Visibility.Collapsed;
        WatchOtherPlayers();
        MusicView.Visibility = hasMedia && _isAudio && !remote ? Visibility.Visible : Visibility.Collapsed;
        ArtFrame.Visibility = Settings.Bool("ui.cover") ? Visibility.Visible : Visibility.Hidden;
        ApplyCoverInside();
        MusicCaption.Visibility = _mini ? Visibility.Collapsed : Visibility.Visible;
        var spectrum = Spectrum.On;
        MusicSpectrum.Visibility = spectrum && !_mini ? Visibility.Visible : Visibility.Collapsed;
        MusicLayout.Margin = _mini ? new Thickness(16) : new Thickness(40, 72, 40, spectrum ? 92 : 24); // the bars get their own strip under the caption
        Video.Visibility = video && !remote ? Visibility.Visible : Visibility.Collapsed; // the video's own window would cover the remote
        ControlsBar.BorderThickness = new Thickness(0, _isAudio && hasMedia ? 1 : 0, 0, 0);

        bool chromeless = _fullscreen || _minimal || _mini || !Settings.Bool("ui.decorations");
        TopBar.Visibility = chromeless ? Visibility.Collapsed : Visibility.Visible;
        WindowChrome.GetWindowChrome(this).CaptionHeight = chromeless ? 0 : 40;
        IdleHint.Visibility = _mini ? Visibility.Collapsed : Visibility.Visible;
        IdleLogo.Width = IdleLogo.Height = _mini ? 64 : 96;
        Root.RowDefinitions[0].Height = new GridLength(chromeless ? 0 : 40);
        if (_fullscreen || _minimal || _mini || !Settings.Bool("library.enabled")) Sidebar.Visibility = Visibility.Collapsed;
        if (_fullscreen || _minimal || _mini) FxPanel.Visibility = Visibility.Collapsed;
        if (Sidebar.Visibility != Visibility.Visible) Motion.Set(SidebarHost, WidthProperty, 0);
        if (FxPanel.Visibility != Visibility.Visible) Motion.Set(FxHost, WidthProperty, 0);
        SidebarBtn.Visibility = Settings.Bool("library.enabled") ? Visibility.Visible : Visibility.Collapsed;
        var sidebar = Sidebar.Visibility == Visibility.Visible;
        var fx = FxPanel.Visibility == Visibility.Visible;
        ApplyStageMargin();

        // Fullscreen video: controls float over the picture inside the VideoView overlay window.
        bool floating = _fullscreen && video && Settings.Bool("ui.fscontrols");
        if (floating && ControlsBar.Parent == Root)
        {
            Root.Children.Remove(ControlsBar);
            OverlayControlsHost.Content = ControlsBar;
            ShowControls();
        }
        else if (!floating && ControlsBar.Parent != Root)
        {
            OverlayControlsHost.Content = null;
            Root.Children.Add(ControlsBar);
            Motion.In(OverlayControlsHost, animate: false); // also cancels a running fade-out
            Overlay.Cursor = null;
            _hideTimer.Stop();
        }
        ControlsBar.Opacity = floating ? Settings.Num("ui.fsopacity") / 100 : 1;
        var hideBar = (_minimal && !_fullscreen) || _mini || (_fullscreen && !Settings.Bool("ui.fscontrols")) || remote; // the remote has its own buttons
        ControlsBar.Visibility = hideBar ? Visibility.Collapsed : Visibility.Visible;
        MiniBar.Visibility = _mini ? Visibility.Visible : Visibility.Collapsed;
        UpdateAmbient();
        ApplyLyricsLayout();
        UpdateCornerMask();
        SyncPanelButtons();
    }

    void SyncPanelButtons()
    {
        SidebarBtn.IsChecked = Motion.IsShown(Sidebar);
        ListBtn.IsChecked = Motion.IsShown(Sidebar) && Sidebar.Current == LibraryPanel.Section.Queue;
    }

    bool _remoteForced, _remoteDismissed;

    /// <summary>
    /// The stage is the remote for another app: opened by hand (⋯ → Control Another Player, right-click, Settings), or on
    /// its own while Pylon plays nothing and another app does.
    /// </summary>
    bool RemoteShown => !_mini && (_remoteForced || _index < 0 && !_remoteDismissed && Settings.Bool("remote.auto") && RemotePane.HasSession);

    /// <summary>Other players are looked for only while the remote may show and the window is awake.</summary>
    void WatchOtherPlayers()
    {
        RemotePane.Watching = !Motion.Asleep && (_remoteForced || _index < 0 && Settings.Bool("remote.auto"));
        if (_index >= 0 && !_remoteForced && !Motion.Asleep) RemotePane.Unsolo();
    }

    /// <summary>The remote by hand. Pylon's own playback pauses meanwhile: the remote takes its place on the stage.</summary>
    public void OpenOtherPlayer()
    {
        if (_mini) ToggleMiniplayer();
        if (_index >= 0 && _mp.IsPlaying) { _mp.SetPause(true); SaveProgress(); }
        _remoteForced = true;
        _remoteDismissed = false;
        ApplyLayout();
    }

    void CloseOtherPlayer()
    {
        _remoteForced = false;
        _remoteDismissed = true; // closed: it doesn't come back on its own until opened again (or the next start)
        ApplyLayout();
    }

    // ───────── seek bar that glides instead of stepping 5 times a second ─────────

    double _shownMs = -1;
    long _lastFrame;

    void ShowPosition(double v)
    {
        v = Math.Clamp(v, 0, 1);
        // a new value redraws the bar's whole waveform: only when the thumb moves by half a pixel (a 2 h film moves one in 7 s)
        static bool Moves(SeekBar bar, double v) => !bar.IsDragging && (bar.ActualWidth <= 0 || Math.Abs(bar.Value - v) * bar.ActualWidth >= 0.5 || v is 0 or 1);
        if (Moves(Seek, v)) Seek.Value = v;
        if (Moves(MiniSeek, v)) MiniSeek.Value = v;
    }

    /// <summary>
    /// Every frame the thumb advances on its own clock and is eased toward libVLC's reported time, so it never steps
    /// or jumps back by a few pixels; real jumps (seeking, a new track) are taken as they are.
    /// </summary>
    readonly DispatcherTimer _seekPulse;
    void SyncSeekPulse()
    {
        var run = !Motion.Asleep && _index >= 0 && _mp.IsPlaying;
        // hidden or in the tray nothing shows the times: the clock work (scrobbling, Discord, the end of a track) needs only 1 s
        var tick = TimeSpan.FromMilliseconds(Motion.Asleep ? 1000 : 200);
        if (_tick.Interval != tick) _tick.Interval = tick;
        if (_seekPulse.IsEnabled == run) return;
        _seekPulse.IsEnabled = run;
        _lastFrame = 0;
    }

    void SmoothSeek(object? sender, EventArgs e)
    {
        if (Motion.Asleep) { _lastFrame = 0; return; }
        var now = Stopwatch.GetTimestamp();
        var dt = _lastFrame == 0 ? 0 : Math.Min(0.1, (now - _lastFrame) / (double)Stopwatch.Frequency);
        _lastFrame = now;
        long len = _mp.Length;
        if (_index < 0 || len <= 0 || !_mp.IsPlaying) { _shownMs = -1; return; }
        var target = PlaybackClock() * 1000;
        if (_shownMs < 0 || Math.Abs(target - _shownMs) > 700) _shownMs = target;
        else _shownMs = Math.Max(_shownMs, _shownMs + dt * 1000 * _mp.Rate + (target - _shownMs) * 0.1); // never backwards
        ShowPosition(_shownMs / len);
        if (_mini) PaintMiniWords();
    }

    // ───────── around the video: blurred frames instead of black bars ─────────

    DispatcherTimer? _ambientTimer;
    int _ambientSlot;
    bool _ambientBusy;

    /// <summary>The video sits in a box of its own shape over a backdrop ("Blurred frame" or "Theme color"), not on black.</summary>
    bool VideoBoxed => Settings.Str("ui.videobg") != "Black" && Video.Visibility == Visibility.Visible && !_isAudio && !_fullscreen && !_mini;
    bool AmbientOn => VideoBoxed && Settings.Str("ui.videobg") == "Blurred frame";

    void UpdateAmbient()
    {
        var on = AmbientOn;
        VideoBackdrop.Visibility = VideoBoxed ? Visibility.Visible : Visibility.Collapsed;
        Ambient.Visibility = on ? Visibility.Visible : Visibility.Collapsed; // "Theme color": just the stage color around it
        Ambient.Live = on && Settings.Bool("ui.livebg") && !Motion.Lite;
        ApplyMusicBg();
        FitVideo();
        _ambientTimer ??= new DispatcherTimer(TimeSpan.FromSeconds(2), DispatcherPriority.Background, (_, _) => { if (AmbientOn && !Motion.Asleep && _mp.IsPlaying) GrabAmbient(); }, Dispatcher);
        _ambientTimer.IsEnabled = on;
    }

    /// <summary>With a backdrop the video box takes the picture's own shape, so the blur shows around it.</summary>
    void FitVideo()
    {
        uint w = 0, h = 0;
        if (!VideoBoxed || !_mp.Size(0, ref w, ref h) || w == 0 || h == 0 || Stage.ActualWidth <= 0 || Stage.ActualHeight <= 0)
        {
            Video.Width = Video.Height = double.NaN;
            ApplyVideoZoom();
            return;
        }
        static double? Ratio(string s) => s.Split(':') is [var a, var b] && double.TryParse(a, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var x)
            && double.TryParse(b, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var y) && y > 0 ? x / y : null;
        var sar = _mp.Media?.Tracks.FirstOrDefault(t => t.TrackType == TrackType.Video).Data.Video is { SarNum: > 0, SarDen: > 0 } v ? (double)v.SarNum / v.SarDen : 1;
        var aspect = Ratio(Settings.Str("video.aspect")) ?? Ratio(Settings.Str("video.crop")) ?? w * sar / h;
        double sw = Stage.ActualWidth, sh = Stage.ActualHeight;
        if (sw / sh > aspect) { Video.Height = sh; Video.Width = Math.Round(sh * aspect); }
        else { Video.Width = sw; Video.Height = Math.Round(sw / aspect); }
        ApplyVideoZoom();
    }

    /// <summary>Behind the music: the blurred cover, the theme's stage color, or the cover's main color (toned toward it).</summary>
    void ApplyMusicBg()
    {
        var mode = Settings.Str("ui.musicbg");
        var blurred = mode is not ("Theme color" or "Cover color");
        ArtBackdrop.Visibility = blurred ? Visibility.Visible : Visibility.Collapsed;
        ArtBackdrop.Live = blurred && MusicView.Visibility == Visibility.Visible && Settings.Bool("ui.livebg") && !Motion.Lite;
        if (mode == "Cover color" && ArtImage.Source != null && MusicView.TryFindResource("StageBg") is SolidColorBrush stage)
        {
            var c = Scene.Main;
            var tone = new SolidColorBrush(Color.FromRgb((byte)(c.R + (stage.Color.R - c.R) * 0.4), (byte)(c.G + (stage.Color.G - c.G) * 0.4), (byte)(c.B + (stage.Color.B - c.B) * 0.4)));
            tone.Freeze();
            MusicBg.Fill = tone;
        }
        else MusicBg.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, "StageBg");
    }

    void Video_SizeChanged(object sender, SizeChangedEventArgs e) { UpdateCornerMask(); ApplyVideoZoom(); }
    void Stage_SizeChanged(object sender, SizeChangedEventArgs e) => FitVideo();

    byte[]? _ambientLast;

    /// <summary>
    /// Whether a snapshot looks like the last one shown (on average under 3 % apart, over every 4th pixel): then the
    /// backdrop isn't cross-faded to it, since every fade redraws the whole window for over a second.
    /// </summary>
    bool SameScene(BitmapSource bmp)
    {
        var bgra = new FormatConvertedBitmap(bmp, PixelFormats.Bgra32, null, 0);
        var px = new byte[bgra.PixelWidth * bgra.PixelHeight * 4];
        bgra.CopyPixels(px, bgra.PixelWidth * 4, 0);
        var last = _ambientLast;
        if (last == null || last.Length != px.Length) { _ambientLast = px; return false; }
        long diff = 0, n = 0;
        for (var i = 0; i < px.Length; i += 16, n += 3) diff += Math.Abs(px[i] - last[i]) + Math.Abs(px[i + 1] - last[i + 1]) + Math.Abs(px[i + 2] - last[i + 2]);
        if (n > 0 && diff < n * 8) return true;
        _ambientLast = px;
        return false;
    }

    /// <summary>A tiny snapshot of the current frame becomes the blurred backdrop (taken off the UI thread).</summary>
    async void GrabAmbient()
    {
        if (_ambientBusy) return;
        _ambientBusy = true;
        var file = Path.Combine(Path.GetTempPath(), $"pylon-ambient-{_ambientSlot ^= 1}.png");
        var mp = _mp;
        var frame = await Task.Run(() =>
        {
            try
            {
                File.Delete(file);
                if (!mp.TakeSnapshot(0, file, 160, 0)) return null;
                for (var i = 0; i < 40 && !File.Exists(file); i++) Thread.Sleep(25);
                var bmp = new BitmapImage();
                bmp.BeginInit();
                bmp.StreamSource = new MemoryStream(File.ReadAllBytes(file));
                bmp.CacheOption = BitmapCacheOption.OnLoad;
                bmp.EndInit();
                bmp.Freeze();
                return SameScene(bmp) ? null : bmp;
            }
            catch (Exception e) when (e is IOException or NotSupportedException or ObjectDisposedException or UnauthorizedAccessException) { return null; }
        });
        _ambientBusy = false;
        if (frame != null && AmbientOn) Ambient.SetImage(frame);
    }

    int _sidebarTransition;
    bool _sidebarMeasured;
    async void ToggleSidebar(LibraryPanel.Section? section = null)
    {
        if (!Settings.Bool("library.enabled")) return;
        var transition = ++_sidebarTransition;
        var show = !Motion.IsShown(Sidebar) || (section != null && Sidebar.Current != section);
        if (show && (_fullscreen || _minimal || _mini)) { _minimal = false; if (_fullscreen) ToggleFullscreen(); if (_mini) ToggleMiniplayer(); }
        if (show && section != null) Sidebar.Show(section.Value);
        if (show) Motion.In(Sidebar, dx: -24, spring: Spring.Smooth, animate: Motion.ByPointer);
        SidebarBtn.IsChecked = show;
        ListBtn.IsChecked = show && Sidebar.Current == LibraryPanel.Section.Queue;
        if (show)
        {
            if (!_sidebarMeasured && Motion.ByPointer && Motion.Enabled)
            {
                await Dispatcher.InvokeAsync(() => Sidebar.UpdateLayout(), DispatcherPriority.Loaded);
                _sidebarMeasured = true;
                if (transition != _sidebarTransition) return;
            }
            var left = StageLeft();
            Motion.Set(SidebarHost, WidthProperty, Sidebar.Width); ApplyLayout();
            if (Video.Visibility != Visibility.Visible) { Motion.Slide(Stage, left - StageLeft()); SquareStageWhileSliding(); }
        }
        else
        {
            Motion.Out(Sidebar, () =>
            {
                var left = StageLeft();
                Motion.Set(SidebarHost, WidthProperty, 0); Sidebar.Visibility = Visibility.Collapsed; ApplyLayout();
                if (Video.Visibility != Visibility.Visible) { Motion.Slide(Stage, left - StageLeft()); SquareStageWhileSliding(); }
            }, dx: -24, spring: Spring.Smooth, animate: Motion.ByPointer);
        }
    }

    DispatcherTimer? _squareTimer;

    void SquareStageWhileSliding()
    {
        _squareTimer ??= new DispatcherTimer(TimeSpan.FromMilliseconds(500), DispatcherPriority.Normal, (_, _) => { _squareTimer!.Stop(); IdleView.CornerRadius = new CornerRadius(_radius); }, Dispatcher);
        IdleView.CornerRadius = new CornerRadius(0, _radius, _radius, 0);
        _squareTimer.Stop();
        _squareTimer.Start();
    }

    double StageLeft() => Stage.Margin.Left + (double.IsNaN(SidebarHost.Width) ? 0 : SidebarHost.Width);

    /// <summary>
    /// Video sits in a rounded 10px frame; music artwork bleeds to the window edges (per mockup). The 10px gap shrinks as a
    /// side panel's column grows, so opening one glides instead of jumping by 10px.
    /// </summary>
    void ApplyStageMargin()
    {
        var hasMedia = _index >= 0;
        double Edge(Border host) => Math.Max(0, 10 - (double.IsNaN(host.Width) ? 0 : host.Width));
        Stage.Margin = _fullscreen || _mini || (hasMedia && _isAudio && !_minimal) ? new Thickness(0)
            : _minimal ? new Thickness(10) : new Thickness(Edge(SidebarHost), 1, Edge(FxHost), 0);
    }

    double _radius = 10;

    /// <summary>"Corner rounding": the stage, cover art and (Windows 11) the window itself.</summary>
    void ApplyCorners()
    {
        _radius = Settings.Str("ui.corners") switch { "Off" => 0, "Slight" => 6, "Strong" => 16, _ => 10 };
        IdleView.CornerRadius = new CornerRadius(_radius);
        ArtFrame.CornerRadius = new CornerRadius(_radius + 2);
        ArtClip.RadiusX = ArtClip.RadiusY = _radius + 2;
        UpdateCornerMask();
        int pref = _radius == 0 ? 1 : _radius <= 6 ? 3 : 2; // DWMWCP_DONOTROUND / ROUNDSMALL / ROUND
        DwmSetWindowAttribute(new WindowInteropHelper(this).Handle, 33, ref pref, sizeof(int)); // DWMWA_WINDOW_CORNER_PREFERENCE, no-op before Windows 11
    }

    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

    void UpdateCornerMask()
    {
        var r = new Rect(0, 0, Overlay.ActualWidth, Overlay.ActualHeight);
        CornerMask.Data = _fullscreen || _mini || r.IsEmpty || _radius == 0 || AmbientOn // the mask is a solid color; over the blur it would show as dark corners
            ? null
            : new CombinedGeometry(GeometryCombineMode.Exclude, new RectangleGeometry(r), new RectangleGeometry(r, _radius, _radius));
    }

    void ShowControls()
    {
        Motion.In(OverlayControlsHost, dy: 12, animate: _fullscreen);
        Overlay.Cursor = null;
        _hideTimer.Stop();
        if (Settings.Str("ui.autohide") != "Never") _hideTimer.Start();
    }

    void HideControls()
    {
        _hideTimer.Stop();
        if (!_fullscreen || ControlsBar.IsMouseOver) return;
        Motion.Out(OverlayControlsHost, () => OverlayControlsHost.Visibility = Visibility.Hidden, dy: 12, spring: Spring.Smooth);
        Overlay.Cursor = Cursors.None;
    }

    public void ToggleFullscreen()
    {
        if (_mini) ToggleMiniplayer();
        _fullscreen = !_fullscreen;
        if (_fullscreen)
        {
            _restoreState = WindowState;
            _restoreBounds = RestoreBounds;
            var b = MonitorBounds(Settings.Str("ui.fsscreen") == "Primary screen");
            ResizeMode = ResizeMode.NoResize;
            WindowState = WindowState.Normal;
            Root.Margin = new Thickness(0);
            Left = b.Left; Top = b.Top; Width = b.Width; Height = b.Height;
        }
        else
        {
            ResizeMode = ResizeMode.CanResize;
            Left = _restoreBounds.Left; Top = _restoreBounds.Top; Width = _restoreBounds.Width; Height = _restoreBounds.Height;
            WindowState = _restoreState;
        }
        TitleFullBtn.Tag = FullBtn.Tag = _fullscreen ? "corners-in" : "corners-out";
        ApplyKeyTips();
        ApplyLayout();
    }

    // ───────── customize player ─────────

    static readonly (string Id, string Label, bool Default)[] ControlButtons =
    [
        ("stop", "Stop", false), ("skip15", "Skip back / forward", true), ("time", "Elapsed time", true), ("duration", "Duration", true),
        ("frame", "Next frame", false), ("speed", "Playback speed", false), ("snapshot", "Snapshot", false), ("record", "Record", false),
        ("abloop", "A-B loop", false), ("loop", "Repeat", true), ("shuffle", "Shuffle", true), ("volume", "Volume", true), ("audio", "Audio", true), ("subs", "Subtitles", true),
        ("lyrics", "Lyrics", true), ("psettings", "Playback settings", true), ("fullscreen", "Fullscreen", true), ("queue", "Queue", true), ("mini", "Miniplayer", true),
    ];

    static MainWindow()
    {
        foreach (var (id, label, def) in ControlButtons)
            Settings.Register(new Opt { Kind = OptKind.Toggle, Key = "ui.btn." + id, Label = label, Default = def ? "true" : "false" });
        Settings.Register(new Opt { Kind = OptKind.Toggle, Key = "ui.lyrics", Label = "Lyrics", Default = "false" }); // lyrics panel open
    }

    static bool ButtonOn(string id) => Settings.Bool("ui.btn." + id);

    void UpdateControlButtons()
    {
        static Visibility V(bool on) => on ? Visibility.Visible : Visibility.Collapsed;
        StopBtn.Visibility = V(ButtonOn("stop"));
        Back15.Visibility = Fwd15.Visibility = V(ButtonOn("skip15") && _index >= 0);
        var skip = Settings.Int("controls.skipbtn");
        Back15.Tag = Fwd15.Tag = skip.ToString();
        Back15.ToolTip = L.F("Back {0} s", skip);
        Fwd15.ToolTip = L.F("Forward {0} s", skip);
        TimeText.Visibility = V(ButtonOn("time"));
        DurationText.Visibility = V(ButtonOn("duration"));
        FrameBtn.Visibility = V(ButtonOn("frame"));
        SpeedBtn.Visibility = V(ButtonOn("speed"));
        SnapBtn.Visibility = V(ButtonOn("snapshot"));
        RecordBtn.Visibility = V(ButtonOn("record"));
        LoopBtn.Visibility = V(ButtonOn("loop"));
        AbBtn.Visibility = V(ButtonOn("abloop") && _index >= 0);
        LyricsBtn.Visibility = V(ButtonOn("lyrics") && _index >= 0 && _isAudio);
        ShuffleBtn.Visibility = V(ButtonOn("shuffle"));
        MuteBtn.Visibility = Volume.Visibility = V(ButtonOn("volume"));
        AudioBtn.Visibility = V(ButtonOn("audio"));
        SubsBtn.Visibility = V(ButtonOn("subs"));
        PSettingsBtn.Visibility = V(ButtonOn("psettings"));
        FullBtn.Visibility = V(ButtonOn("fullscreen"));
        ListBtn.Visibility = V(ButtonOn("queue") && Settings.Bool("library.enabled"));
        MiniBtn.Visibility = V(ButtonOn("mini"));
        LoopBtn.IsChecked = Settings.Str("playback.repeat") != "Off";
        LoopBtn.Tag = Settings.Str("playback.repeat") == "One" ? "repeat-once" : "repeat";
        ShuffleBtn.IsChecked = Settings.Bool("playback.shuffle");
    }

    public void ShowCustomize()
    {
        CustomizeList.Children.Clear();
        foreach (var (id, label, def) in ControlButtons)
        {
            var row = OptView.Row(Settings.Find("ui.btn." + id)!, 0);
            row.Margin = new Thickness(0, 0, 0, 4);
            CustomizeList.Children.Add(row);
        }
        CustomizePopup.IsOpen = true;
        Motion.Pop(CustomizePopup.Child, dy: 10, scale: 0.95, origin: new Point(0, 1));
    }

    void CustomizeDone_Click(object sender, RoutedEventArgs e) => CustomizePopup.IsOpen = false;

    // ───────── casting (Chromecast via libVLC renderers) ─────────

    void StartCastDiscovery()
    {
        _renderers?.Stop();
        _renderers?.Dispose();
        _renderers = null;
        _castDevices.Clear();
        if (!Settings.Bool("rec.cast") || SnapMode) return;
        var desc = Vlc.RendererList.FirstOrDefault();
        if (desc.Name == null) return;
        _renderers = new RendererDiscoverer(Vlc, desc.Name);
        _renderers.ItemAdded += (_, e) => Dispatcher.BeginInvoke(() => { _castDevices.RemoveAll(d => d.Name == e.RendererItem.Name); _castDevices.Add(e.RendererItem); });
        _renderers.ItemDeleted += (_, e) => Dispatcher.BeginInvoke(() => _castDevices.RemoveAll(d => d.Name == e.RendererItem.Name));
        _renderers.Start();
    }

    void CastTo(RendererItem? device)
    {
        _castingTo = device;
        _mp.SetRenderer(device);
        if (_index >= 0) PlayAt(_index, startAt: _mp.Time, autoplay: true);
        Osd(device == null ? L.T("Stopped casting") : L.F("Casting to {0}", device.Name), 3);
    }

    // ───────── open media ─────────

    public void OpenFiles()
    {
        var dlg = new OpenFileDialog { Multiselect = true, Filter = MediaFilter };
        if (dlg.ShowDialog(this) == true) Open(dlg.FileNames, append: Settings.Bool("library.enqueue"));
    }

    public void OpenFolder()
    {
        var dlg = new OpenFolderDialog();
        if (dlg.ShowDialog(this) == true) Open([dlg.FolderName], append: Settings.Bool("library.enqueue"));
    }

    public void OpenStream()
    {
        if (DialogWindow.NetworkStream(this) is not { } r) return;
        if (r.Urls.FirstOrDefault(SpotifyImport.IsLink) is { } spotify) { ImportSpotify(spotify); return; }
        if (r.Playlist != null)
        {
            Library.Data.Playlists.Add(new Playlist { Name = r.Playlist, Items = r.Urls });
            Library.Touch();
        }
        PlayList(r.Urls, 0);
    }

    public void OpenDisc() => OpenDisc("dvd", Settings.Str("playback.drive") is { Length: > 0 } d ? d : Settings.Drives().FirstOrDefault());

    void OpenDisc(string scheme, string? drive)
    {
        if (drive == null) { Osd(L.T("No disc drive found"), 2); return; }
        PlayList([$"{scheme}:///{drive}/"], 0);
    }


    // ───────────────────────── input ─────────────────────────

    void OnKey(object sender, KeyEventArgs e)
    {
        if (Keyboard.FocusedElement is System.Windows.Controls.Primitives.TextBoxBase && Keyboard.Modifiers.HasFlag(ModifierKeys.Control) && e.Key == Key.Z) return;
        if (Keyboard.FocusedElement is AccessibleRange && Keyboard.Modifiers == ModifierKeys.None && e.Key is Key.Left or Key.Right or Key.Up or Key.Down or Key.Home or Key.End or Key.PageUp or Key.PageDown) return;
        var ctrl = Keyboard.Modifiers.HasFlag(ModifierKeys.Control);
        if (Keyboard.FocusedElement is TextBox && !ctrl && e.Key != Key.Escape) return; // typing in search etc.
        switch (e.Key)
        {
            case Key.MediaPlayPause: TogglePlay(); e.Handled = true; return;
            case Key.MediaNextTrack: Next(); e.Handled = true; return;
            case Key.MediaPreviousTrack: Previous(); e.Handled = true; return;
            case Key.MediaStop: Stop(); e.Handled = true; return;
        }
        var gesture = Hotkeys.FromEvent(e);
        if (gesture is "Alt+Return" or "F11") { ToggleFullscreen(); e.Handled = true; return; }
        if (Hotkeys.Match(gesture) is not { } action) return;
        action.Run(this);
        e.Handled = true;
    }

    void Overlay_MouseDown(object sender, MouseButtonEventArgs e)
    {
        Activate(); // the overlay is a separate window; keep keyboard focus on the player
        if (_is360 && e.ClickCount == 1) BeginLook(e.GetPosition(Overlay));
        if (e.ClickCount == 2)
        {
            _clickTimer.Stop();
            if (_mini) ToggleMiniplayer();
            else if (Settings.Str("controls.dblclick") == "Toggle fullscreen") ToggleFullscreen();
        }
        else if ((_minimal || _mini) && !_fullscreen)
        {
            try { DragMove(); } catch (InvalidOperationException) { }
        }
        else if (Settings.Str("controls.click") == "Play / Pause")
        {
            _clickTimer.Stop();
            _clickTimer.Start(); // single click pauses, unless it turns into a double click
        }
    }

    Point _lastMouse;

    void Overlay_MouseMove(object sender, MouseEventArgs e)
    {
        if (_looking) { Look(e.GetPosition(Overlay)); return; }
        if (!_fullscreen) return;
        // sensitivity: ignore jitter of a few pixels on Low
        var p = e.GetPosition(Overlay);
        var threshold = Settings.Str("ui.sensitivity") switch { "Low" => 12, "High" => 0, _ => 4 };
        if (Math.Abs(p.X - _lastMouse.X) + Math.Abs(p.Y - _lastMouse.Y) < threshold) return;
        _lastMouse = p;
        ShowControls();
    }

    void Overlay_MouseWheel(object sender, MouseWheelEventArgs e)
    {
        HandleVideoWheel(e);
    }

    void Overlay_MouseUp(object sender, MouseButtonEventArgs e) => EndLook();

    // ───────── 360° video: drag to look around, the view keeps gliding after a flick ─────────

    bool _is360, _looking;
    readonly ViewAngles _view = new();
    Point _lookLast;
    double _lookVx, _lookVy;
    long _lookStamp;

    void Detect360()
    {
        var was = _is360;
        _is360 = _mp.Media?.Tracks.Any(t => t.TrackType == TrackType.Video && t.Data.Video.Projection != VideoProjection.Rectangular) == true;
        if (!_is360 || was) return;
        _view.Attach(_mp);
        Osd(L.T("360° video: drag to look around, scroll to zoom"), 4);
    }

    void BeginLook(Point p)
    {
        _looking = true;
        _lookLast = p;
        _lookVx = _lookVy = 0;
        _lookStamp = Stopwatch.GetTimestamp();
        _view.Hold();
        Overlay.CaptureMouse();
    }

    void Look(Point p)
    {
        var dx = p.X - _lookLast.X;
        var dy = p.Y - _lookLast.Y;
        if (Math.Abs(dx) + Math.Abs(dy) > 3) _clickTimer.Stop(); // a drag, not a click: don't pause
        var degPerPx = _view.Fov / Math.Max(1, Overlay.ActualWidth); // the picture stays under the pointer
        _view.Move(-dx * degPerPx, -dy * degPerPx);
        var now = Stopwatch.GetTimestamp();
        var dt = Math.Max(1e-3, (now - _lookStamp) / (double)Stopwatch.Frequency);
        _lookVx = 0.6 * _lookVx + 0.4 * (-dx * degPerPx / dt); // smoothed velocity in degrees/s
        _lookVy = 0.6 * _lookVy + 0.4 * (-dy * degPerPx / dt);
        _lookStamp = now;
        _lookLast = p;
    }

    void EndLook()
    {
        if (!_looking) return;
        _looking = false;
        Overlay.ReleaseMouseCapture();
        if ((Stopwatch.GetTimestamp() - _lookStamp) / (double)Stopwatch.Frequency > 0.08) return; // held still before letting go
        _view.Fling(Math.Clamp(_lookVx, -720, 720), Math.Clamp(_lookVy, -720, 720)); // a wild flick spins a little, not for whole turns
    }

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        if (!e.Handled && (Stage.IsMouseOver
#if DEBUG
            || _debugCtrlWheel
#endif
            )) HandleVideoWheel(e);
        base.OnMouseWheel(e);
    }

    void HandleVideoWheel(MouseWheelEventArgs e)
    {
        if (e.Handled) return;
        e.Handled = true; // VideoView has a separate overlay window; never process the same routed event twice.
        if (_is360) { _view.Zoom(-e.Delta / 120.0 * 6); return; }
        if ((Keyboard.Modifiers & ModifierKeys.Control) != 0
#if DEBUG
            || _debugCtrlWheel
#endif
            )
        {
            if (_index < 0 || _isAudio || e.Delta == 0) return;
            var percent = VideoZoom.Step(VideoZoom.Percent(Settings.Str("video.zoom")), e.Delta);
            if (percent == 100) Settings.Set("video.scale", true);
            Settings.Set("video.zoom", percent == 100 ? "Fit" : $"{percent}%");
            Osd(L.F("Zoom {0}%", percent));
            return;
        }
        Wheel(e.Delta, horizontal: false);
    }

    void ApplyVideoZoom()
    {
        if (_mp == null || _index < 0 || _isAudio) return;
        var zoom = Settings.Str("video.zoom");
        if (!zoom.EndsWith('%'))
        {
            _mp.Scale = zoom switch { "1:4" => 0.25f, "1:2" => 0.5f, "1:1" => 1f, "2:1" => 2f, _ => Settings.Bool("video.scale") ? 0f : 1f };
            return;
        }
        uint w = 0, h = 0;
        if (!_mp.Size(0, ref w, ref h) || w == 0 || h == 0) return;
        var sar = _mp.Media?.Tracks.FirstOrDefault(t => t.TrackType == TrackType.Video).Data.Video is { SarNum: > 0, SarDen: > 0 } v ? (double)v.SarNum / v.SarDen : 1;
        double aspect = 0;
        if (Settings.Str("video.aspect").Split(':') is [var a, var b]
            && double.TryParse(a, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var x)
            && double.TryParse(b, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var y) && x > 0 && y > 0) aspect = x / y;
        var dpi = VisualTreeHelper.GetDpi(Video);
        _mp.Scale = VideoZoom.Scale(w, h, Video.ActualWidth * dpi.DpiScaleX, Video.ActualHeight * dpi.DpiScaleY, sar, aspect, VideoZoom.Percent(zoom));
    }

    void Wheel(int delta, bool horizontal)
    {
        var sign = Math.Sign(delta) * (Settings.Bool("controls.reverse") ? -1 : 1);
        switch (Settings.Str(horizontal ? "controls.hwheel" : "controls.wheel"))
        {
            case "Volume": NudgeVolume(sign); break;
            case "Seek": Skip(0, sign); break;
        }
    }

    IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == 0x020E /*WM_MOUSEHWHEEL*/ && Stage.IsMouseOver)
        {
            Wheel((short)((wParam.ToInt64() >> 16) & 0xFFFF), horizontal: true);
            handled = true;
        }
        return IntPtr.Zero;
    }

    // ───────────────────────── buttons ─────────────────────────

    void Play_Click(object sender, RoutedEventArgs e) => TogglePlay();
    void Prev_Click(object sender, RoutedEventArgs e) => Previous();
    void Next_Click(object sender, RoutedEventArgs e) => Next();
    void Stop_Click(object sender, RoutedEventArgs e) => Stop();
    void Back15_Click(object sender, RoutedEventArgs e) => Jump(-Settings.Int("controls.skipbtn") * 1000);
    void Fwd15_Click(object sender, RoutedEventArgs e) => Jump(Settings.Int("controls.skipbtn") * 1000);
    void Frame_Click(object sender, RoutedEventArgs e) => NextFrame();
    void Snap_Click(object sender, RoutedEventArgs e) => Snapshot();
    void Record_Click(object sender, RoutedEventArgs e) => ToggleRecord();
    void Loop_Click(object sender, RoutedEventArgs e) => Settings.Set("playback.repeat", Settings.Str("playback.repeat") switch { "Off" => "All", "All" => "One", _ => "Off" });
    void Shuffle_Click(object sender, RoutedEventArgs e) => Settings.Set("playback.shuffle", !Settings.Bool("playback.shuffle"));
    void Mute_Click(object sender, RoutedEventArgs e) => ToggleMute();
    void Mini_Click(object sender, RoutedEventArgs e) => ToggleMiniplayer();
    void MiniQueue_Click(object sender, RoutedEventArgs e) { ToggleMiniplayer(); ToggleQueue(); }
    void Duration_Click(object sender, RoutedEventArgs e) { _showRemaining = !_showRemaining; Refresh(); }
    void Min_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    void Max_Click(object sender, RoutedEventArgs e) => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    void Full_Click(object sender, RoutedEventArgs e) => ToggleFullscreen();
    void Close_Click(object sender, RoutedEventArgs e) => Close();
    void SidebarBtn_Click(object sender, RoutedEventArgs e) => ToggleSidebar();
    void ListBtn_Click(object sender, RoutedEventArgs e) => ToggleQueue();

    void FolderBtn_Click(object sender, RoutedEventArgs e)
    {
        if (CurrentPath is not { } p || Path.GetDirectoryName(p) is not { } dir) return;
        if (!Motion.IsShown(Sidebar)) ToggleSidebar();
        Sidebar.ShowFolder(dir);
    }

    void Resume_Click(object sender, RoutedEventArgs e)
    {
        if (_resumeAt > 0) _mp.Time = _resumeAt;
        ResumeBanner.Visibility = Visibility.Collapsed;
    }

    void ResumeClose_Click(object sender, RoutedEventArgs e) => HideResume();
    void HideResume() => Motion.Out(ResumeBanner, () => ResumeBanner.Visibility = Visibility.Collapsed, dy: 24, scale: 0.96);

    const double PreviewOverhang = 150; // the card may stick out past either end of the bar

    void Seek_MouseMove(object sender, MouseEventArgs e) => ShowSeekPreview(e.GetPosition(Seek).X);

    /// <summary>The seek bar's preview for a local video, in the picture's shape.</summary>
    void OpenSeekPreview()
    {
        uint w = 0, h = 0;
        if (_isAudio || CurrentPath is not { } path || path.Contains("://") || !Settings.Bool("playback.thumbs") || !_mp.Size(0, ref w, ref h) || w == 0 || h == 0)
        {
            _preview.Open(null);
            return;
        }
        var sar = _mp.Media?.Tracks.FirstOrDefault(t => t.TrackType == TrackType.Video).Data.Video is { SarNum: > 0, SarDen: > 0 } v ? (double)v.SarNum / v.SarDen : 1;
        _preview.Open(path, w * sar, h);
        PreviewImage.Source = _preview.Bitmap;
        PreviewFrame.Width = _preview.Bitmap.PixelWidth;
        PreviewFrame.Height = _preview.Bitmap.PixelHeight;
    }

    void ShowSeekPreview(double x)
    {
        if (_index < 0 || _mp.Length <= 0) return;
        var pos = Math.Clamp((x - 2) / Math.Max(1, Seek.ActualWidth - 4), 0, 1); // same mapping as a click
        var at = (long)(pos * _mp.Length);
        PreviewTime.Text = _chapters.LastOrDefault(c => c.Time <= at) is { Name: { Length: > 0 } chapter } ? $"{Fmt(at)}  ·  {chapter}" : Fmt(at);
        PreviewFrame.Visibility = _preview.HasMedia ? Visibility.Visible : Visibility.Collapsed;
        if (_preview.HasMedia) _preview.Request(pos);
        if (!SeekPreview.IsOpen)
        {
            PreviewLane.Width = Seek.ActualWidth + 2 * PreviewOverhang;
            SeekPreview.HorizontalOffset = -PreviewOverhang;
            SeekPreview.IsOpen = true;
            PreviewSlider.UpdateLayout();
            Motion.Pop(PreviewCard, dy: 10, scale: 0.9, origin: new Point(0.5, 1));
        }
        // 1:1 with the pointer (direct manipulation); the screen round-trip copes with the popup being nudged at screen edges
        var laneX = PresentationSource.FromVisual(PreviewLane) != null ? PreviewLane.PointFromScreen(Seek.PointToScreen(new Point(x, 0))).X : x + PreviewOverhang;
        var w = PreviewSlider.ActualWidth;
        PreviewX.X = Math.Clamp(laneX - w / 2, 0, Math.Max(0, PreviewLane.Width - w));
    }

    void Seek_MouseLeave(object sender, MouseEventArgs e) => SeekPreview.IsOpen = false;

    // ───────── menus (texts from the mockup's "menu" and "right-click menu") ─────────

    MenuItem Item(string header, string? glyph, string? gesture, Action onClick, bool check = false, bool enabled = true, string? tip = null)
    {
        var mi = new MenuItem { Header = L.T(header), InputGestureText = gesture ?? "", IsChecked = check, IsEnabled = enabled, ToolTip = tip == null ? null : L.T(tip) };
        if (glyph != null) mi.Icon = new Icon { Glyph = glyph };
        if (tip != null) ToolTipService.SetShowOnDisabled(mi, true);
        mi.Click += (_, e) => { if (e.OriginalSource == mi) onClick(); };
        return mi;
    }

    MenuItem Sub(string header, string? glyph, IEnumerable<object> items)
    {
        var mi = Item(header, glyph, null, () => { });
        foreach (var i in items) mi.Items.Add(i);
        if (mi.Items.Count == 0) mi.Items.Add(Item("Nothing here", null, null, () => { }, enabled: false));
        return mi;
    }

    static string KeyOf(string id) => Hotkeys.Display(Hotkeys.Gesture(id));

    void MenuBtn_Click(object sender, RoutedEventArgs e) => ShowMenu(MenuBtn, MainMenu());

    static string Tip(string name, string id) => KeyOf(id) is { Length: > 0 } k ? $"{L.T(name)} ({k})" : L.T(name);

    /// <summary>A button inside a menu row: closes the menu, then runs <paramref name="act"/>.</summary>
    Button MenuButton(object content, string tip, Action act, bool enabled = true, double pad = 0)
    {
        var b = new Button { Style = (Style)FindResource("FlatButton"), Content = content, ToolTip = tip, IsEnabled = enabled, Padding = new Thickness(pad) };
        b.Click += (_, _) =>
        {
            for (DependencyObject? d = b; d != null; d = LogicalTreeHelper.GetParent(d))
                if (d is ContextMenu cm) { cm.IsOpen = false; break; }
            Dispatcher.InvokeAsync(act);
        };
        return b;
    }

    static MenuItem MenuHost(UIElement content, Style host) => new() { Header = content, Style = host };

    object[] MainMenu()
    {
        var host = (Style)FindResource("MenuHost");
        var local = CurrentPath is { } cur && !cur.Contains("://");
        var drives = Settings.Drives();
        var profile = Settings.Str("general.profile") is { Length: > 0 } pr ? pr : "Default";

        var search = new Grid();
        search.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        search.ColumnDefinitions.Add(new());
        search.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        var searchIcon = new Icon { Glyph = "magnifying-glass", Width = 18, Height = 18, Margin = new Thickness(0, 0, 10, 0) };
        var searchText = new TextBlock { Text = L.T("Search actions…"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 16, 0) };
        var searchKey = new TextBlock { Text = KeyOf("commands"), VerticalAlignment = VerticalAlignment.Center };
        searchText.SetResourceReference(TextBlock.ForegroundProperty, "FgA3");
        searchKey.SetResourceReference(TextBlock.ForegroundProperty, "FgA3");
        Grid.SetColumn(searchText, 1);
        Grid.SetColumn(searchKey, 2);
        search.Children.Add(searchIcon);
        search.Children.Add(searchText);
        search.Children.Add(searchKey);
        var searchBox = new Border { Height = 36, Padding = new Thickness(10, 0, 10, 0), CornerRadius = new CornerRadius(6), BorderThickness = new Thickness(1), Child = search };
        searchBox.SetResourceReference(Border.BackgroundProperty, "BgB2");
        searchBox.SetResourceReference(Border.BorderBrushProperty, "BgA4");
        var searchRow = MenuButton(searchBox, Tip("Search actions", "commands"), ShowCommandPalette);
        searchRow.Margin = new Thickness(0, 0, 0, 4);

        UIElement Tile(string glyph, string label, string tip, Action act, bool enabled = true)
        {
            var panel = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };
            panel.Children.Add(new Icon { Glyph = glyph, HorizontalAlignment = HorizontalAlignment.Center });
            panel.Children.Add(new TextBlock { Text = L.T(label), FontSize = 11, Margin = new Thickness(0, 4, 0, 0), HorizontalAlignment = HorizontalAlignment.Center });
            var b = MenuButton(panel, tip, act, enabled, 6);
            b.Margin = new Thickness(2, 0, 2, 0);
            return b;
        }
        var tiles = new System.Windows.Controls.Primitives.UniformGrid { Rows = 1, Margin = new Thickness(0, 0, 0, 4) };
        tiles.Children.Add(Tile("file-duotone", "File", Tip("Open file(s)", "open"), OpenFiles));
        tiles.Children.Add(Tile("folder-duotone", "Folder", Tip("Open folder", "openfolder"), OpenFolder));
        tiles.Children.Add(Tile("broadcast-duotone", "Stream", Tip("Open network stream", "openstream"), OpenStream));
        tiles.Children.Add(Tile("disc-duotone", "Disc", L.T("Open disc"), () => ShowMenu(MenuBtn, DiscItems()), drives.Length > 0));

        var cast = CastItems();
        cast.Add(new Separator());
        if (_index >= 0 || _cast != null)
            cast.Add(Item(_cast != null && !_hosting ? "Streaming to TV / phone…" : "Stream to TV / phone…", null, null, StreamToNetwork, check: _cast != null && !_hosting));
        cast.Add(Item("Phone remote…", null, null, ShowRemote, check: _phoneRemote));

        var library = new List<object>
        {
            Item("Import from Spotify…", "spotify-logo-duotone", null, () =>
            {
                if (DialogWindow.AskName(this, "Import from Spotify", "Playlist, album or track link", "Copy it in Spotify: Share → Copy link. Songs you have play from disk, the rest from YouTube.", "https://open.spotify.com/playlist/…") is { } link)
                    ImportSpotify(link);
            }),
            Item("Import playlist", null, null, ImportPlaylist),
            Item("Export queue", null, null, () => ExportPlaylist(_queue)),
            Item("Find moved files", null, null, RelocateLibrary),
        };
        if (local || _queueHistory.Count > 0) library.Add(new Separator());
        if (local) library.Add(Item("Use current tracks for this folder", null, null, RememberSeriesTracks));
        if (_queueHistory.Count > 0) library.Add(Item("Undo queue change", "arrow-counter-clockwise", KeyOf("undoqueue"), UndoQueue));

        var chip = new StackPanel { Orientation = Orientation.Horizontal };
        var initial = new Border { Width = 22, Height = 22, CornerRadius = new CornerRadius(11), Child = new TextBlock { Text = L.T(profile)[..1].ToUpperInvariant(), FontSize = 12, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } };
        initial.SetResourceReference(Border.BackgroundProperty, "Accent");
        ((TextBlock)initial.Child).SetResourceReference(TextBlock.ForegroundProperty, "OnAccent");
        chip.Children.Add(initial);
        chip.Children.Add(new TextBlock { Text = L.T(profile), Margin = new Thickness(8, 0, 4, 0), VerticalAlignment = VerticalAlignment.Center });
        chip.Children.Add(new Icon { Glyph = "caret-down", Width = 14, Height = 14, VerticalAlignment = VerticalAlignment.Center });
        var profileBtn = MenuButton(chip, L.T("Profile"), () => ShowMenu(MenuBtn,
            Profiles.Names.Select(n => (object)Item(n, null, null, () => Profiles.Apply(n), check: profile == n)).ToArray()), pad: 4);
        profileBtn.Padding = new Thickness(4, 4, 8, 4);

        Button Icn(string glyph, string name, string? id, Action act)
        {
            var b = MenuButton(new Icon { Glyph = glyph, Width = 20, Height = 20 }, id == null ? L.T(name) : Tip(name, id), act, pad: 6);
            b.Margin = new Thickness(2, 0, 0, 0);
            return b;
        }
        var footer = new DockPanel { Margin = new Thickness(0, 4, 0, 0) };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal };
        DockPanel.SetDock(buttons, Dock.Right);
        buttons.Children.Add(Icn("paint-brush-duotone", "Customize player", null, ShowCustomize));
        buttons.Children.Add(Icn("keyboard-duotone", "Keyboard shortcuts", null, () => DialogWindow.EditHotkeys(this)));
        buttons.Children.Add(Icn("gear-six-duotone", "Settings", "settings", OpenSettings));
        buttons.Children.Add(Icn("info-duotone", "Help", null, () => ShowMenu(MenuBtn, HelpItems())));
        footer.Children.Add(buttons);
        footer.Children.Add(profileBtn);

        var recent = Library.Data.History.OrderByDescending(h => h.Value.LastPlayed).Take(12).Select(h => (object)Item(Library.TitleOf(h.Key), null, null, () => PlayList([h.Key], 0))).ToList();
        var rows = new List<object>
        {
            MenuHost(searchRow, host),
            MenuHost(tiles, host),
        };
        if (recent.Count > 0) rows.Add(Sub("Open recent", "clock-counter-clockwise-duotone", recent));
        rows.Add(Item("Control another player", "app-window", null, () => { if (RemoteShown) CloseOtherPlayer(); else OpenOtherPlayer(); }, check: RemoteShown));
        rows.Add(Item("Lyrics only", "microphone-stage-duotone", KeyOf("lyricswindow"), OpenLyricsWindow));
        rows.Add(Item("Convert", "arrows-left-right-duotone", KeyOf("convert"), OpenConverter));
        rows.Add(Item("Effects & filters", "sliders-horizontal-duotone", KeyOf("effects"), ToggleEffects));
        rows.Add(SleepMenu("moon-duotone"));
        rows.Add(new Separator());
        rows.Add(Sub("Cast", "screencast-duotone", cast));
        rows.Add(_party != null ? Item("Leave watch party", "users-three-duotone", null, LeaveParty, check: true)
            : _hosting ? Sub("Watch together", "users-three-duotone", PartyMenu())
            : Item("Watch together…", "users-three-duotone", null, WatchTogether));
        rows.Add(Sub("Library", "music-notes", library));
        rows.Add(new Separator());
        rows.Add(MenuHost(footer, host));
        return [.. rows];
    }

    object[] HelpItems()
    {
        var items = new List<object>
        {
            Item("Check for updates…", null, null, () => CheckForUpdates(manual: true)),
            Item("Report a problem…", null, null, () => BugReport.Open(this, CurrentPath, _mp, Vlc.Version)),
            Item("Playback diagnostics", null, null, ShowPlaybackPipeline),
        };
        if (_lastPlaybackFailure != null)
            items.Add(Item("Last playback error…", null, null, () => { if (_lastPlaybackFailure is { } error) DialogWindow.PlaybackError(this, _lastFailedName, error); }));
        items.Add(Item("Background tasks…", null, null, () => DialogWindow.BackgroundTasks(this)));
        items.Add(Item("Default player & file types…", null, null, () => DialogWindow.FileTypes(this)));
        items.Add(new Separator());
        items.Add(Item("About Pylon", null, KeyOf("about"), ShowAbout));
        return [.. items];
    }

    // ───────── Windows media session (volume flyout, lock screen, media keys) ─────────

    MediaSession? _session;

    Action<MediaSession>? _sessionTrack;

    /// <summary>The track for Windows' media session; remembered, because the session starts after the first frame.</summary>
    void SessionTrack(bool audio, string title, string? artist, string? album, string? art)
    {
        _sessionTrack = s => s.SetTrack(audio, title, artist, album, art);
        if (_session != null) _sessionTrack(_session);
    }

    void StartMediaSession()
    {
        if (SnapMode) return;
        // the WinRT projection (Microsoft.Windows.SDK.NET.dll, 53 MB) is the slowest thing to load on a cold disk: not before the first frame
        try { _session = new MediaSession(new WindowInteropHelper(this).Handle); }
        catch (Exception e) when (e is System.Runtime.InteropServices.COMException or TypeLoadException or PlatformNotSupportedException) { return; }
        if (_sessionTrack != null) _sessionTrack(_session);
        _session.Command += c => Dispatcher.BeginInvoke(() =>
        {
            switch (c)
            {
                case "Play": if (!_mp.IsPlaying) TogglePlay(); break;
                case "Pause": if (_mp.IsPlaying) TogglePlay(); break;
                case "Next": Next(); break;
                case "Previous": Previous(); break;
                case "Stop": Stop(); break;
            }
        });
        _session.Seek += p => Dispatcher.BeginInvoke(() => SeekTo((long)p.TotalMilliseconds));
    }

    // ───────── taskbar thumbnail toolbar (open / previous / play / next under the window preview) ─────────

    ThumbButtonInfo? _thumbPlay;
    bool? _thumbPlaying;

    static ImageSource? ThumbIcon(string glyph) => Pylon.Icon.Load(glyph, ThemeManager.SystemUsesLight() ? "#202020" : "#FFFFFF"); // the preview follows the Windows theme, not ours

    void SetupThumbButtons()
    {
        ThumbButtonInfo Button(string glyph, string tip, Action click)
        {
            var b = new ThumbButtonInfo { ImageSource = ThumbIcon(glyph), Description = L.T(tip) };
            b.Click += (_, _) => click();
            return b;
        }
        _thumbPlay = Button("play-fill", "Play", TogglePlay);
        TaskbarItemInfo = new TaskbarItemInfo
        {
            ThumbButtonInfos = { Button("plus", "Open media", OpenFiles), Button("skip-back-fill", "Previous", Previous), _thumbPlay, Button("skip-forward-fill", "Next", Next) },
        };
    }

    void UpdateThumbPlay()
    {
        var playing = RemoteShown ? RemotePane.Playing : _mp.IsPlaying;
        if (_thumbPlay == null || _thumbPlaying == playing) return;
        _thumbPlaying = playing;
        _thumbPlay.ImageSource = ThumbIcon(playing ? "pause-fill" : "play-fill");
        _thumbPlay.Description = L.T(playing ? "Pause" : "Play");
    }

    // ───────── chapters & bookmarks ─────────

    (long Time, string Name)[] _chapters = [];

    void LoadChapters()
    {
        _chapters = [.. _mp.FullChapterDescriptions(-1).Select((c, i) => (c.TimeOffset, string.IsNullOrWhiteSpace(c.Name) ? L.F("Chapter {0}", i + 1) : c.Name!))];
        UpdateMarks();
    }

    List<Bookmark> CurrentBookmarks => CurrentPath is { } p && Library.Data.Bookmarks.TryGetValue(p, out var list) ? list : [];

    void UpdateMarks()
    {
        var len = _mp.Length;
        double[] At(IEnumerable<long> times) => len > 0 ? [.. times.Where(t => t > 0 && t < len).Select(t => (double)t / len)] : [];
        var chapters = At(_chapters.Select(c => c.Time));
        var bookmarks = At(CurrentBookmarks.Select(b => b.Time));
        Seek.SetMarks(chapters, bookmarks);
        MiniSeek.SetMarks(chapters, bookmarks);
    }

    public void JumpChapter(int dir)
    {
        if (_chapters.Length < 2) return;
        var now = _mp.Time;
        // "previous" restarts the current chapter first, like Previous does for tracks
        var target = dir > 0 ? _chapters.FirstOrDefault(c => c.Time > now + 500)
                             : _chapters.LastOrDefault(c => c.Time < now - 3000);
        if (target.Name == null) return;
        _mp.Time = target.Time;
        Osd(target.Name);
    }

    public void AddBookmark()
    {
        if (CurrentPath is not { } path || !_mp.IsSeekable) return;
        if (!Library.Data.Bookmarks.TryGetValue(path, out var list)) Library.Data.Bookmarks[path] = list = [];
        var t = _mp.Time;
        list.Add(new Bookmark { Time = t, Name = L.F("Bookmark {0}", Fmt(t)) });
        list.Sort((a, b) => a.Time.CompareTo(b.Time));
        Library.Touch();
        UpdateMarks();
        Osd(L.F("Bookmark added at {0}", Fmt(t)));
    }

    MenuItem ChaptersMenu()
    {
        var now = _mp.Time;
        var current = _chapters.LastOrDefault(c => c.Time <= now);
        var item = Sub("Chapters", null, _chapters.Select(c => (object)Item($"{Fmt(c.Time)}   {c.Name}", null, null, () => { SeekTo(c.Time); Osd(c.Name); }, check: c == current)));
        item.IsEnabled = _chapters.Length > 0;
        return item;
    }

    MenuItem BookmarksMenu()
    {
        var items = new List<object> { Item("Add bookmark", null, KeyOf("bookmark"), AddBookmark, enabled: _index >= 0) };
        var list = CurrentBookmarks;
        if (list.Count > 0) items.Add(new Separator());
        foreach (var b in list.ToList())
            items.Add(Sub($"{Fmt(b.Time)}   {b.Name}", null,
            [
                Item("Go to bookmark", null, null, () => SeekTo(b.Time)),
                Item("Rename", null, null, () =>
                {
                    if (DialogWindow.AskName(this, "Rename bookmark", "Name", "", "Bookmark name", b.Name) is not { } n) return;
                    b.Name = n;
                    Library.Touch();
                }),
                Item("Delete", null, null, () => { list.Remove(b); Library.Touch(); UpdateMarks(); }),
            ]));
        return Sub("Bookmarks", null, items);
    }

    // ───────── sleep timer ─────────

    DateTime? _sleepAt;
    bool _sleepEndOfItem;
    DispatcherTimer? _sleepTimer;

    MenuItem SleepMenu(string? glyph)
    {
        var header = _sleepAt is { } at ? L.F("Sleep timer ({0} min left)", Math.Max(1, (int)Math.Ceiling((at - DateTime.Now).TotalMinutes)))
                   : _sleepEndOfItem ? L.T("Sleep timer (end of item)") : L.T("Sleep timer");
        return Sub(header, glyph,
        [
            Item("Off", null, null, () => SetSleep(0), check: _sleepAt == null && !_sleepEndOfItem),
            .. new[] { 15, 30, 45, 60, 90 }.Select(m => (object)Item(L.F("{0} min", m), null, null, () => SetSleep(m), check: _sleepAt != null && _sleepMinutes == m)),
            Item("End of current item", null, null, () => SetSleep(-1), check: _sleepEndOfItem, enabled: _index >= 0),
        ]);
    }

    /// <summary>Minutes until playback pauses (the last 10 s fade out); -1 = when the current item ends; 0 = off.</summary>
    int _sleepMinutes;

    void SetSleep(int minutes)
    {
        _sleepMinutes = minutes;
        _sleepEndOfItem = minutes == -1;
        _sleepAt = minutes > 0 ? DateTime.Now.AddMinutes(minutes) : null;
        _sleepTimer ??= new DispatcherTimer(TimeSpan.FromSeconds(1), DispatcherPriority.Background, (_, _) => SleepTick(), Dispatcher);
        _sleepTimer.Interval = TimeSpan.FromSeconds(1);
        if (_sleepAt != null) _sleepTimer.Start(); else _sleepTimer.Stop();
        ApplyVolume(); // undo a fade that was in progress
        Osd(minutes switch { 0 => L.T("Sleep timer off"), -1 => L.T("Stops at the end of this item"), _ => L.F("Sleep timer: {0} min", minutes) });
    }

    void SleepTick()
    {
        if (_sleepAt is not { } at) return;
        var left = at - DateTime.Now;
        if (left > TimeSpan.FromSeconds(10)) { _sleepTimer!.Interval = TimeSpan.FromSeconds(1); return; }
        _sleepTimer!.Interval = TimeSpan.FromMilliseconds(100);
        if (left > TimeSpan.Zero)
        {
            ApplyVolume();
            return;
        }
        _sleepTimer.Stop();
        _sleepAt = null;
        if (_mp.IsPlaying) _mp.Pause();
        ApplyVolume();
        Osd(L.T("Sleep timer: paused"));
    }

    // ───────── A-B loop ─────────

    long _loopA = -1, _loopB = -1;
    DispatcherTimer? _loopTimer;

    /// <summary>First press marks A, second marks B and starts looping, third clears it.</summary>
    public void ToggleAbLoop()
    {
        if (_index < 0 || !_mp.IsSeekable) { AbBtn.IsChecked = _loopA >= 0; return; }
        var t = _mp.Time;
        if (_loopA < 0) { _loopA = t; Osd(L.F("Loop start (A): {0}", Fmt(t))); }
        else if (_loopB < 0 && t > _loopA + 300) { _loopB = t; _mp.Time = _loopA; Osd(L.F("A-B loop: {0} – {1}", Fmt(_loopA), Fmt(_loopB))); }
        else { ClearLoop(); Osd(L.T("A-B loop off")); return; }
        ShowLoop();
    }

    void ClearLoop()
    {
        _loopA = _loopB = -1;
        ShowLoop();
    }

    void ShowLoop()
    {
        var len = _mp.Length;
        double At(long ms) => ms < 0 || len <= 0 ? double.NaN : (double)ms / len;
        Seek.SetLoop(At(_loopA), At(_loopB));
        MiniSeek.SetLoop(At(_loopA), At(_loopB));
        AbBtn.IsChecked = _loopA >= 0;
        _loopTimer ??= new DispatcherTimer(TimeSpan.FromMilliseconds(25), DispatcherPriority.Render, (_, _) =>
        {
            if (_loopB >= 0 && _mp.Time >= _loopB) _mp.Time = _loopA;
        }, Dispatcher);
        if (_loopB >= 0) _loopTimer.Start(); else _loopTimer.Stop();
    }

    void Ab_Click(object sender, RoutedEventArgs e) => ToggleAbLoop();

    CastServer? _cast;

    /// <summary>Starts streaming the current item to the local network (or shows the running stream) with a QR code to join.</summary>
    RemoteServer? _remote;

    // ───────── skip intro, next episode ─────────

    static readonly string[] IntroNames = ["intro", "opening", "op", "заставка", "вступление", "опенинг"];
    static readonly string[] CreditNames = ["credits", "end credits", "ending", "outro", "ed", "титры", "эндинг"];
    Action? _skip;
    long _autoSkipped = -1;

    static bool Named(string chapter, string[] names) =>
        names.Contains(chapter.Trim().ToLowerInvariant()) || names.Any(n => n.Length > 3 && chapter.Contains(n, StringComparison.OrdinalIgnoreCase));

    string? SeriesFolder => CurrentPath is { } p && !p.Contains("://") ? Path.GetDirectoryName(p) : null;

    /// <summary>The intro: a chapter called so, else the end the user marked for this folder ("Intro ends here").</summary>
    (long From, long To)? IntroRange()
    {
        for (var i = 0; i < _chapters.Length; i++)
            if (Named(_chapters[i].Name, IntroNames))
                return (_chapters[i].Time, i + 1 < _chapters.Length ? _chapters[i + 1].Time : _chapters[i].Time + 90_000);
        return SeriesFolder is { } dir && Library.Data.IntroEnds.TryGetValue(dir, out var end) ? (0, end) : null;
    }

    bool _setupNoted;

    /// <summary>
    /// Once per run, with the first video: what draws it, into errors.log. For pictures gone pale or white on some systems
    /// (stripped Windows builds): WPF's render tier and software mode, DWM composition (the layer over the video needs it),
    /// the GPUs, the decoder settings, the video's codec and size.
    /// </summary>
    void NoteVideoSetup()
    {
        if (_setupNoted) return;
        _setupNoted = true;
        var engine = _mp.OnOwnEngine ? "Pylon" : "libVLC";
        var track = _mp.OnOwnEngine ? null : _mp.Media?.Tracks.FirstOrDefault(t => t.TrackType == TrackType.Video);
        var video = track is { } v ? $"{FourCC(v.Codec)} {v.Data.Video.Width}x{v.Data.Video.Height} sar {v.Data.Video.SarNum}:{v.Data.Video.SarDen}" : "?";
        var wpf = $"tier {RenderCapability.Tier >> 16}, mode {RenderOptions.ProcessRenderMode}, dpi {VisualTreeHelper.GetDpi(this).PixelsPerDip:0.##}";
        _ = Task.Run(() =>
        {
            string os, gpus;
            try
            {
                using var key = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion");
                os = $"{key?.GetValue("ProductName")} {key?.GetValue("EditionID")} {key?.GetValue("DisplayVersion")} build {Environment.OSVersion.Version.Build}.{key?.GetValue("UBR")}";
            }
            catch (Exception e) when (e is System.Security.SecurityException or UnauthorizedAccessException or IOException) { os = Environment.OSVersion.VersionString; }
            try
            {
                using var factory = Vortice.DXGI.DXGI.CreateDXGIFactory1<Vortice.DXGI.IDXGIFactory1>();
                var names = new List<string>();
                for (uint i = 0; factory.EnumAdapters1(i, out var a).Success; i++) using (a) names.Add($"{a.Description1.Description} ({a.Description1.Flags})");
                gpus = string.Join("; ", names);
            }
            catch (Exception e) { gpus = e.GetType().Name; }
            var dwm = DwmIsCompositionEnabled(out var on) == 0 && on;
            ErrorLog.Note("video setup", $"engine {engine}; video {video}; WPF {wpf}; DWM composition {dwm}; os {os}; GPUs {gpus}; "
                + $"hw {Settings.Str("perf.hw")}, decoder {Settings.Str("perf.decoder")}");
        });
    }

    static string FourCC(uint c) => new([.. BitConverter.GetBytes(c).Select(b => b is >= 32 and < 127 ? (char)b : '?')]);

    [DllImport("dwmapi.dll")] static extern int DwmIsCompositionEnabled(out bool enabled);

    string? NextInFolder() => InFolder(+1);

    /// <summary>The file after (or before) this one in its folder, of its kind (video / audio), in Explorer's order ("Episode 2" before "Episode 10").</summary>
    string? InFolder(int dir)
    {
        if (CurrentPath is not { } p || p.Contains("://") || Path.GetDirectoryName(p) is not { } folder) return null;
        var kind = AudioExt.Contains(Path.GetExtension(p)) ? AudioExt : VideoExt;
        try
        {
            // the skip button asks 5 times a second near a video's end: one listing serves 15 s (a share or a big folder stuttered)
            if (_folderList is not { } cached || cached.Folder != folder || cached.Kind != kind || Environment.TickCount64 - cached.At > 15_000)
            {
                var list = Directory.EnumerateFiles(folder).Where(f => kind.Contains(Path.GetExtension(f))).ToList();
                list.Sort(StrCmpLogicalW);
                _folderList = cached = (folder, kind, list, Environment.TickCount64);
            }
            var files = cached.Files;
            var i = files.FindIndex(f => string.Equals(f, p, StringComparison.OrdinalIgnoreCase)) + dir;
            return i >= 0 && i < files.Count && files[i] != p ? files[i] : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    (string Folder, HashSet<string> Kind, List<string> Files, long At)? _folderList;

    [DllImport("shlwapi.dll", CharSet = CharSet.Unicode)] static extern int StrCmpLogicalW(string a, string b);

    void PlayEpisode(string path)
    {
        var next = NextIndex(+1);
        if (next >= 0 && next < _queue.Count) { PlayAt(next); return; }
        _queue.Add(path);
        BuildShuffle();
        PlayAt(_queue.Count - 1);
    }

    void UpdateSkip()
    {
        _skip = null;
        string? text = null;
        if (!_isAudio && _index >= 0 && _mp.Length > 0)
        {
            long t = _mp.Time, len = _mp.Length;
            if (IntroRange() is { } intro && t >= intro.From && t < intro.To - 2000)
            {
                if (Settings.Bool("playback.autoskip") && _autoSkipped != intro.To) { _autoSkipped = intro.To; _mp.Time = intro.To; Osd(L.T("Intro skipped")); return; }
                text = L.T("Skip intro");
                _skip = () => _mp.Time = intro.To;
            }
            else if (len > 300_000 && (len - t < 30_000 || _chapters.LastOrDefault(c => c.Time <= t).Name is { } ch && Named(ch, CreditNames))
                     && (NextIndex(+1) is var n && n >= 0 && n < _queue.Count ? _queue[n] : NextInFolder()) is { } episode)
            {
                text = $"{L.T("Next episode")}  ·  {Path.GetFileNameWithoutExtension(episode)}";
                _skip = () => PlayEpisode(episode);
            }
        }
        var show = text != null;
        if ((SkipBtn.Visibility == Visibility.Visible) != show)
        {
            if (show) Motion.In(SkipBtn, dx: 24, scale: 0.96);
            else SkipBtn.Visibility = Visibility.Collapsed;
        }
        if (show && !Equals(SkipBtn.Content, text)) SkipBtn.Content = text;
    }

    void Skip_Click(object sender, RoutedEventArgs e) { _skip?.Invoke(); SkipBtn.Visibility = Visibility.Collapsed; }

    async void MakeContactSheet()
    {
        if (CurrentPath is not { } path || path.Contains("://")) return;
        Osd(L.T("Making a contact sheet…"), 30);
        var dir = Settings.Str("video.snapdir") is { Length: > 0 } d ? d : Environment.GetFolderPath(Environment.SpecialFolder.MyPictures);
        string? file;
        try { file = await Frames.ContactSheetAsync(path, dir); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { file = null; } // the pictures folder on a gone drive
        if (file == null) { Osd(L.T("Couldn't read frames from this video"), 3); return; }
        Osd(L.T("Contact sheet saved"), 3);
        Process.Start("explorer.exe", $"/select,\"{file}\"");
    }

    void MarkIntroEnd()
    {
        if (SeriesFolder is not { } dir || _mp.Time <= 0) return;
        Library.Data.IntroEnds[dir] = _mp.Time;
        Library.Touch();
        Osd(L.F("Intro ends at {0} for this folder", Fmt(_mp.Time)));
    }

    // ───────── measured loudness ("Replay gain: Measured") ─────────

    float _trackGain = 1;
    static bool Measured => Settings.Str("audio.replaygain") == "Measured";

    /// <summary>Gain that brings the song to about -18 dBFS RMS: at most 12 dB down, 4 dB up (more would clip peaks).</summary>
    static float? MeasuredGain(string src) =>
        Measured && Waveform.LoudnessOf(src) is { } db ? (float)Math.Pow(10, Math.Clamp(-18 - db, -12, 4) / 20) : null;

    async void RampGain(float to)
    {
        var from = _trackGain;
        _trackGain = to;
        var mp = _mp;
        for (var k = 1; k <= 20 && mp == _mp && _tail == null; k++)
        {
            AudioChain.SetGain(mp, from + (to - from) * k / 20f);
            await Task.Delay(50);
        }
    }

    object[] DiscItems() => [.. Settings.Drives().SelectMany(d => new object[]
    {
        Item($"DVD ({d})", null, null, () => OpenDisc("dvd", d)),
        Item($"Blu-ray ({d})", null, null, () => OpenDisc("bluray", d)),
        Item($"Audio CD ({d})", null, null, () => OpenDisc("cdda", d)),
    })];

    List<object> CastItems()
    {
        var items = _castDevices.Select(d => (object)Item(d.Name, "television", null, () => CastTo(d), check: _castingTo?.Name == d.Name)).ToList();
        if (_castingTo != null) items.Add(Item("Stop casting", null, null, () => CastTo(null)));
        if (items.Count == 0) items.Add(Item(Settings.Bool("rec.cast") ? "Searching for devices…" : "Device discovery is off", null, null, () => { }, enabled: false));
        return items; // libVLC renderers; "Stream to TV / phone" is the LAN stream
    }

    void Stage_RightClick(object sender, MouseButtonEventArgs e)
    {
        Activate();
        if (RemoteShown && RemotePane.LyricsKey != null) { ShowRemoteMenu(RemotePane); e.Handled = true; return; }
        var song = _isAudio && _index >= 0;
        var items = new object[]
        {
            Item(_mp.IsPlaying ? "Pause" : "Play", _mp.IsPlaying ? "pause" : "play", KeyOf("play"), TogglePlay),
            Item("Stop", "stop", KeyOf("stop"), Stop, enabled: _index >= 0),
            Item("Previous item", "skip-back", KeyOf("prev"), Previous),
            Item("Next item", "skip-forward", KeyOf("next"), Next),
            Item(_recording ? "Stop recording" : "Record", "record", KeyOf("record"), ToggleRecord, check: _recording, enabled: _index >= 0),
            Item(_minimal ? "Show UI" : "Hide UI", "eye-slash", KeyOf("hideui"), ToggleMinimal, check: _minimal),
            new Separator(),
            Sub("Playback", "play-circle", [
                Sub("Speed", null, Rates.Select(s => (object)Item(s == 1f ? "Normal speed" : $"{s:0.##}×", null, null, () => SetRate(s), check: Math.Abs(_mp.Rate - s) < 0.01))),
                new Separator(),
                .. song ? [] : new object[] { Item("Repeat one", null, null, () => Settings.Set("playback.repeat", Settings.Str("playback.repeat") == "One" ? "Off" : "One"), check: Settings.Str("playback.repeat") == "One") },
                Item("Repeat all", null, null, () => Settings.Set("playback.repeat", Settings.Str("playback.repeat") == "All" ? "Off" : "All"), check: Settings.Str("playback.repeat") == "All"),
                Item("Shuffle", null, null, () => Settings.Set("playback.shuffle", !Settings.Bool("playback.shuffle")), check: Settings.Bool("playback.shuffle")),
                Item("Next frame", null, KeyOf("frame"), NextFrame, enabled: _index >= 0 && !_isAudio),
                Item("Previous frame", null, KeyOf("prevframe"), PreviousFrame, enabled: _index >= 0 && !_isAudio),
                Item("A-B loop", null, KeyOf("abloop"), ToggleAbLoop, check: _loopA >= 0, enabled: _index >= 0),
                Item("Intro ends here", null, null, MarkIntroEnd, enabled: !_isAudio && SeriesFolder != null),
                Item("Forget intro", null, null, () => { Library.Data.IntroEnds.Remove(SeriesFolder!); Library.Touch(); }, enabled: SeriesFolder is { } sf && Library.Data.IntroEnds.ContainsKey(sf)),
                Item("Save A-B clip…", null, null, SaveClip, enabled: _loopB > _loopA && _loopA >= 0 && CurrentPath is { } cp && !cp.Contains("://")),
                ChaptersMenu(),
                BookmarksMenu(),
                SleepMenu(null),
            ]),
            _isAudio ? Sub("Track", "music-note", TrackMenuItems(song)) : Sub("Video", "monitor", [
                Item("Fullscreen", null, KeyOf("fullscreen"), ToggleFullscreen, check: _fullscreen),
                Item("Take snapshot", null, KeyOf("snapshot"), Snapshot, enabled: _index >= 0 && !_isAudio),
                Sub("Aspect ratio", null, Settings.Find("video.aspect")!.Options.Select(o => (object)Item(o, null, null, () => Settings.Set("video.aspect", o), check: Settings.Str("video.aspect") == o))),
                Sub("Crop", null, Settings.Find("video.crop")!.Options.Select(o => (object)Item(o, null, null, () => Settings.Set("video.crop", o), check: Settings.Str("video.crop") == o))),
                Item("Reset 360° View", null, null, () => _view.Reset(), enabled: _is360),
                Item("Contact sheet…", null, null, MakeContactSheet, enabled: !_isAudio && CurrentPath is { } cs && !cs.Contains("://")),
                Sub("Deinterlace", null, new[] { "Automatic", "On", "Off" }.Select(o => (object)Item(o, null, null, () => Settings.Set("video.deint", o), check: Settings.Str("video.deint") == o))),
                // the GPU's own enhancements (NVIDIA RTX Video, Intel VSR), one click instead of Settings → Video
                Item("Super Resolution (RTX / Intel)", null, null, () => ToggleChoice("video.upscale", "Super Resolution", "Linear"), check: Settings.Str("video.upscale") == "Super Resolution"),
                Item("HDR from SDR (RTX Video HDR)", null, null, () => ToggleChoice("video.hdr", "Generate HDR from SDR", "Auto"), check: Settings.Str("video.hdr") == "Generate HDR from SDR"),
                Sub("Background", null, Settings.Find("ui.videobg")!.Options.Select(o => (object)Item(o, null, null, () => Settings.Set("ui.videobg", o), check: Settings.Str("ui.videobg") == o))),
            ]),
            Sub("Audio", "speaker-high", AudioMenuItems()),
            Sub("Subtitle", "subtitles", SubtitleMenuItems()),
            Item("Effects & filters", "sliders-horizontal", KeyOf("effects"), ToggleEffects),
            Item("Queue", "queue", KeyOf("queue"), ToggleQueue),
            Sub("Open media", "folder-open", [Item("Open file(s)", null, KeyOf("open"), OpenFiles), Item("Open folder", null, KeyOf("openfolder"), OpenFolder), Item("Open network stream", null, KeyOf("openstream"), OpenStream)]),
            Item("Control another player", "spotify-logo-duotone", null, () => { if (RemoteShown) CloseOtherPlayer(); else OpenOtherPlayer(); }, check: RemoteShown),
            new Separator(),
            Item("Quit Pylon", "sign-out", KeyOf("quit"), Quit),
        };
        if (song)
        {
            var playing = NowPlayingItems();
            if (LyricsPane.IsVisible && LyricsPane.LineAtMouse is { } line) playing.Insert(Math.Min(2, playing.Count), Item("Copy line", "copy", null, () => CopyText(line)));
            playing.Add(new Separator());
            playing.Add(Sub("More", "dots-three", items));
            ShowAtMouse(playing);
            e.Handled = true;
            return;
        }
        var cm = new ContextMenu { Placement = PlacementMode.MousePoint };
        var top = NowPlayingTop();
        if (top.Count > 0) top.Add(new Separator());
        foreach (var i in top.Concat(items)) cm.Items.Add(i);
        cm.IsOpen = true;
        e.Handled = true;
    }

    /// <summary>"Add to music": copies the songs into a music folder (off the UI thread: they can be big), then indexes them.</summary>
    public async void AddToMusic(List<string> files, string folder)
    {
        try
        {
            var n = await Task.Run(() => Library.CopyToMusic(files, folder));
            Osd(n > 0 ? L.F("Added to “{0}”", Path.GetFileName(folder.TrimEnd('\\')) is { Length: > 0 } name ? name : folder) : L.T("Already in that folder"), 3);
            if (n > 0) Library.IndexMusic(Dispatcher);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Osd(e.Message, 5); }
    }

    void ToggleChoice(string key, string on, string fallback)
    {
        var now = Settings.Str(key);
        if (now != on) { Settings.Set("app.before." + key, now); Settings.Set(key, on); }
        else Settings.Set(key, Settings.Str("app.before." + key) is { Length: > 0 } before ? before : fallback);
    }

    /// <summary>What a music listener reaches for: lyrics, playlists, the file itself.</summary>
    List<object> TrackMenuItems(bool more)
    {
        var path = CurrentPath;
        var local = path != null && !path.Contains("://");
        var playlists = PlaylistTargets(path);
        var lyrics = (MenuItem)LyricsMenu();
        if (more) while (lyrics.Items.Count > 0 && !Equals((lyrics.Items[0] as MenuItem)?.Header, L.T("Open lyrics file…"))) lyrics.Items.RemoveAt(0);
        List<object> items =
        [
            lyrics,
            .. more && _radio == null ? [] : RadioMenuItems(path),
            .. more ? [] : new object[] { Item("Visualization…", "waveform", null, () => VizPanel.Show(this, System.Windows.Controls.Primitives.PlacementMode.Center)) },
            Sub("Background", null, Settings.Find("ui.musicbg")!.Options.Select(o => (object)Item(o, null, null, () => Settings.Set("ui.musicbg", o), check: Settings.Str("ui.musicbg") == o))),
            .. Recognize.Possible ? new object[] { Item("Recognize song", null, null, () => RecognizeSong(path!), enabled: local) } : [],
            path == null ? Item("Add to playlist", null, null, () => { }, enabled: false) : Sub("Add to playlist", null, playlists),
            !local || !_isAudio ? Item("Add to music", null, null, () => { }, enabled: false)
                : Sub("Add to music", null, Library.MusicTargets().Select(d => (object)Item(d, "folder", null, () => AddToMusic([path!], d)))),
            .. more ? [] : new object[] { Item("Edit tags…", null, null, () => EditTags(path!), enabled: local && LibraryPanel.CanEditTags(path!)) },
            Item("Show in Explorer", null, null, () => Process.Start("explorer.exe", $"/select,\"{path}\""), enabled: local),
            .. more ? [] : new object[] { Item("Convert…", null, KeyOf("convert"), OpenConverter, enabled: local) },
        ];
        return items;
    }

    static readonly System.Text.RegularExpressions.Regex GenericTrack = new(@"^\S+ \d+( - \[[^\]]*\])?$");

    /// <summary>
    /// "Track 2 · AAC · stereo · 48 kHz · English": recordings (OBS, ShadowPlay) carry several unnamed tracks that libVLC
    /// only numbers; a real name from the file is kept.
    /// </summary>
    string AudioTrackName(PlayerTrack t)
    {
        if (t.Id < 0) return t.Name ?? L.T("Disable");
        var tracks = _mp.Media?.Tracks.Where(m => m.TrackType == TrackType.Audio).ToList() ?? [];
        var i = tracks.FindIndex(m => m.Id == t.Id);
        if (i < 0 || (t.Name is { Length: > 0 } n && !GenericTrack.IsMatch(n))) return t.Name ?? L.F("Track {0}", t.Id);
        var m = tracks[i];
        var a = m.Data.Audio;
        var codec = string.Concat(BitConverter.GetBytes(m.Codec).Select(b => (char)b)).Trim() switch
        {
            "mp4a" => "AAC", "a52" => "AC-3", "eac3" => "E-AC-3", "dts" => "DTS", "mlp" or "trhd" => "TrueHD", "mpga" or "mp3" => "MP3",
            "flac" => "FLAC", "opus" => "Opus", "vorb" => "Vorbis", "araw" or "s16l" or "s24l" or "fl32" => "PCM", var c => c.ToUpperInvariant(),
        };
        var parts = new List<string> { L.F("Track {0}", i + 1), codec };
        parts.Add(a.Channels switch { 1 => L.T("mono"), 2 => L.T("stereo"), 6 => "5.1", 8 => "7.1", 0 => "", var c => $"{c} ch" });
        if (a.Rate > 0) parts.Add($"{a.Rate / 1000.0:0.#} kHz");
        if (!string.IsNullOrWhiteSpace(m.Language)) parts.Add(m.Language!);
        if (!string.IsNullOrWhiteSpace(m.Description)) parts.Add(m.Description!);
        return string.Join("  ·  ", parts.Where(p => p.Length > 0));
    }

    List<object> AudioMenuItems()
    {
        var items = new List<object>();
        foreach (var t in _mp.AudioTrackDescription)
        {
            var id = t.Id;
            items.Add(Item(AudioTrackName(t), null, null, () => ChooseAudioTrack(id), check: _mp.AudioTrack == id));
        }
        if (items.Count == 0) items.Add(Item("No audio tracks", null, null, () => { }, enabled: false));
        items.Add(new Separator());
        items.Add(Sub("Output device", null, (Settings.AudioDevices?.Invoke() ?? []).Select(d => (object)Item(d, null, null, () => Settings.Set("audio.device", d), check: Settings.Str("audio.device") == d))));
        items.Add(Item("Mute", null, KeyOf("mute"), ToggleMute, check: _mp.Mute));
        items.Add(Item("Audio effects…", null, null, () => ShowEffects(video: false)));
        return items;
    }

    List<object> SubtitleMenuItems()
    {
        var items = new List<object>();
        foreach (var t in _mp.SpuDescription)
        {
            var id = t.Id;
            items.Add(Item(t.Name ?? L.F("Track {0}", id), null, null, () => ChooseSubtitleTrack(id), check: _mp.Spu == id));
        }
        if (items.Count > 0) items.Add(new Separator());
        items.Add(Item("Add subtitles…", "file-duotone", null, AddSubtitles, enabled: _index >= 0 && !_isAudio && CurrentPath?.Contains("://") == false));
        if (OnlineSubtitles.Possible) items.Add(Item("Find subtitles online…", "magnifying-glass", null, FindSubtitlesOnline, enabled: _index >= 0 && !_isAudio && CurrentPath?.Contains("://") == false));
        var local = _index >= 0 && !_isAudio && CurrentPath?.Contains("://") == false;
        items.Add(Item("Sync subtitles automatically", null, null, SyncSubtitles, enabled: local && SubText.Beside(CurrentPath!).Count > 0));
        if (local) items.Add(Sub("Second subtitle", null, SecondSubtitleItems()));
        items.Add(Item(_whisper != null ? "Stop subtitles from speech" : "Subtitles from speech…", "microphone-stage", null, SubtitlesFromSpeech, enabled: local || _whisper != null));
        items.Add(Item("Subtitle settings…", null, null, () => OpenSettings("Subtitles")));
        return items;
    }

    CancellationTokenSource? _syncing;

    /// <summary>Matches a subtitle file to the speech in the video (SubSync) and switches to the corrected copy.</summary>
    async void SyncSubtitles()
    {
        if (CurrentPath is not { } video) return;
        var files = SubText.Beside(video);
        var subs = files.Count == 1 ? files[0] : DialogWindow.Choose(this, "Sync subtitles automatically", "Which subtitles?", [.. files.Select(Path.GetFileName)!]) is var k and >= 0 ? files[k] : null;
        if (subs == null) return;
        _syncing?.Cancel();
        _syncing = new CancellationTokenSource();
        Osd(L.T("Listening to the dialogue…"), 60);
        var syncMeter = new Meter();
        SubSync.Result? r;
        try { r = await SubSync.FindAsync(video, subs, _mp.Length / 1000.0, new Progress<double>(p => OsdProgress(L.F("Listening to the dialogue… {0}%", (int)(p * 100)), p, syncMeter, 60)), _syncing.Token); }
        catch (OperationCanceledException) { return; }
        if (CurrentPath != video) return;
        if (r == null) { Osd(L.T("Couldn't match these subtitles to the speech"), 4); return; }
        if (Math.Abs(r.Offset) < 0.08 && r.Scale == 1) { Osd(L.T("These subtitles are already in sync"), 3); return; }
        string fixedFile;
        try { fixedFile = SubSync.WriteFixed(subs, r); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Osd(L.T("Couldn't save the corrected subtitles"), 3); return; }
        var list = Library.Data.Subtitles.TryGetValue(video, out var l) ? l : Library.Data.Subtitles[video] = [];
        list.Remove(subs);
        if (!list.Contains(fixedFile, StringComparer.OrdinalIgnoreCase)) list.Add(fixedFile);
        Library.Touch();
        _mp.AddSlave(MediaSlaveType.Subtitle, new Uri(fixedFile).AbsoluteUri, true);
        var speed = r.Scale == 1 ? "" : " · " + L.F("speed ×{0:0.###}", r.Scale);
        Osd(L.F("Subtitles moved by {0:+0.0;-0.0} s", r.Offset) + speed, 4);
    }

    async void FindSubtitlesOnline()
    {
        if (CurrentPath is not { } video || video.Contains("://")) return;
        Osd(L.T("Looking for subtitles…"), 10);
        List<OnlineSubtitles.Result> found;
        try { found = await OnlineSubtitles.SearchAsync(video, L.Code == "en" ? "en" : L.Code + ",en"); }
        catch (Exception e) when (e is System.Net.Http.HttpRequestException or TaskCanceledException or System.Text.Json.JsonException or KeyNotFoundException)
        {
            Osd(L.T("Couldn't reach OpenSubtitles"), 3);
            return;
        }
        Osd("", 0);
        if (found.Count == 0) { Osd(L.T("No subtitles found"), 3); return; }
        var pick = DialogWindow.Choose(this, "Find subtitles online", "✓ = made for exactly this file",
            [.. found.Select(r => $"{(r.HashMatch ? "✓  " : "")}{r.Language.ToUpperInvariant()}  ·  {r.Name}  ·  {r.Downloads:N0}")]);
        if (pick < 0 || CurrentPath != video) return;
        try
        {
            var sub = await OnlineSubtitles.DownloadAsync(found[pick], video);
            _mp.AddSlave(MediaSlaveType.Subtitle, new Uri(sub).AbsoluteUri, true);
            (Library.Data.Subtitles.TryGetValue(video, out var list) ? list : Library.Data.Subtitles[video] = []).Add(sub);
            Library.Touch();
            Osd(L.T("Subtitles added"), 2);
        }
        catch (Exception e) when (e is System.Net.Http.HttpRequestException or TaskCanceledException or IOException or UnauthorizedAccessException or System.Text.Json.JsonException or KeyNotFoundException)
        {
            Osd(L.T("Couldn't download the subtitles"), 3); // also when today's free downloads are used up
        }
    }

    void AddSubtitles()
    {
        if (CurrentPath is not { } video) return;
        if (DialogWindow.AddSubtitles(this, video) is not { } map) return;
        foreach (var (v, subs) in map) Library.Data.Subtitles[v] = subs;
        Library.Touch();
        foreach (var sub in map.GetValueOrDefault(video) ?? []) _mp.AddSlave(MediaSlaveType.Subtitle, new Uri(sub).AbsoluteUri, true);
    }

    void Audio_Click(object sender, RoutedEventArgs e) => ShowMenu(AudioBtn, AudioMenuItems().ToArray());
    void Subs_Click(object sender, RoutedEventArgs e) => ShowMenu(SubsBtn, SubtitleMenuItems().ToArray());

    void PSettings_Click(object sender, RoutedEventArgs e)
    {
        ShowMenu(PSettingsBtn, [
            .. Rates.Select(s => (object)Item(s == 1f ? "Normal speed" : $"{s:0.##}×", null, null, () => SetRate(s), check: Math.Abs(_mp.Rate - s) < 0.01)),
            new Separator(),
            Item("Effects & filters", "sliders-horizontal-duotone", KeyOf("effects"), ToggleEffects),
            Item("Playback settings…", "gear-six-duotone", null, () => OpenSettings("Playback")),
        ]);
    }

    /// <summary>The rail's "+" button.</summary>
    public void ShowOpenMenu(FrameworkElement anchor) => ShowMenu(anchor,
        Item("Open file(s)", "file-duotone", KeyOf("open"), OpenFiles),
        Item("Open folder", "folder-duotone", KeyOf("openfolder"), OpenFolder),
        Item("Open network stream", "broadcast-duotone", KeyOf("openstream"), OpenStream));

    /// <summary>Opens a styled menu above the anchor (or below / beside it when the anchor sits in the top bar / rail).</summary>
    void ShowMenu(FrameworkElement anchor, params object[] items)
    {
        var below = !anchor.IsDescendantOf(ControlsBar);
        var cm = new ContextMenu
        {
            PlacementTarget = anchor,
            Placement = below ? (anchor.IsDescendantOf(Sidebar) ? PlacementMode.Right : PlacementMode.Bottom) : PlacementMode.Top,
            VerticalOffset = below ? 12 : -4,
        };
        if (cm.Placement == PlacementMode.Right) cm.HorizontalOffset = 10;
        else if (cm.Placement == PlacementMode.Bottom && anchor.TranslatePoint(new Point(), this).X is var x && x < 150)
            cm.HorizontalOffset = (Motion.IsShown(Sidebar) && Sidebar.Rail.Parent is FrameworkElement rail ? rail.ActualWidth : 0) + 12 - x;
        // it stays inside the window and scrolls (24 of its height is the shadow's margin)
        var top = anchor.TranslatePoint(new Point(), this).Y;
        var room = cm.Placement switch { PlacementMode.Top => top, PlacementMode.Bottom => ActualHeight - top - anchor.ActualHeight - 12, _ => ActualHeight - top } + 24 - 8;
        cm.MaxHeight = Math.Max(240, room);
        foreach (var i in items) cm.Items.Add(i);
        cm.IsOpen = true;
    }

    void Osd(string text, double seconds = 0) => Osd(text, seconds, null, null);

    /// <summary>A long operation in the corner: its name, a bar, and the speed and time left as <paramref name="meter"/> measures them.</summary>
    void OsdProgress(string text, double p, Meter meter, double seconds = 30) => Osd(text, seconds, Math.Clamp(p, 0, 1), meter.Line(p));

    void Osd(string text, double seconds, double? progress, string? detail)
    {
        if (!Settings.Bool("osd.enable")) return;
        OsdText.Text = StageOsdText.Text = text;
        OsdBar.Visibility = StageOsdBar.Visibility = progress == null ? Visibility.Collapsed : Visibility.Visible;
        OsdBar.Value = StageOsdBar.Value = progress ?? 0;
        OsdDetail.Text = StageOsdDetail.Text = detail ?? "";
        OsdDetail.Visibility = StageOsdDetail.Visibility = string.IsNullOrEmpty(detail) ? Visibility.Collapsed : Visibility.Visible;
        var osd = Video.IsVisible ? OsdBorder : StageOsd; // the overlay window only exists over video
        Motion.Set(osd == OsdBorder ? StageOsd : OsdBorder, OpacityProperty, 0);
        if (osd.Opacity < 0.05) Motion.Pop(osd, dy: -6, scale: 0.94, origin: new Point(1, 0)); // appears from its corner
        else Motion.Set(osd, OpacityProperty, 1);
        _osdTimer.Stop();
        _osdTimer.Interval = TimeSpan.FromSeconds(seconds > 0 ? seconds : Settings.Num("osd.time"));
        _osdTimer.Start();
    }

    int _flashGen;

    /// <summary>A round play / pause badge pops in the middle of the picture and dissolves while growing a little (YouTube / iOS).</summary>
    async void FlashPlayState(bool playing)
    {
        var (flash, icon) = Video.IsVisible ? (VideoFlash, VideoFlashIcon) : (StageFlash, StageFlashIcon);
        icon.Glyph = playing ? "play-fill" : "pause-fill";
        icon.Margin = new Thickness(playing ? 4 : 0, 0, 0, 0); // optical center of the triangle
        var gen = ++_flashGen;
        Motion.Pop(flash, scale: 0.72, spring: Spring.Snappy);
        await Task.Delay(420);
        if (gen != _flashGen || flash.RenderTransform is not TransformGroup { Children: [ScaleTransform s, ..] }) return;
        Motion.Animate(flash, OpacityProperty, 0, Spring.Smooth);
        Motion.Animate(s, ScaleTransform.ScaleXProperty, 1.25, Spring.Smooth);
        Motion.Animate(s, ScaleTransform.ScaleYProperty, 1.25, Spring.Smooth);
    }

    Window? _overlayWindow;

    /// <summary>
    /// LibVLCSharp shows its overlay window (OSD, fullscreen controls, corner mask) once the video host loads and only hides it
    /// on unload, so over music or the idle screen it lingered as an invisible, click-eating layer. Keep it in step with the video.
    /// </summary>
    void HookOverlayWindow()
    {
        _overlayWindow = Application.Current.Windows.OfType<Window>().FirstOrDefault(w => w.Title == "LibVLCSharp.WPF");
        if (_overlayWindow == null) return;
        _overlayWindow.IsVisibleChanged += (_, _) => { if (_overlayWindow.IsVisible != Video.IsVisible) Dispatcher.BeginInvoke(SyncOverlayWindow); };
        Video.IsVisibleChanged += (_, _) => SyncOverlayWindow();
        SyncOverlayWindow();
    }

    void SyncOverlayWindow()
    {
        if (_overlayWindow == null || _overlayWindow.Owner == null) return; // not set up by LibVLCSharp yet
        if (Video.IsVisible && !_overlayWindow.IsVisible) _overlayWindow.Show();
        else if (!Video.IsVisible && _overlayWindow.IsVisible) _overlayWindow.Hide();
    }

    static void KeepAwake(bool on) => SetThreadExecutionState(on ? 0x80000000u | 0x00000002u /*CONTINUOUS|DISPLAY_REQUIRED*/ : 0x80000000u);

    // ───────────────────────── native ─────────────────────────

    [StructLayout(LayoutKind.Sequential)] struct RECT { public int left, top, right, bottom; }
    [StructLayout(LayoutKind.Sequential)] struct MONITORINFO { public int cbSize; public RECT rcMonitor, rcWork; public uint dwFlags; }
    [StructLayout(LayoutKind.Sequential)] struct POINT { public int x, y; }
    [DllImport("user32.dll")] static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);
    [DllImport("user32.dll")] static extern IntPtr MonitorFromPoint(POINT pt, uint flags);
    [DllImport("user32.dll")] static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFO info);
    [DllImport("user32.dll")] static extern int GetSystemMetrics(int index);
    [DllImport("user32.dll")] static extern uint GetDoubleClickTime();
    [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr hwnd, int index);
    [DllImport("user32.dll")] static extern int SetWindowLong(IntPtr hwnd, int index, int value);
    [DllImport("kernel32.dll")] static extern uint SetThreadExecutionState(uint flags);
}
