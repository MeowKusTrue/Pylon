using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Windows.Media.Control;

namespace Pylon;

/// <summary>
/// Spotify playlists, albums and tracks in Pylon. Signed in to Spotify, the whole list comes from its Web API (every track,
/// its cover, ISRC and album); without an account Spotify's public embed page gives the first 50, and Deezer fills in
/// covers and ISRCs in the background. Songs already in the library play from disk, the rest from YouTube Music (the
/// official release, found by ISRC). The list remembers its link, so it follows the Spotify one (see <see cref="SyncAsync"/>).
/// </summary>
public static class SpotifyImport
{
    public record Track(string Title, string Artist, long DurationMs, string Id, string? Isrc = null, string? Art = null, string? Album = null);

    /// <summary>A Spotify list as read: its tracks, its cover's address, and whether only part of it could be read.</summary>
    public record ImportedList(string Name, List<Track> Tracks, string? Cover, bool Partial);

    static readonly Regex Link = new(@"open\.spotify\.com/(?:intl-[a-z-]+/)?(playlist|album|track)/([A-Za-z0-9]{22})", RegexOptions.Compiled);
    static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(20), DefaultRequestHeaders = { { "User-Agent", "Mozilla/5.0 (Windows NT 10.0; Win64; x64) Pylon" } } };

    public static bool IsLink(string text) => Link.IsMatch(text);

    /// <summary>The list behind a link; null when it can't be read (private, gone, no connection).</summary>
    public static async Task<ImportedList?> ReadAsync(string url)
    {
        if (Link.Match(url) is not { Success: true } m) return null;
        var (kind, id) = (m.Groups[1].Value, m.Groups[2].Value);
        if (SpotifyApi.SignedIn && await ReadWebApiAsync(kind, id) is { Tracks.Count: > 0 } full) return full;
        try
        {
            var html = await Http.GetStringAsync($"https://open.spotify.com/embed/{kind}/{id}");
            var json = Regex.Match(html, "<script id=\"__NEXT_DATA__\" type=\"application/json\">(.*?)</script>", RegexOptions.Singleline).Groups[1].Value;
            using var doc = JsonDocument.Parse(json);
            var entity = doc.RootElement.GetProperty("props").GetProperty("pageProps").GetProperty("state").GetProperty("data").GetProperty("entity");
            var name = entity.TryGetProperty("name", out var n) ? n.GetString() ?? "Spotify" : "Spotify";
            var cover = entity.TryGetProperty("coverArt", out var ca) && ca.TryGetProperty("sources", out var src) && src.GetArrayLength() > 0 ? Str(src[0], "url") : null;
            var tracks = new List<Track>();
            if (entity.TryGetProperty("trackList", out var list))
                foreach (var t in list.EnumerateArray())
                    tracks.Add(new Track(Str(t, "title"), Str(t, "subtitle").Replace(' ', ' '), t.TryGetProperty("duration", out var d) ? d.GetInt64() : 0, Str(t, "uri").Split(':').Last(),
                        Album: kind == "album" ? name : null, Art: kind == "album" ? cover : null));
            else // a single track
                tracks.Add(new Track(name, entity.TryGetProperty("artists", out var a) ? string.Join(", ", a.EnumerateArray().Select(x => Str(x, "name"))) : "",
                    entity.TryGetProperty("duration", out var d1) ? d1.GetInt64() : 0, id, Art: cover));
            tracks = [.. tracks.Where(t => t.Title.Length > 0)];
            // the embed page stops at 50: a playlist that long is most likely cut
            return new ImportedList(name, tracks, string.IsNullOrEmpty(cover) ? null : cover, kind == "playlist" && tracks.Count >= 50);
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException or KeyNotFoundException or InvalidOperationException) { return null; }
    }

    /// <summary>
    /// The whole list as the signed-in user, 100 tracks a page. Null when Spotify refuses (its own editorial playlists are
    /// closed to apps in development mode): the embed page is tried then.
    /// </summary>
    static async Task<ImportedList?> ReadWebApiAsync(string kind, string id)
    {
        static string? Image(JsonElement owner) => owner.TryGetProperty("images", out var im) && im.ValueKind == JsonValueKind.Array && im.GetArrayLength() > 0
            ? Str(im.EnumerateArray().OrderBy(i => Math.Abs((i.TryGetProperty("width", out var w) && w.ValueKind == JsonValueKind.Number ? w.GetInt32() : 640) - 300)).First(), "url") : null;
        static string Artists(JsonElement t) => t.TryGetProperty("artists", out var a) ? string.Join(", ", a.EnumerateArray().Select(x => Str(x, "name"))) : "";
        static Track? FromTrack(JsonElement t, string? album = null, string? art = null)
        {
            if (t.ValueKind != JsonValueKind.Object || Str(t, "id") is not { Length: > 0 } tid) return null; // local files and removed tracks have none
            var al = t.TryGetProperty("album", out var alb) ? alb : default;
            return new Track(Str(t, "name"), Artists(t), t.TryGetProperty("duration_ms", out var d) ? d.GetInt64() : 0, tid,
                t.TryGetProperty("external_ids", out var x) ? Str(x, "isrc") is { Length: > 0 } i ? i : null : null,
                art ?? (al.ValueKind == JsonValueKind.Object ? Image(al) : null), album ?? (al.ValueKind == JsonValueKind.Object ? Str(al, "name") : null));
        }
        switch (kind)
        {
            case "track":
                using (var t = await SpotifyApi.GetAsync($"tracks/{id}"))
                    return t != null && FromTrack(t.RootElement) is { } one ? new ImportedList(one.Title, [one], one.Art, false) : null;
            case "album":
            {
                using var a = await SpotifyApi.GetAsync($"albums/{id}");
                if (a == null) return null;
                var (name, art) = (Str(a.RootElement, "name"), Image(a.RootElement));
                var tracks = new List<Track>();
                for (var page = $"albums/{id}/tracks?limit=50"; page.Length > 0;)
                {
                    using var p = await SpotifyApi.GetAsync(page);
                    if (p == null) break;
                    foreach (var t in p.RootElement.GetProperty("items").EnumerateArray()) if (FromTrack(t, name, art) is { } tr) tracks.Add(tr);
                    page = Str(p.RootElement, "next");
                }
                return new ImportedList(name, tracks, art, false);
            }
            default:
            {
                using var head = await SpotifyApi.GetAsync($"playlists/{id}?fields=name,images");
                if (head == null) return null;
                var (name, art) = (Str(head.RootElement, "name"), Image(head.RootElement));
                var tracks = new List<Track>();
                for (var page = $"playlists/{id}/tracks?limit=100&fields=next,items(track(id,name,duration_ms,external_ids(isrc),artists(name),album(name,images)))"; page.Length > 0;)
                {
                    using var p = await SpotifyApi.GetAsync(page);
                    if (p == null) break;
                    foreach (var it in p.RootElement.GetProperty("items").EnumerateArray())
                        if (it.TryGetProperty("track", out var t) && FromTrack(t) is { } tr) tracks.Add(tr);
                    page = Str(p.RootElement, "next");
                }
                return new ImportedList(name, tracks, art, false);
            }
        }
    }

    static string Str(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";

    /// <summary>
    /// Where each track plays from: a library file with the same title and artist, else YouTube (found when it plays).
    /// Title, artist, album, cover, ISRC, length and Spotify id go into the library index: lists show names and covers, the
    /// YouTube search finds the official release, and lyrics come by exact id.
    /// </summary>
    public static List<string> Resolve(List<Track> tracks)
    {
        var items = new List<string>();
        foreach (var t in tracks)
        {
            var file = Library.FindSong(t.Title, t.Artist, t.DurationMs, t.Isrc);
            var item = file ?? "ytsearch://" + Uri.EscapeDataString($"{t.Artist} - {t.Title}");
            if (file != null) Library.Data.Meta[file].SpotifyId = t.Id is { Length: > 0 } ? t.Id : Library.Data.Meta[file].SpotifyId;
            else
            {
                var meta = Library.Data.Meta.GetValueOrDefault(item) ?? new TrackMeta(); // a known song keeps what was found for it (its YouTube video)
                (meta.Title, meta.Artist) = (t.Title, t.Artist);
                if (t.Id.Length > 0) meta.SpotifyId = t.Id; // a radio song (YouTube Music) has no Spotify id
                meta.Album = t.Album ?? meta.Album;
                meta.Art = t.Art ?? meta.Art;
                meta.Isrc = t.Isrc ?? meta.Isrc;
                if (t.DurationMs > 0) meta.DurationMs = t.DurationMs;
                Library.Data.Meta[item] = meta;
            }
            items.Add(item);
        }
        Library.Touch();
        return items;
    }

    /// <summary>
    /// What the embed page doesn't give: each song's cover and ISRC, from Deezer (free, no key), a few a second in the
    /// background. <paramref name="changed"/> runs on the UI thread now and then so lists redraw.
    /// </summary>
    public static async Task EnrichAsync(IEnumerable<string> items, Action changed)
    {
        var todo = items.Where(i => i.StartsWith("ytsearch://") && Library.Data.Meta.GetValueOrDefault(i) is { } m && (m.Art == null || m.Isrc == null)).Distinct().ToList();
        var n = 0;
        foreach (var item in todo)
        {
            if (Library.Data.Meta.GetValueOrDefault(item) is not { Title: { } title, Artist: { } artist } meta) continue;
            if (await Deezer.FindAsync(title, artist, meta.DurationMs / 1000.0) is { } hit)
            {
                if (meta.Art == null && hit.Cover != null) { meta.Art = hit.Cover; Library.ForgetThumb(item); }
                meta.Isrc ??= hit.Isrc;
                meta.Album ??= hit.Album;
            }
            if (++n % 10 == 0) changed();
            await Task.Delay(150); // Deezer allows 50 requests in 5 s
        }
        if (n % 10 != 0) changed();
    }

    /// <summary>A list's cover, saved with the profile (its address on Spotify's servers changes with the list).</summary>
    public static async Task<string?> SaveCoverAsync(string? url)
    {
        if (string.IsNullOrEmpty(url)) return null;
        try
        {
            var dir = Path.Combine(Library.Dir, "covers");
            Directory.CreateDirectory(dir);
            var file = Path.Combine(dir, "spotify-" + Convert.ToHexString(System.Security.Cryptography.SHA1.HashData(System.Text.Encoding.UTF8.GetBytes(url)))[..16] + ".jpg");
            if (!File.Exists(file)) await File.WriteAllBytesAsync(file, await Http.GetByteArrayAsync(url));
            return file;
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or IOException) { return null; }
    }

    /// <summary>
    /// Follows the Spotify list a playlist came from: songs added there are added here in the same order, removed ones go.
    /// Returns how many came and went; null when the list couldn't be read (then it stays as it is).
    /// </summary>
    public static async Task<(int Added, int Removed)?> SyncAsync(Playlist p)
    {
        if (p.Source is not { } link || await ReadAsync(link) is not { Tracks.Count: > 0 } list) return null;
        if (list.Partial && p.Items.Count > list.Tracks.Count) return null; // signed out since: a shorter page isn't the list shrinking
        var items = Resolve(list.Tracks);
        var added = items.Except(p.Items).Count();
        var removed = p.Items.Except(items).Count();
        p.LastSync = DateTime.UtcNow;
        if (added + removed > 0 || !p.Items.SequenceEqual(items)) p.Items = items;
        if (p.Thumb == null || !File.Exists(p.Thumb)) p.Thumb = await SaveCoverAsync(list.Cover) ?? p.Thumb;
        return (added, removed);
    }
}

/// <summary>Deezer's free search: a song's ISRC, album and cover by its name, checked by artist and length.</summary>
public static class Deezer
{
    static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(10) };

    public record Hit(string? Isrc, string? Cover, string? Album, double Seconds);

    public static async Task<Hit?> FindAsync(string title, string artist, double seconds, CancellationToken cancel = default)
    {
        var main = artist.Split(',')[0].Trim();
        // the strict form (artist:"…" track:"…") finds nothing for names with an apostrophe ("Plain White T's"): plain words too
        foreach (var q in new[] { $"artist:\"{main}\" track:\"{title}\"", $"{main} {title}" })
        {
            try
            {
                using var doc = JsonDocument.Parse(await Http.GetStringAsync("https://api.deezer.com/search?limit=10&q=" + Uri.EscapeDataString(q), cancel));
                if (!doc.RootElement.TryGetProperty("data", out var data)) continue;
                var best = data.EnumerateArray()
                    .Where(e => e.TryGetProperty("artist", out var a) && Covers.Same(a.TryGetProperty("name", out var an) ? an.GetString() : null, main))
                    .Select(e => (e, off: seconds > 0 && e.TryGetProperty("duration", out var d) ? Math.Abs(d.GetDouble() - seconds) : 0))
                    .Where(x => x.off <= 4).OrderBy(x => x.off).Select(x => x.e).FirstOrDefault();
                if (best.ValueKind != JsonValueKind.Object) continue;
                var album = best.TryGetProperty("album", out var al) ? al : default;
                return new Hit(best.TryGetProperty("isrc", out var i) ? i.GetString() : null,
                    album.ValueKind == JsonValueKind.Object && album.TryGetProperty("cover_medium", out var c) ? c.GetString() : null,
                    album.ValueKind == JsonValueKind.Object && album.TryGetProperty("title", out var t) ? t.GetString() : null,
                    best.TryGetProperty("duration", out var du) ? du.GetDouble() : 0);
            }
            catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException or InvalidOperationException) { return null; }
        }
        return null;
    }
}

/// <summary>
/// "Lyrics only": a window with the Spicy-style lyrics of what plays: Pylon itself (the lyrics pane's text and clock), or
/// another app through Windows' media sessions (what the volume flyout shows). Auto follows whichever plays; a click on a
/// line seeks the source.
/// </summary>
public sealed class LyricsOnlyWindow : Window
{
    GlobalSystemMediaTransportControlsSession? _session;
    GlobalSystemMediaTransportControlsSessionManager? _manager;
    readonly MainWindow _main;
    readonly LyricsView _lyrics = new();
    readonly Image _cover = new() { Width = 56, Height = 56, Stretch = Stretch.UniformToFill };
    readonly TextBlock _title = new() { FontSize = 17, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis };
    readonly TextBlock _artist = new() { FontSize = 13, TextTrimming = TextTrimming.CharacterEllipsis };
    readonly ToggleButton _pin;
    readonly bool _glass = Opac < 1;
    readonly Backdrop _back = new();
    readonly System.Windows.Shapes.Rectangle _shade = new();
    readonly Grid _layer = new() { Background = Brushes.Black };
    readonly Image _bigCover = new() { Stretch = Stretch.UniformToFill };
    readonly Border _bigArt = new() { CornerRadius = new CornerRadius(14), Background = new SolidColorBrush(Color.FromRgb(0x22, 0x22, 0x22)), HorizontalAlignment = HorizontalAlignment.Center, Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 40, ShadowDepth = 10, Direction = 270, Opacity = 0.55 } };
    readonly TextBlock _stageLine = new() { FontSize = 15, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis, TextAlignment = TextAlignment.Center, Margin = new Thickness(0, 14, 0, 0) };
    readonly DockPanel _side = new() { Margin = new Thickness(20, 16, 20, 8) };
    readonly StackPanel _stage = new() { Margin = new Thickness(24, 28, 24, 8) };
    readonly StackPanel _controls = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 22), Opacity = 0, IsHitTestVisible = false };
    readonly StackPanel _winBtns = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(8, 0, 0, 0), Opacity = 0, IsHitTestVisible = false };
    readonly StackPanel _tools = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 14, 12, 0) };
    Button _play = null!;
    readonly DispatcherTimer _hover;
    Point _lastPos;
    DateTime _moved;
    bool _full;
    readonly Button _source = new() { Height = 30, Padding = new Thickness(12, 0, 12, 0), Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
    string? _for, _key;
    object? _shown;
    bool _own;
    double _position, _rate = 1;          // seconds at _at
    DateTime _at;
    bool _playing, _busy, _again;
    DateTimeOffset _updated;
    GlobalSystemMediaTransportControlsSession? _hooked;
    WindowState _before;
    readonly DispatcherTimer _poll;

    static double Opac => Settings.Num("lyricswin.opacity") is var o && o > 0 ? Math.Clamp(o, 0.2, 1) : 1;
    static string Look => Settings.Str("lyricswin.look") is var l && l is "live" or "stage" ? l : "spicy";
    static string Source => Settings.Str("lyricswin.source") is { Length: > 0 } s ? s : "auto";
    double Offset => _key != null ? Library.Data.LyricOffsets.GetValueOrDefault(_key) : 0;
    double Now => _position + (_playing ? (DateTime.UtcNow - _at).TotalSeconds * _rate : 0);

    public LyricsOnlyWindow(MainWindow owner)
    {
        _main = owner;
        EventHandler close = (_, _) => Close();
        owner.Closed += close;
        Title = L.T("Lyrics only");
        Width = 560;
        Height = 760;
        var b = Settings.Str("lyricswin.bounds").Split(',').Select(x => double.TryParse(x, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var v) ? v : double.NaN).ToArray();
        if (b.Length == 5 && !b.Any(double.IsNaN) && Rect.Intersect(new Rect(b[0], b[1], b[2], b[3]), new Rect(SystemParameters.VirtualScreenLeft, SystemParameters.VirtualScreenTop, SystemParameters.VirtualScreenWidth, SystemParameters.VirtualScreenHeight)) is { Width: >= 50, Height: >= 50 })
        {
            (WindowStartupLocation, Left, Top, Width, Height) = (WindowStartupLocation.Manual, b[0], b[1], b[2], b[3]);
            if (b[4] == 1) WindowState = WindowState.Maximized;
        }
        Topmost = Settings.Bool("lyricswin.ontop");
        FontFamily = (FontFamily)Application.Current.FindResource("Inter");
        if (_glass)
        {
            AllowsTransparency = true;
            WindowStyle = WindowStyle.None;
            Background = Brushes.Transparent;
            System.Windows.Shell.WindowChrome.SetWindowChrome(this, new System.Windows.Shell.WindowChrome { CaptionHeight = 36, ResizeBorderThickness = new Thickness(6), GlassFrameThickness = new Thickness(0), CornerRadius = new CornerRadius(0), UseAeroCaptionButtons = false });
        }
        else SetResourceReference(BackgroundProperty, "StageBg");
        static SolidColorBrush White(byte a) => new(Color.FromArgb(a, 255, 255, 255));
        (Resources["FgA0"], Resources["FgA1"], Resources["FgA2"], Resources["FgA3"], Resources["Hover"]) = (White(245), White(204), White(179), White(128), White(36));
        _title.SetResourceReference(TextBlock.ForegroundProperty, "FgA0");
        _artist.SetResourceReference(TextBlock.ForegroundProperty, "FgA2");
        _stageLine.SetResourceReference(TextBlock.ForegroundProperty, "FgA0");
        _source.SetResourceReference(StyleProperty, "SecondaryButton");
        _source.Click += (_, _) => _ = ShowMenu();
        var art = new Border { CornerRadius = new CornerRadius(8), ClipToBounds = true, Child = _cover, Margin = new Thickness(0, 0, 14, 0) };
        DockPanel.SetDock(art, Dock.Left);
        _pin = new ToggleButton { Style = (Style)Application.Current.FindResource("IconButton"), Tag = "push-pin", Padding = new Thickness(3, 2, 3, 2), ToolTip = L.T("Keep window above other windows"), IsChecked = Topmost, VerticalAlignment = VerticalAlignment.Center };
        _pin.Click += (_, _) => { Topmost = _pin.IsChecked == true; Settings.Set("lyricswin.ontop", Topmost); };
        _pin.Margin = new Thickness(6, 0, 0, 0);
        Button Small(string glyph, string tip, Action click)
        {
            var b = new Button { Style = (Style)Application.Current.FindResource("IconButton"), Tag = glyph, Padding = new Thickness(3, 2, 3, 2), Margin = new Thickness(6, 0, 0, 0), ToolTip = L.T(tip), VerticalAlignment = VerticalAlignment.Center };
            b.Click += (_, _) => click();
            return b;
        }
        Button Round(string glyph, double size, Action click)
        {
            var b = new Button { Style = (Style)Application.Current.FindResource("RoundIconButton"), Tag = glyph, Width = size, Height = size, Padding = new Thickness(size * 0.3), Margin = new Thickness(6, 0, 6, 0) };
            b.Click += (_, _) => click();
            return b;
        }
        _winBtns.Children.Add(Small("minus", "Minimize", () => WindowState = WindowState.Minimized));
        _winBtns.Children.Add(Small("x", "Close", Close));
        _winBtns.Visibility = _glass ? Visibility.Visible : Visibility.Collapsed;
        _tools.Children.Add(LyricsTools.StyleButton());
        _tools.Children.Add(_pin);
        _tools.Children.Add(_source);
        _tools.Children.Add(_winBtns);
        System.Windows.Shell.WindowChrome.SetIsHitTestVisibleInChrome(_tools, true);
        _side.Margin = new Thickness(20, 16, _glass ? 270 : 200, 8);
        _side.Children.Add(art);
        _side.Children.Add(new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { _title, _artist } });
        _bigArt.Child = new Border { CornerRadius = new CornerRadius(14), ClipToBounds = true, Child = _bigCover };
        _stage.Children.Add(_bigArt);
        _stage.Children.Add(_stageLine);
        _controls.Children.Add(Round("skip-back-fill", 38, () => Skip(false)));
        _controls.Children.Add(_play = Round("play-fill", 46, TogglePlay));
        _controls.Children.Add(Round("skip-forward-fill", 38, () => Skip(true)));
        _layer.Children.Add(_back);
        _layer.Children.Add(_shade);
        _layer.Opacity = Opac;
        var ui = new Grid { RowDefinitions = { new RowDefinition { Height = GridLength.Auto }, new RowDefinition() } };
        ui.Children.Add(_side);
        ui.Children.Add(_stage);
        Grid.SetRow(_lyrics, 1);
        ui.Children.Add(_lyrics);
        Content = new Grid { Children = { _layer, ui, _controls, _tools } };
        ApplyLook();
        SizeChanged += (_, _) => _bigArt.Width = _bigArt.Height = Math.Clamp(ActualHeight * 0.24, 110, 260);
        _lyrics.Clock = () => _own ? _main.LyricsClock() : Now + Offset;
        PreviewKeyDown += (_, e) =>
        {
            var a = Hotkeys.Match(Hotkeys.FromEvent(e));
            if (e.Key == Key.F11 || e.Key == Key.Escape && _full) ToggleFullscreen();
            else if (a is { Id: "play" }) TogglePlay();
            else if (_key != null && a is { Id: "lyricslater" or "lyricssooner" }) _main.NudgeLyrics(a.Id == "lyricssooner" ? +0.25 : -0.25, _key);
            else return;
            e.Handled = true;
        };
        MouseDoubleClick += (_, e) => { if (e.ChangedButton == MouseButton.Left && !_controls.IsMouseOver && !_tools.IsMouseOver) ToggleFullscreen(); };
        MouseRightButtonUp += (_, e) => { e.Handled = true; _ = ShowMenu(); };
        _lyrics.Seek += s =>
        {
            if (_own) { _main.SeekLyrics(s); return; }
            s -= Offset;
            (_position, _at) = (s, DateTime.UtcNow);
            _ = _session?.TryChangePlaybackPositionAsync(TimeSpan.FromSeconds(s).Ticks);
        };
        _poll = new DispatcherTimer(TimeSpan.FromSeconds(1), DispatcherPriority.Background, async (_, _) => await Refresh(), Dispatcher);
        _hover = new DispatcherTimer(TimeSpan.FromMilliseconds(150), DispatcherPriority.Background, (_, _) => HoverTick(), Dispatcher);
        Closing += (_, _) =>
        {
            var r = WindowState == WindowState.Normal && !_full ? new Rect(Left, Top, Width, Height) : RestoreBounds;
            var max = (_full ? _before : WindowState) == WindowState.Maximized ? 1 : 0;
            if (!r.IsEmpty) Settings.Set("lyricswin.bounds", FormattableString.Invariant($"{r.Left},{r.Top},{r.Width},{r.Height},{max}"));
        };
        Closed += (_, _) => { _poll.Stop(); _hover.Stop(); Hook(null); owner.Closed -= close; };
        // a dark title bar to match (Windows 10 2004+ / 11)
        SourceInitialized += (_, _) =>
        {
            var dark = ThemeManager.IsLight ? 0 : 1;
            DwmSetWindowAttribute(new System.Windows.Interop.WindowInteropHelper(this).Handle, 20, ref dark, sizeof(int));
        };
        Loaded += async (_, _) => await Refresh();
    }

    [System.Runtime.InteropServices.DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    void ToggleFullscreen()
    {
        var full = !_full;
        if (full) _before = WindowState;
        _full = full;
        WindowState = WindowState.Normal;
        if (!_glass) WindowStyle = full ? WindowStyle.None : WindowStyle.SingleBorderWindow;
        WindowState = full ? WindowState.Maximized : _before;
    }

    void ApplyLook()
    {
        var look = Look;
        _back.Live = look == "live";
        _shade.Fill = new LinearGradientBrush(Color.FromArgb((byte)(look == "live" ? 0x60 : 0x78), 0, 0, 0), Color.FromArgb((byte)(look == "live" ? 0xA8 : 0xC8), 0, 0, 0), 90);
        _side.Visibility = look == "stage" ? Visibility.Collapsed : Visibility.Visible;
        _stage.Visibility = look == "stage" ? Visibility.Visible : Visibility.Collapsed;
        _lyrics.Center = look == "stage";
    }

    void SetOpacity(double o)
    {
        Settings.Set("lyricswin.opacity", o);
        if (o < 1 != _glass) { Close(); new LyricsOnlyWindow(_main).Show(); }
        else _layer.Opacity = o;
    }

    void Skip(bool next)
    {
        if (_own) { if (next) _main.Next(); else _main.Previous(); }
        else _ = next ? _session?.TrySkipNextAsync() : _session?.TrySkipPreviousAsync();
    }

    static void Fade(UIElement e, bool on)
    {
        if (e.IsHitTestVisible == on) return;
        e.IsHitTestVisible = on;
        e.BeginAnimation(OpacityProperty, new System.Windows.Media.Animation.DoubleAnimation(on ? 1 : 0, TimeSpan.FromMilliseconds(150)));
    }

    void HoverTick()
    {
        if (WindowState == WindowState.Minimized) return;
        var p = Mouse.GetPosition(this);
        var over = p.X >= 0 && p.Y >= 0 && p.X < ActualWidth && p.Y < ActualHeight;
        if (p != _lastPos) { _lastPos = p; _moved = DateTime.UtcNow; }
        Fade(_controls, over && (DateTime.UtcNow - _moved < TimeSpan.FromSeconds(1.5) || _controls.IsMouseOver));
        if (_glass) Fade(_winBtns, over);
        var tag = (_own ? _main.PlaysNow : _playing) ? "pause-fill" : "play-fill";
        if ((string)_play.Tag != tag) _play.Tag = tag;
    }

    void Hook(GlobalSystemMediaTransportControlsSession? s)
    {
        if (ReferenceEquals(s, _hooked)) return;
        try { if (s != null && _hooked != null && s.SourceAppUserModelId == _hooked.SourceAppUserModelId) return; }
        catch (System.Runtime.InteropServices.COMException) { }
        try { if (_hooked != null) { _hooked.TimelinePropertiesChanged -= Changed; _hooked.PlaybackInfoChanged -= Changed; _hooked.MediaPropertiesChanged -= Changed; } }
        catch (System.Runtime.InteropServices.COMException) { }
        _hooked = s;
        _updated = default;
        try { if (s != null) { s.TimelinePropertiesChanged += Changed; s.PlaybackInfoChanged += Changed; s.MediaPropertiesChanged += Changed; } }
        catch (System.Runtime.InteropServices.COMException) { }
    }

    void Changed<T>(GlobalSystemMediaTransportControlsSession s, T e) => Dispatcher.InvokeAsync(Refresh, DispatcherPriority.Background);

    void TogglePlay()
    {
        if (_own) { _main.TogglePlay(); return; }
        if (_session == null) return;
        (_position, _playing, _at) = (Now, !_playing, DateTime.UtcNow);
        _ = _session.TryTogglePlayPauseAsync();
    }

    async Task ShowMenu()
    {
        var menu = new ContextMenu { PlacementTarget = _source };
        var source = new MenuItem { Header = L.T("Lyrics source") };
        void Add(string header, string value)
        {
            var mi = new MenuItem { Header = header, IsChecked = Source == value };
            mi.Click += (_, _) => { Settings.Set("lyricswin.source", value); _ = Refresh(); };
            source.Items.Add(mi);
        }
        Add(L.T("Auto"), "auto");
        Add("Pylon", "pylon");
        try
        {
            _manager ??= await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
            foreach (var s in _manager.GetSessions().Where(s => !s.SourceAppUserModelId.Contains("Pylon", StringComparison.OrdinalIgnoreCase)))
                Add(RemoteView.AppName(s.SourceAppUserModelId), s.SourceAppUserModelId);
        }
        catch (Exception e) when (e is System.Runtime.InteropServices.COMException or InvalidOperationException or UnauthorizedAccessException) { }
        var top = new MenuItem { Header = L.T("Keep window above other windows"), IsChecked = Topmost };
        top.Click += (_, _) => { Topmost = !Topmost; _pin.IsChecked = Topmost; Settings.Set("lyricswin.ontop", Topmost); };
        var full = new MenuItem { Header = L.T("Fullscreen"), InputGestureText = "F11", IsChecked = _full };
        full.Click += (_, _) => ToggleFullscreen();
        var look = new MenuItem { Header = L.T("Look") };
        foreach (var (name, value) in new[] { (L.T("Spicy"), "spicy"), (L.T("Live"), "live"), (L.T("Stage"), "stage") })
        {
            var mi = new MenuItem { Header = name, IsChecked = Look == value };
            mi.Click += (_, _) => { Settings.Set("lyricswin.look", value); ApplyLook(); };
            look.Items.Add(mi);
        }
        var glass = new MenuItem { Header = L.T("Transparency") };
        foreach (var pct in new[] { 100, 85, 70, 50, 30 })
        {
            var mi = new MenuItem { Header = pct + " %", IsChecked = Math.Abs(Opac * 100 - pct) < 3 };
            mi.Click += (_, _) => SetOpacity(pct / 100.0);
            glass.Items.Add(mi);
        }
        menu.Items.Add(source);
        menu.Items.Add(look);
        menu.Items.Add(glass);
        menu.Items.Add(top);
        menu.Items.Add(full);
        menu.IsOpen = true;
    }

    void ShowLyrics(object state)
    {
        if (Equals(state, _shown)) return;
        _shown = state;
        if (state is LyricsDoc doc) _lyrics.Show(doc);
        else _lyrics.ShowMessage((string)state);
    }

    void ShowTrack(string title, string? artist, ImageSource? cover)
    {
        _title.Text = title;
        _artist.Text = artist ?? "";
        _stageLine.Text = string.IsNullOrEmpty(artist) ? title : title + " · " + artist;
        if (_cover.Source == cover) return;
        _cover.Source = _bigCover.Source = cover;
        _back.SetImage(cover);
        _lyrics.SetCover(cover as BitmapSource);
    }

    async Task Refresh()
    {
        if (_busy) { _again = true; return; }
        _busy = true;
        try { do { _again = false; await RefreshOnce(); } while (_again && _poll.IsEnabled); }
        finally { _busy = false; }
    }

    async Task RefreshOnce()
    {
        try
        {
            var src = Source;
            var own = src == "pylon" || src == "auto" && _main.PlaysNow;
            GlobalSystemMediaTransportControlsSession? session = null;
            if (!own)
            {
                _manager ??= await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
                session = src == "auto" ? RemoteView.Pick(_manager, _own ? null : _session?.SourceAppUserModelId)
                    : _manager.GetSessions().FirstOrDefault(s => s.SourceAppUserModelId == src);
                own = session == null && src == "auto" && _main.CurrentPath != null;
            }
            _own = own;
            _session = session;
            Hook(_poll.IsEnabled ? session : null);
            _source.Content = (src == "auto" ? L.T("Auto") + " · " : "") + (own ? "Pylon" : session != null ? RemoteView.AppName(session.SourceAppUserModelId) : src == "pylon" ? "Pylon" : "—");
            if (own)
            {
                _key = _main.CurrentPath;
                _for = "pylon:" + _key;
                if (_key == null) { ShowTrack("", null, null); ShowLyrics(L.T("Nothing is playing. Start a song in Pylon or another app.")); return; }
                var (title, artist) = _main.LyricsTrack;
                ShowTrack(title, artist, _main.ArtImage.Source);
                ShowLyrics((object?)_main.LyricsDocNow ?? L.T(_main.LyricsPane.Message == L.T("Looking for lyrics…") ? "Looking for lyrics…" : "No lyrics for this track."));
                return;
            }
            if (session == null) { _for = _key = null; ShowTrack("", null, null); ShowLyrics(L.T("Nothing is playing. Start a song in Pylon or another app.")); return; }
            var timeline = session.GetTimelineProperties();
            (_position, _playing, _rate) = RemoteView.Position(session, Now, ref _updated);
            _at = DateTime.UtcNow;
            var props = await session.TryGetMediaPropertiesAsync();
            if (string.IsNullOrWhiteSpace(props.Title)) { _for = _key = null; ShowTrack("", null, null); ShowLyrics(L.T("Nothing is playing. Start a song in Pylon or another app.")); return; }
            var key = $"{props.Artist}|{props.Title}";
            if (key == _for) return;
            (_for, _key) = (key, "remote://" + key);
            _updated = default;
            if (!_playing) _position = timeline.Position.TotalSeconds;
            var thumb = await Thumbnail(props);
            if (_for != key) return;
            ShowTrack(props.Title, props.Artist, thumb);
            ShowLyrics(L.T("Looking for lyrics…"));
            var length = await Duration(session, () => _for != key);
            if (_for != key) return;
            var doc = await Lyrics.FindAsync(_key, props.Title, props.Artist, props.AlbumTitle, length);
            if (_for != key) return;
            ShowLyrics((object?)doc ?? L.T("No lyrics for this track."));
        }
        catch (Exception e) when (e is System.Runtime.InteropServices.COMException or InvalidOperationException or UnauthorizedAccessException) { }
    }

    /// <summary>The track's length; right at a track change Windows often says 0 for a moment, so it is asked again for up to 2 s.</summary>
    internal static async Task<double> Duration(GlobalSystemMediaTransportControlsSession session, Func<bool> stale)
    {
        for (var i = 0; ; i++)
        {
            var t = session.GetTimelineProperties();
            var d = (t.EndTime - t.StartTime).TotalSeconds;
            if (d > 0 || i >= 10 || stale()) return d;
            await Task.Delay(200);
        }
    }

    internal static async Task<ImageSource?> Thumbnail(GlobalSystemMediaTransportControlsSessionMediaProperties props)
    {
        if (props.Thumbnail == null) return null;
        try
        {
            using var stream = (await props.Thumbnail.OpenReadAsync()).AsStreamForRead();
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.StreamSource = stream;
            bmp.EndInit();
            bmp.Freeze();
            return bmp;
        }
        catch (Exception e) when (e is System.IO.IOException or NotSupportedException or System.Runtime.InteropServices.COMException) { return null; }
    }
}
