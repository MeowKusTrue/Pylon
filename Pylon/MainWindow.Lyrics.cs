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

/// <summary>The player: lyrics (the pane, timing, looking them up ahead).</summary>
public partial class MainWindow
{
    // ───────── lyrics ─────────

    string? _lyricsFor;
    (string Title, string? Artist, string? Album, double Duration) _track;
    string _tags = "";
    long _clockMs, _clockStamp;
    long _lyricsRequest;
    CancellationTokenSource? _lyricsCancel, _prefetchCancel;
    string? _prefetchPath, _prefetchInterimPath;
    LyricsDoc? _prefetchInterim;
    Task<Lyrics.Result>? _prefetch;

    CancellationToken BeginLyricsRequest()
    {
        _lyricsRequest++;
        _lyricsCancel?.Cancel();
        _lyricsCancel?.Dispose();
        _lyricsCancel = new();
        return _lyricsCancel.Token;
    }

    void CancelLyricsWork(bool prefetch = true)
    {
        _lyricsRequest++;
        _lyricsCancel?.Cancel();
        _lyricsCancel?.Dispose();
        _lyricsCancel = null;
        if (prefetch)
        {
            _prefetchCancel?.Cancel(); _prefetchCancel?.Dispose(); _prefetchCancel = null;
            _prefetch = null; _prefetchPath = null;
        }
    }

    void Lyrics_Click(object sender, RoutedEventArgs e) => Settings.Set("ui.lyrics", !Settings.Bool("ui.lyrics"));

    void ApplyLyricsLayout()
    {
        var on = Settings.Bool("ui.lyrics") && _isAudio && _index >= 0 && !_mini;
        LyricsBtn.IsChecked = Settings.Bool("ui.lyrics");
        LyricsToolsBar.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        if (Motion.IsShown(LyricsPane) != on)
        {
            if (on)
            {
                LyricsPane.IsHitTestVisible = true;
                Motion.Relayout([ArtFrame, MusicCaption], () =>
                {
                    LyricsColumn.Width = new GridLength(1.5, GridUnitType.Star);
                    Motion.In(LyricsPane, dx: 24, spring: Spring.Snappy, animate: Motion.ByPointer);
                    MusicLayout_SizeChanged(MusicLayout, null!);
                }, Motion.ByPointer);
            }
            else
            {
                LyricsPane.IsHitTestVisible = false;
                Motion.Out(LyricsPane, () =>
                {
                    Motion.Relayout([ArtFrame, MusicCaption], () =>
                    {
                        LyricsPane.Visibility = Visibility.Collapsed;
                        LyricsColumn.Width = new GridLength(0);
                        MusicLayout_SizeChanged(MusicLayout, null!);
                    }, Motion.ByPointer && _isAudio && !_mini);
                }, dx: 24, spring: Spring.Snappy, animate: Motion.ByPointer && _isAudio && !_mini);
            }
            Dispatcher.BeginInvoke(() => MusicLayout_SizeChanged(MusicLayout, null!), DispatcherPriority.Loaded);
        }
        // every song's lyrics are looked up as it starts (with its real tags), shown or not: opening the panel, the
        // miniplayer or the remote then finds them there
        if (_isAudio && _index >= 0 && !_metaPending && CurrentPath is { } path && _lyricsFor != path) LoadLyrics(path);
    }

    async void LoadLyrics(string path, bool fresh = false)
    {
        var cancel = BeginLyricsRequest();
        var request = _lyricsRequest;
        var track = _track;
        var duration = LyricsDuration(path, track.Duration);
        try
        {
            _lyricsFor = path;
            LyricsPane.Clock ??= () => PlaybackClock() + LyricsOffset;
            LyricsPane.Length ??= () => _mp.Length / 1000.0;
            if (LyricsPane.Tag == null)
            {
                LyricsPane.Tag = true;
                LyricsPane.Seek += SeekLine;
            }
            if (path == _liveAddress) { LyricsPane.ShowMessage(L.T("No lyrics for live radio.")); return; }
            LyricsPane.ShowMessage(L.T("Looking for lyrics…"));
            var tags = Library.Data.Meta.GetValueOrDefault(path)?.SpotifyId is { } spotifyId ? _tags + "\nspotify:track:" + spotifyId : _tags;
            Lyrics.Result? result = null;
            if (!fresh && _prefetchPath == path && _prefetch is { } early)
            {
                if (_prefetchInterimPath == path && _prefetchInterim is { } soon && !ReferenceEquals(LyricsPane.Doc, soon)) LyricsPane.Show(soon);
                try { result = await early.WaitAsync(cancel); }
                catch (OperationCanceledException) when (!cancel.IsCancellationRequested) { }
                if (ReferenceEquals(_prefetch, early)) { _prefetch = null; _prefetchPath = null; }
            }
            cancel.ThrowIfCancellationRequested();
            if (request != _lyricsRequest || CurrentPath != path) return;
            if (result?.Document == null)
                result = await Lyrics.FindDetailedAsync(path, track.Title, track.Artist, track.Album, duration, tags, cancel,
                    doc => { if (request == _lyricsRequest && CurrentPath == path && !cancel.IsCancellationRequested && !ReferenceEquals(LyricsPane.Doc, doc)) LyricsPane.Show(doc); }, fresh);
            if (request != _lyricsRequest || CurrentPath != path || cancel.IsCancellationRequested) return;
            if (result.Document != null) { if (!ReferenceEquals(LyricsPane.Doc, result.Document)) LyricsPane.Show(result.Document); }
            else
            {
                LyricsPane.ShowMessage(Lyrics.Missing(result.ServiceFailed, !path.Contains("://")));
                LyricsPane.MessageActions(() => LoadLyrics(path, fresh: true), FindLyrics);
            }
        }
        catch (OperationCanceledException) { }
    }

    static double LyricsDuration(string path, double tagged) => Library.Data.Meta.GetValueOrDefault(path) is { DurationMs: > 0 } m ? m.DurationMs / 1000.0 : tagged;

    /// <summary>
    /// The next song's lyrics are looked up while this one plays (by its library tags), so they are there the moment it
    /// starts. A miss isn't kept: the song asks again with its real tags when it plays.
    /// </summary>
    void LyricsAhead()
    {
        if (NextIndex(+1) is not (>= 0 and var n) || n >= _queue.Count || _queue[n] is var next && _prefetchPath == next) return;
        if (Library.Data.Meta.GetValueOrDefault(next) is not { Title: { Length: > 0 } title } m) return; // untagged: looked up when it plays
        var seconds = m.DurationMs > 0 ? m.DurationMs / 1000.0 : (Library.HistoryOf(next)?.Length ?? 0) / 1000.0;
        _prefetchCancel?.Cancel();
        _prefetchCancel?.Dispose();
        _prefetchCancel = new();
        _prefetchPath = next;
        _prefetchInterim = null;
        _prefetchInterimPath = next;
        _prefetch = Lyrics.FindDetailedAsync(next, title, m.Artist, m.Album, seconds,
            m.SpotifyId is { } id ? "\nspotify:track:" + id : "", _prefetchCancel.Token,
            doc => { if (_prefetchInterimPath == next) _prefetchInterim = doc; });
    }

    /// <summary>Seconds this track's lyrics are moved ahead (Lyrics → Timing); negative = later.</summary>
    double LyricsOffset => CurrentPath is { } p ? Library.Data.LyricOffsets.GetValueOrDefault(p) : 0;

    string? NudgeKey => RemoteShown ? RemotePane.LyricsKey : CurrentPath;

    internal double LyricsClock() => PlaybackClock() + LyricsOffset;
    internal bool PlaysNow => _index >= 0 && _mp.IsPlaying;
    internal (string Title, string? Artist) LyricsTrack => (_track.Title, _track.Artist);
    internal LyricsDoc? LyricsDocNow => _isAudio && CurrentPath == _lyricsFor ? LyricsPane.Doc : null;

    /// <summary>The stage is Pylon's own (a track is loaded, also paused), as the player decides it (see RemoteShown).</summary>
    internal bool LyricsOwn => _index >= 0 && !_remoteForced;

    /// <summary>What the lyrics pane shows for the current track: its lyrics, or its message (looking, none, failed).</summary>
    internal object LyricsStateNow => !_isAudio ? Lyrics.Missing(false, false)
        : _lyricsFor != CurrentPath || LyricsPane.Doc == null && LyricsPane.Message.Length == 0 ? L.T("Looking for lyrics…")
        : (object?)LyricsPane.Doc ?? LyricsPane.Message;

    /// <summary>Seconds the recording runs longer (negative: shorter) than the original; 0 when none.</summary>
    internal double IntroGap => _lengthFor == CurrentPath && Math.Abs(_lengthGap) >= 1 ? _lengthGap : 0;
    internal static string GapLabel(double gap) => L.F(gap > 0 ? "Lyrics Later by {0} s (the recording's intro)" : "Lyrics Sooner by {0} s (the recording is shorter)", Math.Abs(gap).ToString("0.0"));
    internal void SeekLyrics(double s) => SeekTo((long)(s * 1000));
    internal void SeekLine(double s) => SeekLyrics(Math.Max(0, s - LyricsOffset));
    internal bool LyricsAudio => _isAudio;
    internal void ReloadOwnLyrics() { if (_isAudio && !_metaPending && CurrentPath is { } path) LoadLyrics(path, fresh: true); }

    internal uint? VizPid => !IsVisible || WindowState == WindowState.Minimized ? null
        : RemotePane.IsVisible ? RemotePane.TapPid
        : _isAudio && PlaysNow && (Spectrum.On || SceneView.On) ? 0u : null;

    public void OpenLyricsWindow()
    {
        if (Application.Current.Windows.OfType<LyricsOnlyWindow>().FirstOrDefault() is { } open) open.Activate();
        else new LyricsOnlyWindow(this).Show();
    }

    public void NudgeLyrics(double by, string? key = null)
    {
        if ((key ?? NudgeKey) is not { } p) return;
        var v = by == 0 ? 0 : Math.Round(Library.Data.LyricOffsets.GetValueOrDefault(p) + by, 2);
        if (v == 0) Library.Data.LyricOffsets.Remove(p); else Library.Data.LyricOffsets[p] = v;
        Library.Touch();
        Osd(L.F("Lyrics timing {0} s", v.ToString("+0.00;-0.00;0")));
    }

    internal void FindLyrics() => FindLyricsIn(this);

    internal async void FindLyricsIn(Window owner)
    {
        if (CurrentPath is not { } path) return;
        var guess = string.IsNullOrWhiteSpace(_track.Artist) ? _track.Title : $"{_track.Artist} - {_track.Title}";
        if (DialogWindow.AskName(owner, "Find Lyrics", "Artist - Title", "Search Spicy Lyrics and LRCLIB under another name.", "e.g., Daft Punk - Get Lucky", guess) is not { } q) return;
        if (CurrentPath != path) return;
        var track = _track;
        var dash = q.IndexOf(" - ", StringComparison.Ordinal);
        var (artist, title) = dash > 0 ? (q[..dash].Trim(), q[(dash + 3)..].Trim()) : ("", q.Trim());
        LyricsPane.ShowMessage(L.T("Looking for lyrics…"));
        if (owner == this && !Settings.Bool("ui.lyrics")) Settings.Set("ui.lyrics", true);
        var cancel = BeginLyricsRequest();
        _prefetchCancel?.Cancel();
        var request = _lyricsRequest;
        try
        {
            var result = await Lyrics.SearchDetailedAsync(track.Title, track.Artist, track.Album, LyricsDuration(path, track.Duration), artist, title, cancel, path);
            var doc = result.Document;
            if (request != _lyricsRequest || CurrentPath != path || cancel.IsCancellationRequested) return;
            if (doc != null) { Library.Data.LyricFiles.Remove(path); Library.Touch(); LyricsPane.Show(doc); }
            else
            {
                LyricsPane.ShowMessage(result.ServiceFailed ? L.T("Lyrics services could not be reached. Check your connection and try again.") : L.F("Nothing found for “{0}”.", q));
                LyricsPane.MessageActions(FindLyrics, FindLyrics);
            }
        }
        catch (OperationCanceledException) { }
    }

    void OpenLyricsFile() => OpenLyricsFileIn(this);

    internal void OpenLyricsFileIn(Window owner)
    {
        if (CurrentPath is not { } path) return;
        var dlg = new OpenFileDialog { Filter = L.T("Lyrics") + " (*.lrc;*.ttml)|*.lrc;*.ttml" };
        if (dlg.ShowDialog(owner) != true) return;
        if (CurrentPath != path) return;
        CancelLyricsWork();
        Library.Data.LyricFiles[path] = dlg.FileName;
        Library.Touch();
        _lyricsFor = null;
        if (owner == this && !Settings.Bool("ui.lyrics")) Settings.Set("ui.lyrics", true);
        else ApplyLyricsLayout();
    }

    object LyricsMenu()
    {
        var k = NudgeKey;
        var offset = k != null ? Library.Data.LyricOffsets.GetValueOrDefault(k) : 0;
        var line = RemoteShown ? null : LyricsPane.LineAtMouse;
        return Sub("Lyrics", null,
    [
        .. line != null ? new object[] { Item("Copy line", "copy", null, () => CopyText(line)), new Separator() } : [],
        Item("Show lyrics", null, null, () => Settings.Set("ui.lyrics", !Settings.Bool("ui.lyrics")), check: Settings.Bool("ui.lyrics")),
        Item("Find lyrics…", null, null, FindLyrics, enabled: CurrentPath != null),
        Item("Open lyrics file…", null, null, OpenLyricsFile, enabled: CurrentPath is { } p && !p.Contains("://")),
        Item("Lyrics only", null, KeyOf("lyricswindow"), OpenLyricsWindow),
        new Separator(),
        Item("Show lyrics sooner", null, null, () => NudgeLyrics(+0.25, k)),
        Item("Show lyrics later", null, null, () => NudgeLyrics(-0.25, k)),
        Item(L.F("Reset timing ({0} s)", offset.ToString("+0.00;-0.00;0")), null, null, () => NudgeLyrics(0, k), enabled: offset != 0),
        // the recording found isn't the original release: the likely fix is the difference in length (a clip's intro)
        .. IntroGap is var gap && gap != 0 && !RemoteShown ? new object[] { Item(GapLabel(gap), null, null, () => NudgeLyrics(-gap - LyricsOffset)) } : [],
    ]);
    }

    string? _lengthFor;
    double _lengthGap;

    /// <summary>
    /// A song found on the web by name is checked against the original's length (Spotify's) once it plays: when the
    /// recording runs longer or shorter, it's another release or a clip, and the word timing may be off by that much. A
    /// line says so and how to shift the lyrics; the Lyrics menu offers the difference itself.
    /// </summary>
    void CheckRecordingLength(long lengthMs)
    {
        if (_lengthFor == CurrentPath || lengthMs <= 0 || CurrentPath is not { } path) return;
        _lengthFor = path;
        _lengthGap = 0;
        if (!path.StartsWith("ytsearch://") || Library.Data.Meta.GetValueOrDefault(path) is not { DurationMs: > 0 } m) return;
        var gap = (lengthMs - m.DurationMs) / 1000.0;
        if (Math.Abs(gap) < 2.5) return;
        _lengthGap = gap;
        Osd(gap > 0 ? L.F("This recording is {0} s longer than the original. If the lyrics run early: Shift+G, or right-click → Lyrics.", Math.Round(gap))
                    : L.F("This recording is {0} s shorter than the original. If the lyrics run late: Shift+H, or right-click → Lyrics.", Math.Round(-gap)), 7);
    }

    /// <summary>libVLC reports time in steps; between them the lyrics clock runs on its own so the fill sweeps smoothly.</summary>
    double PlaybackClock()
    {
        var t = _mp.Time;
        var now = Stopwatch.GetTimestamp();
        if (t != _clockMs) { _clockMs = t; _clockStamp = now; }
        var ahead = _mp.IsPlaying ? Math.Min(0.5, (now - _clockStamp) / (double)Stopwatch.Frequency * _mp.Rate) : 0;
        return t / 1000.0 + ahead;
    }
}
