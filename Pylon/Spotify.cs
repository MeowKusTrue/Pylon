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
    readonly string _bg = Bg;
    bool Alpha => _bg == "transparent";
    readonly System.Windows.Shapes.Rectangle _tint = new() { Fill = Brushes.Black, IsHitTestVisible = false };
    readonly System.Windows.Media.Effects.DropShadowEffect _shadow = new() { ShadowDepth = 0, BlurRadius = 10, Opacity = 0.7, Color = Colors.Black, RenderingBias = System.Windows.Media.Effects.RenderingBias.Performance };
    readonly DispatcherTimer _sample;
    IntPtr _hwnd;
    bool _dark;
    readonly Backdrop _back = new();
    readonly System.Windows.Shapes.Rectangle _shade = new();
    readonly Grid _layer = new() { Background = Brushes.Black };
    readonly Image _bigCover = new() { Stretch = Stretch.UniformToFill };
    readonly Border _bigArt = new() { CornerRadius = new CornerRadius(14), Background = new SolidColorBrush(Color.FromRgb(0x22, 0x22, 0x22)), HorizontalAlignment = HorizontalAlignment.Center, Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 40, ShadowDepth = 10, Direction = 270, Opacity = 0.55 } };
    readonly TextBlock _stageLine = new() { FontSize = 15, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis, TextAlignment = TextAlignment.Center, Margin = new Thickness(0, 14, 0, 0) };
    readonly DockPanel _side = new() { Margin = new Thickness(20, 16, 20, 8) };
    readonly StackPanel _stage = new() { Margin = new Thickness(24, 52, 24, 8) };
    readonly StackPanel _controls = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 16) };
    readonly System.Windows.Shapes.Rectangle _progFill = new() { Height = 3, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Left, Fill = Brushes.White, RadiusX = 1.5, RadiusY = 1.5 };
    readonly Grid _prog = new() { Height = 18, Margin = new Thickness(10, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center, Background = Brushes.Transparent, Cursor = Cursors.Hand };
    readonly SceneView _viz = new() { Opacity = SceneView.Brightness };
    readonly SceneView _blobs = new() { ForceStyle = "Liquid", MaxFps = 30, Opacity = 0.9 };
    readonly System.Windows.Shapes.Rectangle _grad = new() { IsHitTestVisible = false };
    readonly TextBlock _elapsed = new() { FontSize = 12, VerticalAlignment = VerticalAlignment.Center, MinWidth = 36 };
    readonly TextBlock _total = new() { FontSize = 12, VerticalAlignment = VerticalAlignment.Center, TextAlignment = TextAlignment.Right, MinWidth = 36 };
    readonly ToggleButton _shuffle, _repeat, _mute;
    readonly VolumeBar _vol = new() { VerticalAlignment = VerticalAlignment.Center };
    readonly StackPanel _volBox = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 24, 16) };
    Color _c1, _c2;
    string? _proc;
    bool _spotify, _webVol, _tapped, _compact, _fewer, _mini;
    double _dur;
    uint _pid;
    long _audioAt, _ctlAt;
    double _muteWas;
    readonly Grid _strip = new() { Height = 130, VerticalAlignment = VerticalAlignment.Bottom, Opacity = 0, IsHitTestVisible = false, Background = new LinearGradientBrush(Color.FromArgb(0, 0, 0, 0), Color.FromArgb(153, 0, 0, 0), 90) };
    readonly Border _root = new();
    Popup? _menu;
    readonly StackPanel _winBtns = new() { Orientation = Orientation.Horizontal, Opacity = 0, IsHitTestVisible = false };
    readonly StackPanel _tools = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 14, 16, 0) };
    Button _play = null!;
    readonly DispatcherTimer _hover;
    bool _full;
    readonly Button _source = new() { Height = 30, Padding = new Thickness(12, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center };
    string? _for, _key;
    CancellationTokenSource? _lyricsCts;

    void CancelLyrics() { _lyricsCts?.Cancel(); _lyricsCts?.Dispose(); _lyricsCts = null; }
    object? _shown;
    bool _own, _shownActions;
    (bool Shuffle, Windows.Media.MediaPlaybackAutoRepeatMode? Repeat, bool CanShuffle, bool CanRepeat) _ctl;
    double _position, _rate = 1;          // seconds at _at
    DateTime _at;
    bool _playing, _busy, _again;
    DateTimeOffset _updated;
    GlobalSystemMediaTransportControlsSession? _hooked;
    WindowState _before;
    readonly DispatcherTimer _poll;

    // an old "lyricswin.opacity" below 100 % was the see-through window: it becomes the transparent background
    static string Bg
    {
        get
        {
            var b = Settings.Str("lyricswin.bg");
            if (b is not ("cover" or "acrylic" or "transparent")) b = Settings.Num("lyricswin.opacity") is > 0 and < 1 ? "transparent" : "cover";
            return b == "acrylic" && Environment.OSVersion.Version.Build < 22621 ? "transparent" : b;
        }
    }
    static double Tint => Settings.Str("lyricswin.tint") is { Length: > 0 } ? Math.Clamp(Settings.Num("lyricswin.tint"), 0, 0.6) : 0.25;
    static double BlurPct => Settings.Str("lyricswin.blur") is { Length: > 0 } ? Math.Clamp(Settings.Num("lyricswin.blur"), 0, 100) : 60;
    static bool Mini => Settings.Str("lyricswin.showlyrics") == "false";
    double TintMix(double tint, double blur) => _bg == "acrylic" ? Math.Clamp(tint + (blur - 60) / 100 * 1.2, 0, 0.92) : tint;
    static string TextMode => Settings.Str("lyricswin.textcolor") is var m && m is "light" or "dark" or "cover" ? m : "auto";
    static bool AutoInk => TextMode is "auto" or "cover";
    static string CoverStyle => Settings.Str("lyricswin.coverstyle") is var s && s is "gradient" or "blobs" or "cover" ? s : Settings.Str("lyricswin.look") switch { "live" => "blobs", "stage" => "cover", _ => "gradient" };
    bool Blobs => _bg == "cover" && CoverStyle == "blobs";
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
        MinWidth = 380;
        MinHeight = Mini ? 150 : 300;
        var b =Settings.Str("lyricswin.bounds").Split(',').Select(x => double.TryParse(x, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var v) ? v : double.NaN).ToArray();
        if (b.Length == 5 && !b.Any(double.IsNaN) && Rect.Intersect(new Rect(b[0], b[1], b[2], b[3]), new Rect(SystemParameters.VirtualScreenLeft, SystemParameters.VirtualScreenTop, SystemParameters.VirtualScreenWidth, SystemParameters.VirtualScreenHeight)) is { Width: >= 50, Height: >= 50 })
        {
            (WindowStartupLocation, Left, Top, Width, Height) = (WindowStartupLocation.Manual, b[0], b[1], b[2], b[3]);
            if (b[4] == 1) WindowState = WindowState.Maximized;
        }
        Topmost = Settings.Bool("lyricswin.ontop");
        FontFamily = (FontFamily)Application.Current.FindResource("Inter");
        if (Alpha)
        {
            AllowsTransparency = true;
            WindowStyle = WindowStyle.None;
        }
        if (_bg == "cover") SetResourceReference(BackgroundProperty, "StageBg");
        else Background = Brushes.Transparent;
        System.Windows.Shell.WindowChrome.SetWindowChrome(this, new System.Windows.Shell.WindowChrome { CaptionHeight = 44, ResizeBorderThickness = new Thickness(6), GlassFrameThickness = new Thickness(_bg == "acrylic" ? -1 : 0), CornerRadius = new CornerRadius(0), UseAeroCaptionButtons = false });
        static SolidColorBrush White(byte a) => new(Color.FromArgb(a, 255, 255, 255));
        (Resources["FgA0"], Resources["FgA1"], Resources["FgA2"], Resources["FgA3"], Resources["Hover"]) = (White(245), White(204), White(179), White(128), White(36));
        _title.SetResourceReference(TextBlock.ForegroundProperty, "FgA0");
        _artist.SetResourceReference(TextBlock.ForegroundProperty, "FgA2");
        _stageLine.SetResourceReference(TextBlock.ForegroundProperty, "FgA0");
        _source.SetResourceReference(StyleProperty, "SecondaryButton");
        foreach (var (k, a) in new[] { ("FgA0", 245), ("FgA1", 204), ("FgA2", 179), ("FgA3", 128) }) _source.Resources[k] = new SolidColorBrush(Color.FromArgb((byte)a, 255, 255, 255));
        _source.Click += (_, _) => _ = ShowMenu(true, _tools);
        var art = new Border { CornerRadius = new CornerRadius(8), ClipToBounds = true, Child = _cover, Width = 56, Height = 56, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 0, 14, 0) };
        DockPanel.SetDock(art, Dock.Left);
        _pin = new ToggleButton { Style = (Style)Application.Current.FindResource("IconButton"), Tag = "push-pin", Padding = new Thickness(3, 2, 3, 2), ToolTip = L.T("Keep window above other windows"), IsChecked = Topmost, VerticalAlignment = VerticalAlignment.Center };
        _pin.Click += (_, _) => SetTop(_pin.IsChecked == true);
        Activated += (_, _) => _pin.IsChecked = Topmost;
        ToggleButton Tog(string glyph, string tip, Action click)
        {
            var b = new ToggleButton { Style = (Style)Application.Current.FindResource("IconButton"), Tag = glyph, Padding = new Thickness(3, 2, 3, 2), ToolTip = L.T(tip), Margin = new Thickness(6, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center };
            b.Click += (_, _) => click();
            return b;
        }
        _shuffle = Tog("shuffle", "Shuffle", () =>
        {
            if (_own) Settings.Set("playback.shuffle", !Settings.Bool("playback.shuffle"));
            else
            {
                _ctlAt = Environment.TickCount64;
                try { _ = _session?.TryChangeShuffleActiveAsync(_shuffle!.IsChecked == true); } catch (Exception) { }
            }
        });
        _repeat = Tog("repeat", "Repeat", () =>
        {
            if (_own) Settings.Set("playback.repeat", Settings.Str("playback.repeat") switch { "All" => "One", "One" => "Off", _ => "All" });
            else
            {
                _ctlAt = Environment.TickCount64;
                try { _ = _session?.TryChangeAutoRepeatModeAsync(_repeat!.IsChecked == true ? Windows.Media.MediaPlaybackAutoRepeatMode.List : Windows.Media.MediaPlaybackAutoRepeatMode.None); } catch (Exception) { }
                return;
            }
            UpdateControls();
        });
        _mute = Tog("speaker-high", "Mute", () =>
        {
            if (_own) { _main.ToggleMute(); return; }
            if (!_webVol && _proc == null) { _mute!.IsChecked = _mute.IsChecked != true; return; }
            var muted = _mute!.IsChecked == true;
            if (_webVol)
            {
                if (muted) _muteWas = _vol.Value;
                var to = muted ? 0 : _muteWas > 0.01 ? _muteWas : 0.5;
                _vol.Value = to;
                SpotifyApi.SetVolume(to);
            }
            else if (OtherAudio.Mixer) OtherAudio.Set(_proc!, null, muted);
            _vol.Muted = muted;
            _mute.Tag = muted ? "speaker-x" : "speaker-high";
        });
        _vol.Changed += v =>
        {
            if (_own) _main.SetVolume(v);
            else if (_webVol) SpotifyApi.SetVolume(v);
            else if (_proc is { } app && OtherAudio.Mixer) OtherAudio.Set(app, (float)v, null);
        };
        Button Small(string glyph, string tip, Action click)
        {
            var b = new Button { Style = (Style)Application.Current.FindResource("IconButton"), Tag = glyph, Padding = new Thickness(3, 2, 3, 2), ToolTip = L.T(tip), VerticalAlignment = VerticalAlignment.Center };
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
        _winBtns.Children.Add(Small("square", "Maximize", () => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized));
        _winBtns.Children.Add(Small("x", "Close", Close));
        _tools.Children.Add(Small("sliders-horizontal", "Style right here", () => _ = ShowMenu(false, _tools)));
        _tools.Children.Add(_pin);
        _tools.Children.Add(_source);
        _tools.Children.Add(_winBtns);
        foreach (var row in new[] { _tools, _winBtns })
            for (var i = 0; i < row.Children.Count; i++) ((FrameworkElement)row.Children[i]).Margin = new Thickness(i == 0 ? 0 : 8, 0, 0, 0);
        System.Windows.Shell.WindowChrome.SetIsHitTestVisibleInChrome(_tools, true);
        _side.Margin = new Thickness(20, 16, 240, 8);
        _tools.SizeChanged += (_, _) => _side.Margin = new Thickness(20, 16, _tools.ActualWidth + 32, 8);
        _side.VerticalAlignment = _stage.VerticalAlignment = VerticalAlignment.Top;
        _side.Children.Add(art);
        _side.Children.Add(new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { _title, _artist } });
        _bigArt.Child = new Border { CornerRadius = new CornerRadius(14), ClipToBounds = true, Child = _bigCover };
        _stage.Children.Add(_bigArt);
        _stage.Children.Add(_stageLine);
        var rounds = new[] { Round("skip-back-fill", 38, () => Skip(false)), _play = Round("play-fill", 46, TogglePlay), Round("skip-forward-fill", 38, () => Skip(true)) };
        foreach (var r in rounds) _controls.Children.Add(r);
        _controls.Children.Insert(0, _shuffle);
        _controls.Children.Add(_repeat);
        _layer.Children.Add(_back);
        _layer.Children.Add(_grad);
        _layer.Children.Add(_blobs);
        _layer.Children.Add(_shade);
        _layer.Visibility = _bg == "cover" ? Visibility.Visible : Visibility.Collapsed;
        _tint.Visibility = _bg == "cover" ? Visibility.Collapsed : Visibility.Visible;
        _tint.Opacity = TintMix(Tint, BlurPct);
        var ui = new Grid { RowDefinitions = { new RowDefinition { Height = GridLength.Auto }, new RowDefinition() } };
        Grid.SetRow(_lyrics, 1);
        _lyrics.ClipToBounds = true;
        if (Alpha)
        {
            var plate = new SolidColorBrush(Color.FromArgb(153, 15, 12, 18));
            plate.Freeze();
            _lyrics.Plate = plate;
        }
        _lyrics.OpacityMask = new LinearGradientBrush(new GradientStopCollection { new(Colors.Transparent, 0), new(Colors.Black, 1) }, new Point(0, 0), new Point(0, 24)) { MappingMode = BrushMappingMode.Absolute };
        ui.Children.Add(_lyrics);
        ui.Children.Add(_side);
        ui.Children.Add(_stage);
        foreach (var k in new[] { "FgA0", "FgA1", "FgA2", "FgA3" }) _strip.Resources[k] = White(k == "FgA0" ? (byte)245 : k == "FgA1" ? (byte)204 : k == "FgA2" ? (byte)179 : (byte)128);
        _strip.Resources["Hover"] = White(36);
        _prog.Children.Add(new System.Windows.Shapes.Rectangle { Fill = White(70), Height = 3, VerticalAlignment = VerticalAlignment.Center, RadiusX = 1.5, RadiusY = 1.5 });
        _prog.Children.Add(_progFill);
        double ProgAt(MouseEventArgs e) => Math.Clamp(e.GetPosition(_prog).X / Math.Max(1, _prog.ActualWidth), 0, 1);
        _prog.MouseLeftButtonDown += (_, e) => { _prog.CaptureMouse(); _progFill.Width = ProgAt(e) * _prog.ActualWidth; e.Handled = true; };
        _prog.MouseMove += (_, e) => { if (_prog.IsMouseCaptured) _progFill.Width = ProgAt(e) * _prog.ActualWidth; };
        _prog.MouseLeftButtonUp += (_, e) =>
        {
            if (!_prog.IsMouseCaptured) return;
            _prog.ReleaseMouseCapture();
            var d = _own ? _main.LengthMs / 1000.0 : _dur;
            if (d <= 0) return;
            var s = ProgAt(e) * d;
            if (_own) { _main.SeekLyrics(s); return; }
            (_position, _at) = (s, DateTime.UtcNow);
            _ = _session?.TryChangePlaybackPositionAsync(TimeSpan.FromSeconds(s).Ticks);
        };
        _elapsed.SetResourceReference(TextBlock.ForegroundProperty, "FgA2");
        _total.SetResourceReference(TextBlock.ForegroundProperty, "FgA2");
        Grid.SetColumn(_prog, 1);
        Grid.SetColumn(_total, 2);
        var times = new Grid { Margin = new Thickness(24, 0, 24, 12), ColumnDefinitions = { new ColumnDefinition { Width = GridLength.Auto }, new ColumnDefinition(), new ColumnDefinition { Width = GridLength.Auto } }, Children = { _elapsed, _prog, _total } };
        _volBox.Children.Add(_mute);
        _volBox.Children.Add(_vol);
        _strip.Children.Add(new StackPanel { VerticalAlignment = VerticalAlignment.Bottom, Children = { times, new Grid { Children = { _controls, _volBox } } } });
        _root.Child = new Grid { Children = { _layer, _tint, _viz, ui, _strip, _tools } };
        _root.SizeChanged += (_, _) => UpdateClip();
        StateChanged += (_, _) => UpdateClip();
        Content = _root;
        if (_bg != "cover") _title.Effect = _artist.Effect = _stageLine.Effect = _shadow;
        ApplyMini();
        if (!Mini && Height < 300) Height = Settings.Num("lyricswin.fullh") is var fullH and >= 300 ? fullH : 760;
        SetInk(WantDark, false);
        _sample = new DispatcherTimer(TimeSpan.FromSeconds(2), DispatcherPriority.Background, (_, _) => Sample(), Dispatcher);
        StateChanged += (_, _) => Motion.Poke();
        SizeChanged += (_, _) =>
        {
            _bigArt.Width = _bigArt.Height = Math.Max(60, Math.Min(ActualWidth * 0.45, ActualHeight * 0.35));
            _source.Visibility = ActualWidth < 520 ? Visibility.Collapsed : Visibility.Visible;
            var compact = ActualWidth < 460 || ActualHeight < 420;
            if (compact == _compact) return;
            _compact = compact;
            _strip.Height = compact ? 84 : 130;
            times.Margin = new Thickness(24, 0, 24, compact ? 4 : 12);
            _controls.Margin = new Thickness(0, 0, 0, compact ? 8 : 16);
            for (var i = 0; i < rounds.Length; i++)
            {
                rounds[i].Width = rounds[i].Height = (i == 1 ? 46 : 38) * (compact ? 0.8 : 1);
                rounds[i].Padding = new Thickness(rounds[i].Width * (compact ? 0.22 : 0.3));
            }
        };
        Settings.Changed += OnSetting;
        _main.LyricsPane.Shown += OnOwnLyrics;
        Lyrics.Shared += OnShared;
        _lyrics.Clock = () => _own ? _main.LyricsClock() : Now + Offset;
        _lyrics.Length = () => _own ? _main.LengthMs / 1000.0 : _dur;
        PreviewKeyDown += (_, e) =>
        {
            var a = Hotkeys.Match(Hotkeys.FromEvent(e));
            if (e.Key == Key.F11 || e.Key == Key.Escape && _full) ToggleFullscreen();
            else if (a is { Id: "play" }) TogglePlay();
            else if (_key != null && a is { Id: "lyricslater" or "lyricssooner" }) _main.NudgeLyrics(a.Id == "lyricssooner" ? +0.25 : -0.25, _key);
            else return;
            e.Handled = true;
        };
        MouseDoubleClick += (_, e) => { if (e.ChangedButton == MouseButton.Left && !_strip.IsMouseOver && !_tools.IsMouseOver) ToggleFullscreen(); };
        MouseRightButtonUp += (_, e) => { e.Handled = true; _ = ShowMenu(); };
        _lyrics.Seek += s =>
        {
            if (_own) { _main.SeekLine(s); return; }
            s = Math.Max(0, s - Offset);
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
        Closed += (_, _) =>
        {
            _poll.Stop(); _hover.Stop(); _sample.Stop(); Hook(null); owner.Closed -= close; CancelLyrics();
            Settings.Changed -= OnSetting;
            _main.LyricsPane.Shown -= OnOwnLyrics;
            Lyrics.Shared -= OnShared;
            _viz.Detach();
            _blobs.Detach();
            if (_tapped) AudioTap.Release(this);
        };
        SourceInitialized += (_, _) =>
        {
            _hwnd = new System.Windows.Interop.WindowInteropHelper(this).Handle;
            if (_bg == "acrylic")
            {
                System.Windows.Interop.HwndSource.FromHwnd(_hwnd).CompositionTarget.BackgroundColor = Colors.Transparent;
                SetWindowLong(_hwnd, -16, GetWindowLong(_hwnd, -16) & ~0x80000); // no WS_SYSMENU: DWM stops drawing its own caption buttons over the extended frame
                PreviewKeyDown += (_, e) => { if (e.Key == Key.System && e.SystemKey == Key.F4) { e.Handled = true; Close(); } };
                var backdrop = 3; // DWMSBT_TRANSIENTWINDOW: acrylic
                DwmSetWindowAttribute(_hwnd, 38, ref backdrop, sizeof(int));
            }
            if (!Alpha) { var round = 2; DwmSetWindowAttribute(_hwnd, 33, ref round, sizeof(int)); }
            Dwm();
        };
        Loaded += async (_, _) => { Sample(); await Refresh(); };
    }

    void UpdateClip()
    {
        if (!Alpha) return;
        var r = WindowState == WindowState.Normal && !_full ? 8 : 0;
        _root.Clip = new RectangleGeometry(new Rect(0, 0, _root.ActualWidth, _root.ActualHeight), r, r);
    }

    [System.Runtime.InteropServices.DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    // dark system colours for the window; the acrylic follows the text (light text on dark acrylic, dark text on light)
    void Dwm()
    {
        if (_hwnd == IntPtr.Zero) return;
        var dark = _bg == "acrylic" && _dark ? 0 : 1;
        DwmSetWindowAttribute(_hwnd, 20, ref dark, sizeof(int));
    }

    Color Ink => _dark ? Color.FromArgb(245, 16, 16, 16) : Color.FromArgb(245, 255, 255, 255);

    bool WantDark => _bg is not ("cover" or "transparent") &&(AutoInk ? _dark : TextMode == "dark");

    void ApplyAccent() => _lyrics.Accent = TextMode == "cover" && _c1 != default ? LyricsView.Readable(_c1, !_dark) : null;

    /// <summary>Light or dark text: the brushes the window's texts use glide to the new colour, the lyrics fade out, are built again and fade in.</summary>
    void SetInk(bool dark, bool animate)
    {
        var first = !IsLoaded && !animate;
        _dark = dark;
        ApplyAccent();
        var rgb = dark ? (byte)16 : (byte)255;
        var names = new[] { ("FgA0", 245), ("FgA1", 204), ("FgA2", 179), ("FgA3", 128), ("Hover", 36) };
        foreach (var (name, a) in names)
        {
            var to = Color.FromArgb((byte)a, rgb, rgb, rgb);
            var brush = new SolidColorBrush(((SolidColorBrush)Resources[name]).Color);
            if (animate && Motion.Enabled) brush.BeginAnimation(SolidColorBrush.ColorProperty, new System.Windows.Media.Animation.ColorAnimation(to, TimeSpan.FromMilliseconds(250)));
            else brush.Color = to;
            Resources[name] = brush;
        }
        _shadow.Color = dark ? Colors.White : Colors.Black;
        _shadow.Opacity = dark ? 0.5 : 0.7;
        Dwm();
        var ink = Ink;
        if (first || _lyrics.Fg == ink) { _lyrics.Fg = ink; return; }
        Motion.Animate(_lyrics, OpacityProperty, 0, Spring.Snappy, done: () =>
        {
            _lyrics.Fg = Ink;
            _lyrics.Recolor();
            Motion.Animate(_lyrics, OpacityProperty, 1, Spring.Smooth);
        });
    }

    /// <summary>Text colour setting changed (or the background did): auto asks the screen behind, light and dark are fixed.</summary>
    void ApplyInk()
    {
        if (_bg != "cover" && AutoInk) { ApplyAccent(); Sample(); }
        else { Sample(); SetInk(WantDark, true); }
    }

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)] struct Pt { public int X, Y; }
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool GetCursorPos(out Pt p);
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool SetWindowDisplayAffinity(IntPtr hwnd, uint affinity);
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr hwnd);
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern int GetWindowLong(IntPtr hwnd, int index);
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern int SetWindowLong(IntPtr hwnd, int index, int value);
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern int ReleaseDC(IntPtr hwnd, IntPtr dc);
    [System.Runtime.InteropServices.DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [System.Runtime.InteropServices.DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleBitmap(IntPtr dc, int w, int h);
    [System.Runtime.InteropServices.DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr dc, IntPtr obj);
    [System.Runtime.InteropServices.DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr obj);
    [System.Runtime.InteropServices.DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr dc);
    [System.Runtime.InteropServices.DllImport("gdi32.dll")] static extern int SetStretchBltMode(IntPtr dc, int mode);
    [System.Runtime.InteropServices.DllImport("gdi32.dll")] static extern bool StretchBlt(IntPtr dst, int x, int y, int w, int h, IntPtr src, int sx, int sy, int sw, int sh, uint rop);
    [System.Runtime.InteropServices.DllImport("gdi32.dll")] static extern uint GetPixel(IntPtr dc, int x, int y);

    /// <summary>
    /// Every couple of seconds the window hides from screen capture (WDA_EXCLUDEFROMCAPTURE) for a moment only, the screen behind it
    /// is shrunk into 32×32 pixels and averaged, and capture is allowed again, so screenshots and recordings still show the window.
    /// Bright behind = dark text; 0.55 / 0.45 keeps it from flickering at the border.
    /// </summary>
    void Sample()
    {
        if (_hwnd == IntPtr.Zero || _sampling) return;
        if (_bg is "cover" or "transparent" || !AutoInk || WindowState == WindowState.Minimized || !IsVisible) return;
        var dpi = VisualTreeHelper.GetDpi(this);
        var (w, h) = ((int)(ActualWidth * dpi.DpiScaleX), (int)(ActualHeight * dpi.DpiScaleY));
        if (w < 8 || h < 8 || !SetWindowDisplayAffinity(_hwnd, 0x11)) return;
        _sampling = true;
        var at = PointToScreen(new Point(0, 0));
        var tint = _tint.Opacity;
        Task.Run(async () => { await Task.Delay(80); return Luminance((int)at.X, (int)at.Y, w, h); }).ContinueWith(t =>
        {
            Dispatcher.BeginInvoke(() =>
            {
                _sampling = false;
                if (_hwnd != IntPtr.Zero) SetWindowDisplayAffinity(_hwnd, 0);
                if (!t.IsCompletedSuccessfully || t.Result is not { } sum || !IsLoaded || _bg is "cover" or "transparent" || !AutoInk) return;
                var lum = sum / 1024 / 255 * (1 - tint);
                if (!_dark && lum > 0.55) SetInk(true, true);
                else if (_dark && lum < 0.45) SetInk(false, true);
            });
        });
    }

    bool _sampling;

    static double? Luminance(int x0, int y0, int w, int h)
    {
        var screen = GetDC(IntPtr.Zero);
        if (screen == IntPtr.Zero) return null;
        var mem = CreateCompatibleDC(screen);
        var bmp = CreateCompatibleBitmap(screen, 32, 32);
        var old = SelectObject(mem, bmp);
        double sum = 0;
        try
        {
            SetStretchBltMode(mem, 4); // HALFTONE
            if (!StretchBlt(mem, 0, 0, 32, 32, screen, x0, y0, w, h, 0x00CC0020)) return null;
            for (var y = 0; y < 32; y++)
                for (var x = 0; x < 32; x++)
                {
                    var c = GetPixel(mem, x, y);
                    sum += 0.2126 * (c & 0xFF) + 0.7152 * ((c >> 8) & 0xFF) + 0.0722 * ((c >> 16) & 0xFF);
                }
            return sum;
        }
        finally
        {
            SelectObject(mem, old);
            DeleteObject(bmp);
            DeleteDC(mem);
            ReleaseDC(IntPtr.Zero, screen);
        }
    }

    void ToggleFullscreen()
    {
        var full = !_full;
        if (full) _before = WindowState;
        _full = full;
        WindowState = WindowState.Normal;
        if (!Alpha) WindowStyle = full ? WindowStyle.None : WindowStyle.SingleBorderWindow;
        WindowState = full ? WindowState.Maximized : _before;
    }

    void ApplyLook()
    {
        var big = _bg == "cover" && CoverStyle == "cover" && !Mini;
        _back.Visibility = _shade.Visibility = big ? Visibility.Visible : Visibility.Collapsed;
        _grad.Visibility = big ? Visibility.Collapsed : Visibility.Visible;
        _blobs.Visibility = Blobs ? Visibility.Visible : Visibility.Collapsed;
        _shade.Fill = new LinearGradientBrush(Color.FromArgb(0x78, 0, 0, 0), Color.FromArgb(0xC8, 0, 0, 0), 90);
        _side.Visibility = big ? Visibility.Collapsed : Visibility.Visible;
        _stage.Visibility = big ? Visibility.Visible : Visibility.Collapsed;
        MinHeight = Mini ? 150 : big ? 380 : 300;
    }

    void ApplyMini()
    {
        var mini = Mini;
        _lyrics.Visibility = mini ? Visibility.Collapsed : Visibility.Visible;
        ApplyLook();
        if (mini == _mini) return;
        _mini = mini;
        if (WindowState != WindowState.Normal || _full) return;
        if (mini) { if (Height >= 300) Settings.Set("lyricswin.fullh", Height); Height = 170; }
        else Height = Settings.Num("lyricswin.fullh") is var h and >= 300 ? h : 760;
    }

    static Color Dim(Color c, double k) => Color.FromRgb((byte)(c.R * k), (byte)(c.G * k), (byte)(c.B * k));

    void SetTop(bool on)
    {
        Topmost = on;
        _pin.IsChecked = on;
        Settings.Set("lyricswin.ontop", on);
    }

    void OnSetting(string key)
    {
        if (key is "ui.scene" or "ui.scenefps" or "ui.scenegain" or "ui.scenecolors" or "ui.scenepalette") _viz.Restyle();
        if (key == "lyricswin.showlyrics") ApplyMini();
        if (key == "other.mixer") UpdateControls();
        if (key == "ui.sceneopacity") _viz.Opacity = SceneView.Brightness;
    }

    bool _audioBusy;

    async void SyncAudio()
    {
        if (_own || _audioBusy || Environment.TickCount64 - _audioAt < 2000) return;
        _audioAt = Environment.TickCount64;
        string? aumid = null;
        try { aumid = _session?.SourceAppUserModelId; } catch (System.Runtime.InteropServices.COMException) { }
        var guess = aumid == null ? null : RemoteView.ProcessOf(aumid);
        var viz = Settings.Bool("lyricswin.viz");
        _audioBusy = true;
        try
        {
            var (audio, proc, pid) = await Task.Run(() =>
            {
                var audio = OtherAudio.Apps();
                var proc = guess == null ? null : audio.Keys.FirstOrDefault(a => RemoteView.Same(a, guess));
                return (audio, proc, proc != null && viz ? OtherAudio.RootPid(proc) : 0u);
            });
            if (_own) return;
            (_proc, _spotify, _pid) = (proc, guess == "Spotify", pid);
            _ = ShowRemoteVolume(proc != null ? audio[proc] : null);
        }
        finally { _audioBusy = false; }
    }

    async Task ShowRemoteVolume((float Volume, bool Muted)? a)
    {
        double? s = null;
        if (_spotify)
        {
            if (SpotifyApi.VolumeRecent) return;
            s = await SpotifyApi.VolumeAsync();
        }
        if (_own) return;
        _webVol = _spotify && s != null;
        if (s is { } x) ShowVolume(x, x < 0.005);
        else if (a != null && OtherAudio.Mixer) ShowVolume(a.Value.Volume, a.Value.Muted);
    }

    void ShowVolume(double volume, bool muted)
    {
        if (!_vol.IsMouseCaptured) _vol.Value = volume;
        _vol.Muted = muted;
        _mute.IsChecked = muted;
        _mute.Tag = muted ? "speaker-x" : "speaker-high";
    }

    void SyncViz(bool minimized)
    {
        var on = Settings.Bool("lyricswin.viz") && !minimized && IsVisible;
        if (on) SyncAudio();
        var pid = _own ? 0u : _pid;
        var tap = on && (_own || pid != 0) && (_own ? _main.PlaysNow : _playing) && (_main.VizPid ?? pid) == pid;
        _viz.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        _viz.ForceStyle = SceneView.On ? null : "Bio";
        _viz.Active = tap;
        _viz.Idle = on && !tap;
        if (tap) { AudioTap.Claim(this, pid); _tapped = true; }
        else if (_tapped) { AudioTap.Release(this); _tapped = false; }
    }

    void UpdateControls()
    {
        static Visibility V(bool on) => on ? Visibility.Visible : Visibility.Collapsed;
        if (_own)
        {
            var repeat = Settings.Str("playback.repeat");
            _shuffle.IsChecked = Settings.Bool("playback.shuffle");
            _repeat.IsChecked = repeat is "All" or "One";
            _repeat.Tag = repeat == "One" ? "repeat-once" : "repeat";
            if (!_vol.IsMouseCaptured) ShowVolume(_main.Volume.Value, _main.Volume.Muted);
        }
        else
        {
            if (Environment.TickCount64 - _ctlAt > 1500)
            {
                var mode = _ctl.Repeat;
                _shuffle.IsChecked = _ctl.Shuffle;
                _repeat.IsChecked = mode is Windows.Media.MediaPlaybackAutoRepeatMode.List or Windows.Media.MediaPlaybackAutoRepeatMode.Track;
                _repeat.Tag = mode == Windows.Media.MediaPlaybackAutoRepeatMode.Track ? "repeat-once" : "repeat";
            }
            SyncAudio();
        }
        _shuffle.Visibility = V(!_compact && (_own || _session != null && _ctl.CanShuffle));
        _repeat.Visibility = V(!_compact && (_own || _session != null && _ctl.CanRepeat));
        _volBox.Visibility = V((!_compact || Mini) && (_own || _webVol || _proc != null && OtherAudio.Mixer) && ActualWidth >= (Mini ? 480 : 560));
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

    void UpdateProgress()
    {
        var f = 0.0;
        var ok = _own;
        if (_own)
        {
            f = _main.Seek.Value;
            _elapsed.Text = Short(_main.TimeText.Text);
            _total.Text = Short(_main.DurationText.Text);
        }
        else if (_session != null && _dur > 0)
        {
            var now = Now;
            (f, ok) = (now / _dur, true);
            (_elapsed.Text, _total.Text) = (Clock(Math.Min(now, _dur)), Clock(_dur));
        }
        _elapsed.Visibility = _total.Visibility = _prog.Visibility = ok ? Visibility.Visible : Visibility.Hidden;
        if (!_prog.IsMouseCaptured) _progFill.Width = Math.Clamp(double.IsNaN(f) ? 0 : f, 0, 1) * _prog.ActualWidth;
    }

    static string Short(string s) => s.StartsWith("00:") ? s[3..] : s.StartsWith("-00:") ? "-" + s[4..] : s;

    static string Clock(double s)
    {
        var t = TimeSpan.FromSeconds(Math.Max(0, s));
        return t.TotalHours >= 1 ? $"{(int)t.TotalHours}:{t:mm\\:ss}" : $"{t.Minutes}:{t.Seconds:00}";
    }

    void HoverTick()
    {
        var minimized = WindowState == WindowState.Minimized;
        _blobs.Idle = Blobs && !minimized;
        SyncViz(minimized);
        if (minimized || !IsVisible) return;
        GetCursorPos(out var cur);
        var p = PointFromScreen(new Point(cur.X, cur.Y));
        var over = p.X >= 0 && p.Y >= 0 && p.X < ActualWidth && p.Y < ActualHeight;
        var zone = _strip.IsHitTestVisible ? _strip.Height : _strip.Height / 2;
        var near = Mini || over && p.Y > ActualHeight - zone;
        var few = Settings.Bool("lyricswin.fewer") && !Mini && !over && (_own ? _main.PlaysNow : _playing);
        var gap = few ? Math.Clamp(_lyrics.ActualHeight - 2 * _lyrics.LineHeight, 0, _lyrics.LineHeight) : 0;
        if (few != _fewer || Math.Abs(gap - _lyrics.Bottom) > 1)
        {
            _fewer = few;
            _lyrics.Bottom = gap;
        }
        Fade(_strip, near);
        Fade(_winBtns, over);
        if (near) { UpdateProgress(); UpdateControls(); }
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

    /// <summary>The one settings card (header button, right click, source chip): background, text colour, lyrics style, source, window. Everything applies at once.</summary>
    async Task ShowMenu(bool toSource = false, UIElement? at = null)
    {
        if (_menu is { IsOpen: true }) _menu.IsOpen = false;
        var line = at == null ? _lyrics.LineAtMouse : null;
        var sources =new List<(string Name, string Value)> { (L.T("Auto"), "auto"), ("Pylon", "pylon") };
        try
        {
            _manager ??= await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
            foreach (var s in _manager.GetSessions().Where(s => !s.SourceAppUserModelId.Contains("Pylon", StringComparison.OrdinalIgnoreCase)))
                sources.Add((RemoteView.AppName(s.SourceAppUserModelId), s.SourceAppUserModelId));
        }
        catch (Exception e) when (e is System.Runtime.InteropServices.COMException or InvalidOperationException or UnauthorizedAccessException) { }

        static Style St(string key) => (Style)Application.Current.FindResource(key);
        static SolidColorBrush White(byte a) => new(Color.FromArgb(a, 255, 255, 255));
        var panel = new StackPanel();
        var card = new Border
        {
            Width = 340, CornerRadius = new CornerRadius(12), Padding = new Thickness(16, 4, 16, 14), Margin = new Thickness(0, 0, 16, 20),
            Background = new SolidColorBrush(Color.FromArgb(0xF2, 0x1E, 0x1E, 0x22)), BorderBrush = White(30), BorderThickness = new Thickness(1),
            Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 18, ShadowDepth = 6, Direction = 270, Opacity = 0.5 },
            Child = new ScrollViewer { MaxHeight = Math.Max(240, ActualHeight - 40), VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, Content = panel },
        };
        (card.Resources["FgA0"], card.Resources["FgA1"], card.Resources["FgA2"], card.Resources["FgA3"], card.Resources["Hover"]) = (White(245), White(204), White(179), White(128), White(36));
        (card.Resources["BgB1"], card.Resources["BgB2"]) = (new SolidColorBrush(Color.FromRgb(0x1C, 0x1C, 0x1E)), new SolidColorBrush(Color.FromRgb(0x3A, 0x3A, 0x3E)));
        System.Windows.Documents.TextElement.SetForeground(card, White(230));
        System.Windows.Documents.TextElement.SetFontFamily(card, FontFamily);
        System.Windows.Documents.TextElement.SetFontSize(card, 13);
        var popup = _menu = new Popup { AllowsTransparency = true, StaysOpen = false, Child = card };
        if (at is FrameworkElement target) (popup.PlacementTarget, popup.Placement, popup.HorizontalOffset) = (target, PlacementMode.Bottom, target.ActualWidth - 356);
        else (popup.PlacementTarget, popup.Placement) = (this, PlacementMode.MousePoint);

        void Head(string text) => panel.Children.Add(new TextBlock { Text = L.T(text), FontSize = 11, FontWeight = FontWeights.SemiBold, Foreground = White(128), Margin = new Thickness(0, 12, 0, 6) });
        void Label(string text) => panel.Children.Add(new TextBlock { Text = L.T(text), Foreground = White(179), Margin = new Thickness(0, 8, 0, 6) });
        // one group: radio buttons with no GroupName only exclude each other within their own parent
        FrameworkElement Segments(Panel host, (string Label, string Value)[] options, string current, Action<string> pick)
        {
            foreach (var (label, value) in options)
            {
                var rb = new RadioButton { Content = label, Style = St("Segment"), FontSize = 13, Tag = value, IsChecked = value == current };
                rb.Checked += (_, _) => pick(value);
                host.Children.Add(rb);
            }
            return host;
        }
        void Row(string text, FrameworkElement control)
        {
            var row = new DockPanel { Margin = new Thickness(0, 6, 0, 0) };
            DockPanel.SetDock(control, Dock.Right);
            row.Children.Add(control);
            row.Children.Add(new TextBlock { Text = L.T(text), TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center });
            panel.Children.Add(row);
        }
        Button Flat(string text, Action click)
        {
            var b = new Button { Style = St("FlatButton"), Content = text, Padding = new Thickness(8, 8, 8, 8), HorizontalContentAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 6, 0, 0) };
            b.Click += (_, _) => click();
            panel.Children.Add(b);
            return b;
        }

        if (line != null)
        {
            Flat(L.T("Copy line"), () =>
            {
                popup.IsOpen = false;
                try { Clipboard.SetText(line); }
                catch (System.Runtime.InteropServices.ExternalException) { }
            });
        }

        Head("Background");
        panel.Children.Add(Segments(new UniformGrid { Rows = 1 }, [(L.T("Cover"), "cover"), (L.T("Acrylic"), "acrylic"), (L.T("Transparent"), "transparent")], _bg, v =>
        {
            if (v == _bg) return;
            popup.IsOpen = false;
            Settings.Set("lyricswin.bg", v);
            Close();
            new LyricsOnlyWindow(_main).Show();
        }));
        if (_bg == "cover")
        {
            Label("Look");
            panel.Children.Add(Segments(new UniformGrid { Rows = 1 }, [(L.T("Gradient"), "gradient"), (L.T("Blobs"), "blobs"), (L.T("Cover"), "cover")], CoverStyle, v => { Settings.Set("lyricswin.coverstyle", v); ApplyLook(); }));
        }
        else
        {
            Label("Tint");
            var tint = new Slider { Style = St("SettingsSlider"), Minimum = 0, Maximum = 60, Value = Tint * 100 };
            var blur = new Slider { Style = St("SettingsSlider"), Minimum = 0, Maximum = 100, Value = BlurPct };
            tint.ValueChanged += (_, _) => _tint.Opacity = TintMix(tint.Value / 100, blur.Value);
            blur.ValueChanged += (_, _) => _tint.Opacity = TintMix(tint.Value / 100, blur.Value);
            popup.Closed += (_, _) => { Settings.Set("lyricswin.tint", tint.Value / 100); Settings.Set("lyricswin.blur", blur.Value); };
            panel.Children.Add(tint);
            if (_bg == "acrylic") { Label("Blur"); panel.Children.Add(blur); }
        }

        Head("Text color");
        var settingInk = false;
        CheckBox? auto = null;
        UniformGrid? manual = null;
        var coverInk = new CheckBox { Style = St("ToggleSwitch"), IsChecked = TextMode == "cover" };
        if (_bg != "cover")
        {
            manual = new UniformGrid { Rows = 1, Margin = new Thickness(0, 6, 0, 0), Visibility = AutoInk ? Visibility.Collapsed : Visibility.Visible };
            auto = new CheckBox { Style = St("ToggleSwitch"), IsChecked = AutoInk };
            auto.Click += (_, _) =>
            {
                var on = auto!.IsChecked == true;
                Settings.Set("lyricswin.textcolor", on ? coverInk.IsChecked == true ? "cover" : "auto" : _dark ? "dark" : "light");
                manual!.Visibility = on ? Visibility.Collapsed : Visibility.Visible;
                if (!on)
                {
                    coverInk.IsChecked = false;
                    settingInk = true;
                    foreach (RadioButton rb in manual.Children) rb.IsChecked = (string)rb.Tag == (_dark ? "dark" : "light");
                    settingInk = false;
                }
                ApplyInk();
            };
            Row("Auto", auto);
            Segments(manual, [(L.T("Light text"), "light"), (L.T("Dark text"), "dark")], _dark ? "dark" : "light", v => { if (settingInk) return; Settings.Set("lyricswin.textcolor", v); ApplyInk(); });
            panel.Children.Add(manual);
        }
        coverInk.Click += (_, _) =>
        {
            var on = coverInk.IsChecked == true;
            Settings.Set("lyricswin.textcolor", on ? "cover" : "auto");
            if (on && auto != null) { auto.IsChecked = true; manual!.Visibility = Visibility.Collapsed; }
            ApplyInk();
        };
        Row("Cover color", coverInk);

        Head("Lyrics text");
        LyricsTools.AddRows(panel);

        if (_key is { } nudgeKey)
        {
            Head("Timing");
            Button? reset = null;
            void ShowOffset()
            {
                var v = Library.Data.LyricOffsets.GetValueOrDefault(nudgeKey);
                reset!.Content = L.F("Reset timing ({0} s)", v.ToString("+0.00;-0.00;0"));
                reset.IsEnabled = v != 0;
            }
            void Nudge(double by) { _main.NudgeLyrics(by, nudgeKey); ShowOffset(); }
            Flat(L.T("Show lyrics sooner"), () => Nudge(+0.25));
            Flat(L.T("Show lyrics later"), () => Nudge(-0.25));
            reset = Flat("", () => Nudge(0));
            ShowOffset();
            if (_own && nudgeKey == _main.CurrentPath && _main.IntroGap is var gap && gap != 0)
                Flat(MainWindow.GapLabel(gap), () => { var by = -gap - Library.Data.LyricOffsets.GetValueOrDefault(nudgeKey); if (by != 0) Nudge(by); });
            if (!_own || _main.LyricsAudio)
            {
                Flat(L.T("Find other lyrics…"), () => { popup.IsOpen = false; if (_own) _main.FindLyricsIn(this); else FindRemoteLyrics(); });
                Flat(L.T("Reload lyrics"), () => { popup.IsOpen = false; if (_own) _main.ReloadOwnLyrics(); else RetryRemote(); });
                if (_own && !nudgeKey.Contains("://")) Flat(L.T("Open lyrics file…"), () => { popup.IsOpen = false; _main.OpenLyricsFileIn(this); });
            }
        }

        Head("Lyrics source");
        var src = new ComboBox { Style = St("Dropdown") };
        foreach (var (name, value) in sources) src.Items.Add(new ComboBoxItem { Content = name, Tag = value });
        src.SelectedItem = src.Items.Cast<ComboBoxItem>().FirstOrDefault(i => (string)i.Tag == Source);
        src.SelectionChanged += (_, _) => { if (src.SelectedItem is ComboBoxItem { Tag: string v } && v != Source) { Settings.Set("lyricswin.source", v); _ = Refresh(); } };
        panel.Children.Add(src);

        Head("Visualization");
        var viz = new CheckBox { Style = St("ToggleSwitch"), IsChecked = Settings.Bool("lyricswin.viz") };
        viz.Click += (_, _) => Settings.Set("lyricswin.viz", viz.IsChecked == true);
        Row("Visualizer behind the lyrics", viz);

        var top = new CheckBox { Style = St("ToggleSwitch"), IsChecked = Topmost };
        top.Click += (_, _) => SetTop(top.IsChecked == true);
        Head("Window");
        var showLyr = new CheckBox { Style = St("ToggleSwitch"), IsChecked = !Mini };
        showLyr.Click += (_, _) => Settings.Set("lyricswin.showlyrics", showLyr.IsChecked == true);
        Row("Show lyrics", showLyr);
        var fewer = new CheckBox { Style = St("ToggleSwitch"), IsChecked = Settings.Bool("lyricswin.fewer") };
        fewer.Click += (_, _) => Settings.Set("lyricswin.fewer", fewer.IsChecked == true);
        Row("One line less while playing", fewer);
        Row("Keep window above other windows", top);
        var full = new Button { Style = St("FlatButton"), Content = L.T("Fullscreen") + "  ·  F11", Padding = new Thickness(8, 8, 8, 8), HorizontalContentAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 6, 0, 0) };
        full.Click += (_, _) => { popup.IsOpen = false; ToggleFullscreen(); };
        panel.Children.Add(full);

        popup.Opened += (_, _) =>
        {
            top.IsChecked = _pin.IsChecked = Topmost;
            if (Motion.ByPointer) Motion.Pop(card, dy: -6, scale: 0.97, origin: new Point(0, 0));
            if (toSource) Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() => src.BringIntoView()));
        };
        popup.IsOpen = true;
    }

    void ShowLyrics(object state, Action? retry = null, Action? search = null)
    {
        if (Equals(state, _shown) && (retry != null) == _shownActions) return;
        (_shown, _shownActions) = (state, retry != null);
        if (state is LyricsDoc doc) _lyrics.Show(doc);
        else
        {
            _lyrics.ShowMessage((string)state);
            if (retry != null) _lyrics.MessageActions(retry, search ?? retry);
        }
    }

    void OnOwnLyrics()
    {
        if (!_own) return;
        if (_key != null && _key == _main.CurrentPath) ShowOwn();
        else _ = Refresh();
    }

    /// <summary>Pylon's own track: exactly what the player's lyrics pane shows, with its Retry / Find lyrics.</summary>
    void ShowOwn()
    {
        var state = _main.LyricsStateNow;
        var retry = state is string m && m == _main.LyricsPane.Message ? _main.LyricsPane.RetryAction : null;
        if (retry == (Action)_main.FindLyrics) retry = () => _main.FindLyricsIn(this);
        ShowLyrics(state, retry, () => _main.FindLyricsIn(this));
    }

    void OnShared(string path, LyricsDoc doc)
    {
        if (_own || path != _key) return;
        CancelLyrics();
        ShowLyrics(doc);
    }

    async void RetryRemote()
    {
        if (_session is not { } session || _for is not { } key || _own) return;
        try { await FindRemote(session, await session.TryGetMediaPropertiesAsync(), key, true); }
        catch (Exception e) when (e is System.Runtime.InteropServices.COMException or InvalidOperationException or UnauthorizedAccessException) { }
    }

    async void FindRemoteLyrics()
    {
        if (_own || _for is not { } key) return;
        var (title, artist) = (_title.Text, _artist.Text);
        var guess = string.IsNullOrWhiteSpace(artist) ? title : $"{artist} - {title}";
        if (DialogWindow.AskName(this, "Find Lyrics", "Artist - Title", "Search Spicy Lyrics and LRCLIB under another name.", "e.g., Daft Punk - Get Lucky", guess) is not { } q || _for != key) return;
        var dash = q.IndexOf(" - ", StringComparison.Ordinal);
        var (qa, qt) = dash > 0 ? (q[..dash].Trim(), q[(dash + 3)..].Trim()) : ("", q.Trim());
        CancelLyrics();
        var cts = _lyricsCts = new CancellationTokenSource();
        ShowLyrics(L.T("Looking for lyrics…"));
        try
        {
            var result = await Lyrics.SearchDetailedAsync(title, artist, null, _dur, qa, qt, cts.Token, "remote://" + key);
            if (_for != key || _lyricsCts != cts) return;
            if (result.Document is { } doc) { ShowLyrics(doc); Lyrics.Share("remote://" + key, doc); }
            else ShowLyrics(result.ServiceFailed ? L.T("Lyrics services could not be reached. Check your connection and try again.") : L.F("Nothing found for “{0}”.", q), FindRemoteLyrics, FindRemoteLyrics);
        }
        catch (OperationCanceledException) { }
    }

    async Task FindRemote(GlobalSystemMediaTransportControlsSession session, GlobalSystemMediaTransportControlsSessionMediaProperties props, string key, bool fresh)
    {
        CancelLyrics();
        var cts = _lyricsCts = new CancellationTokenSource();
        try
        {
            ShowLyrics(L.T("Looking for lyrics…"));
            var length = await Duration(session, () => _for != key);
            if (_for != key || _lyricsCts != cts) return;
            var tags = _main.RemotePane is { SpotifyId: { } id } r && r.LyricsKey == _key ? "spotify:track:" + id : await RemoteView.SpotifyTags(session, props.Title);
            if (_for != key || _lyricsCts != cts) return;
            var result = await Lyrics.FindDetailedAsync(_key!, props.Title, props.Artist, props.AlbumTitle, length, tags, cts.Token,
                early => { if (_for == key && _lyricsCts == cts && !cts.IsCancellationRequested) ShowLyrics(early); }, fresh);
            if (_for != key || _lyricsCts != cts) return;
            if (result.Document is { } doc)
            {
                if (!ReferenceEquals(_shown, doc)) ShowLyrics(doc);
                if (fresh) Lyrics.Share("remote://" + key, doc);
            }
            else ShowLyrics(Lyrics.Missing(result.ServiceFailed, false), RetryRemote, FindRemoteLyrics);
        }
        catch (Exception e) when (e is System.Runtime.InteropServices.COMException or InvalidOperationException or UnauthorizedAccessException or OperationCanceledException) { }
    }

    void ShowTrack(string title, string? artist, ImageSource? cover)
    {
        _title.Text = title;
        _artist.Text = artist ?? "";
        _stageLine.Text = string.IsNullOrEmpty(artist) ? title : title + " · " + artist;
        if (_cover.Source == cover) return;
        _cover.Source = _bigCover.Source = cover;
        if (_bg == "cover") _back.SetImage(cover);
        var accent = (TryFindResource("Accent") as SolidColorBrush)?.Color ?? Colors.Orange;
        (_c1, _c2) = cover is BitmapSource bmp ? SceneView.Palette(bmp, accent) : (accent, accent);
        ApplyAccent();
        _lyrics.SetCover(cover as BitmapSource);
        _grad.Fill = new LinearGradientBrush(new GradientStopCollection { new(Dim(_c1, 0.65), 0), new(Dim(_c2, 0.28), 0.6), new(Dim(_c2, 0.08), 1) }, 90);
        _blobs.SetCover(cover as BitmapSource);
        _viz.SetCover(cover as BitmapSource);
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
            var own = src == "pylon" || src == "auto" && _main.LyricsOwn;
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
                CancelLyrics();
                _key = _main.CurrentPath;
                _for = "pylon:" + _key;
                if (_key == null) { ShowTrack("", null, null); ShowLyrics(L.T("Nothing is playing. Start a song in Pylon or another app.")); return; }
                var (title, artist) = _main.LyricsTrack;
                ShowTrack(title, artist, _main.ArtImage.Source);
                ShowOwn();
                return;
            }
            if (session == null) { CancelLyrics(); _for = _key = null; _dur = 0; ShowTrack("", null, null); ShowLyrics(L.T("Nothing is playing. Start a song in Pylon or another app.")); return; }
            var est = Now;
            var wasPlaying = _playing;
            var (p, nowPlaying, rate) = RemoteView.Position(session, est, ref _updated);
            var err = p - est;
            (_position, _playing, _rate) = wasPlaying && nowPlaying && Math.Abs(err) < 1 ? (est + err * 0.2, true, rate) : (p, nowPlaying, rate);
            _at = DateTime.UtcNow;
            var timeline = session.GetTimelineProperties();
            _dur = (timeline.EndTime - timeline.StartTime).TotalSeconds;
            var info = session.GetPlaybackInfo();
            _ctl = (info.IsShuffleActive == true, info.AutoRepeatMode, info.Controls.IsShuffleEnabled, info.Controls.IsRepeatEnabled);
            var props = await session.TryGetMediaPropertiesAsync();
            if (string.IsNullOrWhiteSpace(props.Title)) { _for = _key = null; ShowTrack("", null, null); ShowLyrics(L.T("Nothing is playing. Start a song in Pylon or another app.")); return; }
            var key = $"{props.Artist}|{props.Title}";
            if (key == _for) return;
            (_for, _key) = (key, "remote://" + key);
            CancelLyrics();
            _updated = default;
            if (!_playing) _position = timeline.Position.TotalSeconds;
            var thumb = await Thumbnail(props);
            if (_for != key) return;
            ShowTrack(props.Title, props.Artist, thumb);
            _ = LateCover(session, key, props.Title, props.Artist, thumb);
            _ = FindRemote(session, props, key, false);
        }
        catch (Exception e) when (e is System.Runtime.InteropServices.COMException or InvalidOperationException or UnauthorizedAccessException or OperationCanceledException) { }
    }

    async Task LateCover(GlobalSystemMediaTransportControlsSession session, string key, string title, string artist, ImageSource? first)
    {
        if (await FreshThumbnail(session, () => _for != key, first) is { } art && _for == key) ShowTrack(title, artist, art);
    }

    internal static async Task<ImageSource?> FreshThumbnail(GlobalSystemMediaTransportControlsSession session, Func<bool> stale, ImageSource? current)
    {
        foreach (var delay in new[] { 700, 2000 })
        {
            await Task.Delay(delay);
            if (stale()) return null;
            try { if (await Thumbnail(await session.TryGetMediaPropertiesAsync()) is { } art && !SamePixels(art, current)) return art; }
            catch (System.Runtime.InteropServices.COMException) { }
        }
        return null;
    }

    static bool SamePixels(ImageSource a, ImageSource? b)
    {
        if (a is not BitmapSource x || b is not BitmapSource y || x.PixelWidth != y.PixelWidth || x.PixelHeight != y.PixelHeight || x.Format != y.Format) return false;
        var stride = (x.PixelWidth * x.Format.BitsPerPixel + 7) / 8;
        byte[] p = new byte[stride * x.PixelHeight], q = new byte[p.Length];
        x.CopyPixels(p, stride, 0);
        y.CopyPixels(q, stride, 0);
        return p.AsSpan().SequenceEqual(q);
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
