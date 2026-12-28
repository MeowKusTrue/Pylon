using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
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
/// Spotify's Web API, only for what Windows' media session can't tell: the queue, and skipping ahead in it. Sign-in is
/// PKCE in the browser (no secret, the password never passes through Pylon) with the user's own free Spotify app: its
/// Client ID is the one under Settings → Online → Spotify, with <see cref="Redirect"/> added as a redirect URI. The
/// refresh token stays in the profile folder.
/// </summary>
public static class SpotifyApi
{
    /// <summary>Sign-in comes back here; the same address has to be in the Spotify app's redirect URIs (port: a setting).</summary>
    public static string Redirect => $"http://127.0.0.1:{Port}/callback";
    static int Port => Settings.Int("spotify.port") is var p and > 1023 and < 65536 ? p : 47851;

    /// <summary>Why the last sign-in failed, for the message.</summary>
    public static string? LastError { get; private set; }
    static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(10) };
    static string TokenFile => Path.Combine(Library.Dir, "spotify-token.txt");
    static string? _access;
    static DateTime _expires;

    /// <summary>Pylon's own Spotify app (public, as every PKCE client id is); someone's own one from Settings wins.</summary>
    const string BuiltInClientId = "ae79aa1662d344b1933ed55be753f2db";

    public static string ClientId => Settings.Str("lyrics.spotifyid").Trim() is { Length: > 0 } own ? own : BuiltInClientId;
    public static bool SignedIn => File.Exists(TokenFile);

    public record Song(string Id, string Title, string Artist, string? Art, double Seconds);

    /// <summary>Opens Spotify's sign-in page and waits (up to 3 minutes) for it to come back to Pylon.</summary>
    public static async Task<bool> SignInAsync()
    {
        if (ClientId.Length == 0) return false;
        var verifier = Base64Url(RandomNumberGenerator.GetBytes(48));
        var challenge = Base64Url(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));
        var state = Base64Url(RandomNumberGenerator.GetBytes(12));
        LastError = null;
        var listener = new TcpListener(IPAddress.Loopback, Port); // a plain socket: no URL reservation or admin rights
        try { listener.Start(); }
        catch (SocketException)
        {
            LastError = L.F("Port {0} is taken by another program. Pick another one in Settings → Online → Spotify and add http://127.0.0.1:<port>/callback to your Spotify app.", Port);
            return false;
        }
        try
        {
            Process.Start(new ProcessStartInfo("https://accounts.spotify.com/authorize?" + Query(("client_id", ClientId), ("response_type", "code"),
                ("redirect_uri", Redirect), ("code_challenge_method", "S256"), ("code_challenge", challenge), ("state", state),
                ("scope", "user-read-playback-state user-modify-playback-state user-read-currently-playing"))) { UseShellExecute = true });
            using var cts = new CancellationTokenSource(TimeSpan.FromMinutes(3));
            while (true)
            {
                using var client = await listener.AcceptTcpClientAsync(cts.Token);
                using var stream = client.GetStream();
                var buf = new byte[4096];
                var n = await stream.ReadAsync(buf, cts.Token);
                var path = Encoding.ASCII.GetString(buf, 0, n).Split(' ').ElementAtOrDefault(1) ?? "";
                if (!path.StartsWith("/callback")) { await Reply(stream, "", cts.Token); continue; } // the browser's favicon request
                var q = Parse(path);
                var code = q.GetValueOrDefault("state") == state ? q.GetValueOrDefault("code") : null;
                var ok = code != null && await TokenAsync([("grant_type", "authorization_code"), ("code", code), ("redirect_uri", Redirect), ("client_id", ClientId), ("code_verifier", verifier)], false);
                await Reply(stream, L.T(ok ? "Pylon is connected to Spotify. You can close this tab." : "Spotify sign-in didn't finish. Try again from Pylon."), cts.Token);
                return ok;
            }
        }
        catch (Exception e) when (e is OperationCanceledException or IOException or SocketException or System.ComponentModel.Win32Exception) { return false; }
        finally { listener.Stop(); }
    }

    static async Task Reply(Stream stream, string text, CancellationToken ct)
    {
        var body = Encoding.UTF8.GetBytes($"<!doctype html><meta charset=utf-8><title>Pylon</title><body style=\"font:17px system-ui;background:#111;color:#eee;padding:48px\">{WebUtility.HtmlEncode(text)}");
        await stream.WriteAsync(Encoding.ASCII.GetBytes($"HTTP/1.1 200 OK\r\nContent-Type: text/html; charset=utf-8\r\nContent-Length: {body.Length}\r\nConnection: close\r\n\r\n"), ct);
        await stream.WriteAsync(body, ct);
    }

    public static void SignOut()
    {
        _access = null;
        _volDenied = false;
        try { File.Delete(TokenFile); } catch (IOException) { }
    }

    static async Task<bool> TokenAsync((string, string)[] form, bool refreshing)
    {
        try
        {
            using var res = await Http.PostAsync("https://accounts.spotify.com/api/token", new FormUrlEncodedContent(form.Select(f => KeyValuePair.Create(f.Item1, f.Item2))));
            if (!res.IsSuccessStatusCode)
            {
                if (refreshing && res.StatusCode == HttpStatusCode.BadRequest) SignOut(); // revoked: sign in again
                return false;
            }
            using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync());
            _access = doc.RootElement.GetProperty("access_token").GetString();
            _expires = DateTime.UtcNow.AddSeconds(doc.RootElement.GetProperty("expires_in").GetInt32() - 60);
            if (doc.RootElement.TryGetProperty("refresh_token", out var r) && r.GetString() is { } refresh)
            {
                Directory.CreateDirectory(Library.Dir);
                File.WriteAllText(TokenFile, refresh);
            }
            return true;
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException or IOException or KeyNotFoundException or InvalidOperationException) { return false; }
    }

    static async Task<string?> AccessAsync()
    {
        if (_access != null && DateTime.UtcNow < _expires) return _access;
        if (!SignedIn || ClientId.Length == 0) return null;
        string refresh;
        try { refresh = File.ReadAllText(TokenFile).Trim(); }
        catch (IOException) { return null; }
        return await TokenAsync([("grant_type", "refresh_token"), ("refresh_token", refresh), ("client_id", ClientId)], true) ? _access : null;
    }

    /// <summary>The song playing and the ones after it; null when not signed in, offline, or Spotify plays nothing.</summary>
    public static async Task<(Song? Now, List<Song> Next)?> QueueAsync()
    {
        if (await AccessAsync() is not { } token) return null;
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, "https://api.spotify.com/v1/me/player/queue");
            req.Headers.Authorization = new("Bearer", token);
            using var res = await Http.SendAsync(req);
            if (res.StatusCode == HttpStatusCode.Unauthorized) { _access = null; return null; }
            if (!res.IsSuccessStatusCode) return null;
            using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync());
            var root = doc.RootElement;
            return (root.TryGetProperty("currently_playing", out var cur) ? ToSong(cur) : null,
                root.TryGetProperty("queue", out var q) && q.ValueKind == JsonValueKind.Array ? [.. q.EnumerateArray().Select(ToSong).OfType<Song>()] : []);
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException or InvalidOperationException) { return null; }
    }

    static Song? ToSong(JsonElement t)
    {
        if (t.ValueKind != JsonValueKind.Object) return null;
        var by = t.TryGetProperty("artists", out var a) && a.ValueKind == JsonValueKind.Array ? string.Join(", ", a.EnumerateArray().Select(x => Str(x, "name")))
            : t.TryGetProperty("show", out var show) ? Str(show, "name") : ""; // a podcast episode
        var holder = t.TryGetProperty("album", out var album) ? album : t;
        var art = holder.TryGetProperty("images", out var im) && im.ValueKind == JsonValueKind.Array && im.GetArrayLength() > 0 ? Str(im[im.GetArrayLength() - 1], "url") : null; // the smallest
        return new Song(Str(t, "id"), Str(t, "name"), by, art, t.TryGetProperty("duration_ms", out var d) && d.ValueKind == JsonValueKind.Number ? d.GetDouble() / 1000 : 0);
    }

    /// <summary>A Web API call as the signed-in user; null when not signed in, offline, or Spotify said no (404 / 403).</summary>
    public static async Task<JsonDocument?> GetAsync(string pathAndQuery)
    {
        if (await AccessAsync() is not { } token) return null;
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, pathAndQuery.StartsWith("https://") ? pathAndQuery : "https://api.spotify.com/v1/" + pathAndQuery);
            req.Headers.Authorization = new("Bearer", token);
            using var res = await Http.SendAsync(req);
            if (res.StatusCode == HttpStatusCode.Unauthorized) { _access = null; return null; }
            return res.IsSuccessStatusCode ? JsonDocument.Parse(await res.Content.ReadAsStringAsync()) : null;
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException) { return null; }
    }

    /// <summary>Skips ahead to the queued song <paramref name="times"/> places on. Spotify allows it with Premium only.</summary>
    public static async Task<HttpStatusCode?> SkipAsync(int times)
    {
        if (await AccessAsync() is not { } token) return null;
        try
        {
            for (var k = 0; k < times; k++)
            {
                using var req = new HttpRequestMessage(HttpMethod.Post, "https://api.spotify.com/v1/me/player/next");
                req.Headers.Authorization = new("Bearer", token);
                using var res = await Http.SendAsync(req);
                if (!res.IsSuccessStatusCode) return res.StatusCode;
                await Task.Delay(300); // Spotify applies them in order only with a little room
            }
            return HttpStatusCode.OK;
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException) { return null; }
    }

    static long _volAt;
    static bool _volDenied;
    static long _volDeniedUntil;
    static string? _volDevice, _volDeniedDevice;
    static CancellationTokenSource? _volCts;

    /// <summary>The volume was just set here: the next reads may still show the old one.</summary>
    public static bool VolumeRecent => Environment.TickCount64 - _volAt < 1500;

    /// <summary>The active device's volume, 0..1; null when not signed in, offline, no device, the device can't change it, or the account isn't Premium.</summary>
    public static async Task<double?> VolumeAsync()
    {
        if (_volDenied || !SignedIn) return null;
        using var doc = await GetAsync("me/player");
        JsonElement d = default;
        var has = doc?.RootElement.TryGetProperty("device", out d) == true && d.ValueKind == JsonValueKind.Object;
        _volDevice = has ? Str(d, "id") : null;
        if (has && Environment.TickCount64 < _volDeniedUntil)
        {
            if (_volDevice == _volDeniedDevice) return null;
            _volDeniedUntil = 0;
        }
        return has
            && d.TryGetProperty("supports_volume", out var s) && s.ValueKind == JsonValueKind.True
            && d.TryGetProperty("volume_percent", out var p) && p.ValueKind == JsonValueKind.Number ? p.GetDouble() / 100 : null;
    }

    public static async void SetVolume(double v)
    {
        _volAt = Environment.TickCount64;
        _volCts?.Cancel();
        var cts = _volCts = new CancellationTokenSource();
        try
        {
            await Task.Delay(150, cts.Token);
            if (await AccessAsync() is not { } token) return;
            using var req = new HttpRequestMessage(HttpMethod.Put, "https://api.spotify.com/v1/me/player/volume?volume_percent=" + (int)Math.Round(Math.Clamp(v, 0, 1) * 100));
            req.Headers.Authorization = new("Bearer", token);
            using var res = await Http.SendAsync(req, cts.Token);
            if (res.StatusCode == HttpStatusCode.Unauthorized) _access = null;
            else if (res.StatusCode == HttpStatusCode.Forbidden)
            {
                using var body = JsonDocument.Parse(await res.Content.ReadAsStringAsync(cts.Token));
                if (body.RootElement.TryGetProperty("error", out var er) && er.ValueKind == JsonValueKind.Object && Str(er, "reason") == "PREMIUM_REQUIRED") _volDenied = true;
                else (_volDeniedUntil, _volDeniedDevice) = (Environment.TickCount64 + 600000, _volDevice);
            }
            _volAt = Environment.TickCount64;
        }
        catch (Exception e) when (e is OperationCanceledException or HttpRequestException or JsonException) { }
    }

    static string Str(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
    static string Base64Url(byte[] b) => Convert.ToBase64String(b).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    static string Query(params (string K, string V)[] q) => string.Join("&", q.Select(p => p.K + "=" + Uri.EscapeDataString(p.V)));
    static Dictionary<string, string> Parse(string path) =>
        path.Split('?', 2) is [_, var qs] ? qs.Split('&').Select(p => p.Split('=', 2)).Where(p => p.Length == 2).ToDictionary(p => p[0], p => Uri.UnescapeDataString(p[1])) : [];
}

/// <summary>The two small buttons beside every lyrics view: the style popup (settings changed on the spot) and "Lyrics only".</summary>
public static class LyricsTools
{
    static readonly string[] Keys = ["lyrics.style", "lyrics.font", "lyrics.color", "lyrics.align", "lyrics.translation"];

    static Button Btn(string glyph, string tip) =>
        new() { Style = (Style)Application.Current.FindResource("IconButton"), Tag = glyph, Padding = new Thickness(3, 2, 3, 2), ToolTip = L.T(tip), VerticalAlignment = VerticalAlignment.Center };

    static LyricsTools() => Settings.Register(new Opt { Kind = OptKind.Segmented, Key = "lyrics.align", Label = "Alignment", Default = "Left", Options = ["Left", "Center", "Right"] });

    public static void AddRows(Panel host)
    {
        foreach (var k in Keys) if (Settings.Find(k) is { } o) host.Children.Add(OptView.Row(o, 0, stacked: true));
    }

    public static Button StyleButton()
    {
        var b = Btn("sliders-horizontal", "Style right here");
        var list = new StackPanel();
        var card = new Border { Child = list, Width = 340, Padding = new Thickness(18, 14, 18, 4), Margin = new Thickness(16), CornerRadius = new CornerRadius(10),
            Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 15, ShadowDepth = 8, Direction = 270, Opacity = 0.46 } };
        card.SetResourceReference(Border.BackgroundProperty, "MenuBg");
        var popup = new Popup { PlacementTarget = b, Placement = PlacementMode.Bottom, AllowsTransparency = true, StaysOpen = false, Child = card };
        b.Click += (_, _) =>
        {
            if (popup.IsOpen) return;
            list.Children.Clear();
            AddRows(list);
            popup.IsOpen = true;
            Motion.Pop(card, dy: -10, scale: 0.95, origin: new Point(0.5, 0));
        };
        return b;
    }

    public static ToggleButton VizButton()
    {
        var b = new ToggleButton { Style = (Style)Application.Current.FindResource("IconButton"), Tag = "waveform", Padding = new Thickness(3, 2, 3, 2), ToolTip = L.T("Visualization"), VerticalAlignment = VerticalAlignment.Center };
        void Mark() => b.IsChecked = SceneView.On || Spectrum.On;
        Mark();
        Settings.Changed += _ => Mark();
        PowerPolicy.Changed += Mark;
        b.Click += (_, _) => { Mark(); VizPanel.Show(b, PlacementMode.Bottom); };
        return b;
    }

    public static Button OnlyButton(Action open)
    {
        var b = Btn("microphone-stage", "Lyrics only");
        b.Click += (_, _) => open();
        return b;
    }
}

/// <summary>
/// The remote: while Pylon plays nothing and another app does (Spotify first, else Yandex Music, a browser…), the stage
/// shows that app's song, cover and synced lyrics, with its play / pause, previous / next, shuffle, repeat and seeking,
/// all through Windows' media session (what the volume flyout uses). Signed in to Spotify, a Queue tab shows what comes
/// next. Windows reports the position only on changes, so it runs on between reports from when it was given.
/// </summary>
public sealed class RemoteView : Grid
{
    GlobalSystemMediaTransportControlsSessionManager? _manager;
    GlobalSystemMediaTransportControlsSession? _session;
    readonly DispatcherTimer _poll;
    readonly Backdrop _backdrop = new() { Opacity = 0.32 };
    readonly Image _cover = new() { Stretch = Stretch.UniformToFill };
    readonly Border _art;
    readonly TextBlock _app = new() { FontSize = 13, Margin = new Thickness(0, 22, 0, 4), HorizontalAlignment = HorizontalAlignment.Center };
    readonly TextBlock _title = new() { FontSize = 24, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis, HorizontalAlignment = HorizontalAlignment.Center };
    readonly TextBlock _artist = new() { FontSize = 16, TextTrimming = TextTrimming.CharacterEllipsis, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 2, 0, 14) };
    readonly SeekBar _seek = new() { Margin = new Thickness(0, 0, 0, 2) };
    readonly TextBlock _time = new() { FontSize = 12 }, _length = new() { FontSize = 12, HorizontalAlignment = HorizontalAlignment.Right };
    readonly ToggleButton _play, _shuffle, _repeat;
    readonly LyricsView _lyrics = new();
    readonly StackPanel _queue = new();
    readonly ScrollViewer _queueScroll;
    readonly Button _lyricsTab, _queueTab, _mixerTab;
    readonly StackPanel _mixer = new();
    readonly ScrollViewer _mixerScroll;
    readonly ComboBox _presets = new() { MinWidth = 160, Margin = new Thickness(0, 0, 4, 0), ToolTip = L.T("Presets") };
    readonly DispatcherTimer _mixPoll;
    readonly List<MixRow> _rows = [];
    readonly HashSet<string> _group = new(StringComparer.OrdinalIgnoreCase);
    Dictionary<string, bool>? _soloWas;
    string? _solo;
    bool _syncing, _autoMixer;
    string? _for;
    CancellationTokenSource? _lyricsCts;

    void CancelLyrics() { _lyricsCts?.Cancel(); _lyricsCts?.Dispose(); _lyricsCts = null; }
    double _position, _length0, _rate = 1;
    DateTime _at;
    DateTimeOffset _updated;
    bool _playing, _busy, _again;
    GlobalSystemMediaTransportControlsSession? _hooked;
    List<SpotifyApi.Song> _next = [];
    string? _spotifyId;
    readonly StackPanel _lyricTools = new() { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) };
    readonly StackPanel _volRow = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 12, 0, 0), Visibility = Visibility.Collapsed };
    readonly VolumeBar _vol = new() { VerticalAlignment = VerticalAlignment.Center, AutomationMaximum = 100 };
    readonly ToggleButton _volMute = new() { Tag = "speaker-high", Padding = new Thickness(3, 2, 3, 2), Margin = new Thickness(0, 0, 8, 0), ToolTip = L.T("Mute"), VerticalAlignment = VerticalAlignment.Center };
    readonly Spectrum _viz = new() { Height = 64, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(40, 0, 40, 14), Opacity = 0.5 };
    readonly SceneView _scene = new() { Opacity = SceneView.Brightness };
    readonly Grid _layout;
    string? _proc;
    bool _spotify, _webVol;
    double _muteWas;
    long _audioAt, _ctlAt;
    uint _pid;
    readonly System.Windows.Shapes.Rectangle _bg = new();

    /// <summary>Another app is playing something this view can show.</summary>
    public bool HasSession => _session != null && _for != null;

    /// <summary>A session appeared, changed or went away: the host shows or hides this view.</summary>
    public event Action? AvailabilityChanged;

    /// <summary>The close button: the host goes back to what it showed before.</summary>
    public event Action? Closed;

    readonly StackPanel _left;
    readonly TextBlock _empty = new() { FontSize = 14, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 14) };

    /// <summary>The host wants to know about other players (Pylon idle, window awake): polls every 1.5 s, else nothing.</summary>
    public bool Watching { get => _poll.IsEnabled; set { if (value == _poll.IsEnabled) return; _poll.IsEnabled = value; if (value) _ = Refresh(); else { Hook(null); if (!Motion.Asleep) Unsolo(); } } }

    double Now => _position + (_playing ? (DateTime.UtcNow - _at).TotalSeconds * _rate : 0);

    public string? LyricsKey => _for == null ? null : "remote://" + _for;

    internal string TitleText => _title.Text;
    internal string ArtistText => _artist.Text;
    internal string AppText => _app.Text;
    internal ImageSource? CoverImage => _cover.Source;
    internal bool Playing => _playing;
    internal bool VizPlaying => _playing && (Spectrum.On || SceneView.On);
    internal uint? TapPid => _viz.Active || _scene.Active ? _pid : null;
    internal string? SpotifyId => _spotifyId;
    internal string? Proc => _proc;
    internal string? LineAtMouse => _lyrics.LineAtMouse;
    internal int? VolumePercent => _volRow.Visibility == Visibility.Visible ? (int)Math.Round(_vol.Value * 100) : null;

    internal void OpenInApp()
    {
        if (_proc == null) return;
        var procs = Process.GetProcessesByName(_proc);
        try
        {
            foreach (var p in procs)
                if (p.MainWindowHandle != IntPtr.Zero)
                {
                    ShowWindow(p.MainWindowHandle, 9);
                    SetForegroundWindow(p.MainWindowHandle);
                    return;
                }
        }
        finally { foreach (var p in procs) p.Dispose(); }
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool ShowWindow(IntPtr window, int command);
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr window);

    internal async void ReloadLyrics()
    {
        if (_session is not { } session || _for is not { } key) return;
        try { await LoadTrack(session, await session.TryGetMediaPropertiesAsync(), key, fresh: true); }
        catch (System.Runtime.InteropServices.COMException) { }
    }

    /// <summary>The Spotify id of what Spotify plays (signed in), as the tag the lyrics lookup takes; "" otherwise.</summary>
    internal static async Task<string> SpotifyTags(GlobalSystemMediaTransportControlsSession session, string title)
    {
        if (!SpotifyApi.SignedIn || !session.SourceAppUserModelId.Contains("Spotify", StringComparison.OrdinalIgnoreCase)) return "";
        var q = await SpotifyApi.QueueAsync();
        return q?.Now is { } now && Norm(now.Title) == Norm(title) ? "spotify:track:" + now.Id : "";
    }

    static string Norm(string t) => new([.. t.Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant)]);

    internal async void FindOtherLyrics()
    {
        if (_for is not { } key) return;
        var guess = string.IsNullOrWhiteSpace(_artist.Text) ? _title.Text : $"{_artist.Text} - {_title.Text}";
        if (DialogWindow.AskName(Window.GetWindow(this)!, "Find Lyrics", "Artist - Title", "Search Spicy Lyrics and LRCLIB under another name.", "e.g., Daft Punk - Get Lucky", guess) is not { } q || _for != key) return;
        var dash = q.IndexOf(" - ", StringComparison.Ordinal);
        var (artist, title) = dash > 0 ? (q[..dash].Trim(), q[(dash + 3)..].Trim()) : ("", q.Trim());
        CancelLyrics();
        var cts = _lyricsCts = new CancellationTokenSource();
        _lyrics.ShowMessage(L.T("Looking for lyrics…"));
        try
        {
            var result = await Lyrics.SearchDetailedAsync(_title.Text, _artist.Text, null, _length0, artist, title, cts.Token, "remote://" + key);
            if (_for != key || _lyricsCts != cts) return;
            if (result.Document is { } doc) { _lyrics.Show(doc); Lyrics.Share("remote://" + key, doc); }
            else
            {
                _lyrics.ShowMessage(result.ServiceFailed ? L.T("Lyrics services could not be reached. Check your connection and try again.") : L.F("Nothing found for “{0}”.", q));
                _lyrics.MessageActions(FindOtherLyrics, FindOtherLyrics);
            }
        }
        catch (OperationCanceledException) { }
    }

    void OnShared(string path, LyricsDoc doc)
    {
        if (path != LyricsKey || ReferenceEquals(_lyrics.Doc, doc)) return;
        CancelLyrics();
        _lyrics.Show(doc);
    }

    public RemoteView()
    {
        _bg.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, "StageBg");
        Children.Add(_bg);
        Children.Add(_backdrop);
        Children.Add(_scene);
        Children.Add(_viz);

        _art =new Border { Width = 300, Height = 300, CornerRadius = new CornerRadius(12), ClipToBounds = true, Child = _cover, HorizontalAlignment = HorizontalAlignment.Center };
        _art.SetResourceReference(Border.BackgroundProperty, "BgB1");
        _cover.Clip = new RectangleGeometry(new Rect(0, 0, 300, 300), 12, 12);
        _app.SetResourceReference(TextBlock.ForegroundProperty, "FgA3");
        _title.SetResourceReference(TextBlock.ForegroundProperty, "FgA0");
        _artist.SetResourceReference(TextBlock.ForegroundProperty, "FgA2");
        _time.SetResourceReference(TextBlock.ForegroundProperty, "FgA3");
        _length.SetResourceReference(TextBlock.ForegroundProperty, "FgA3");
        _seek.Seek += v => { if (_length0 > 0) { _position = v * _length0; _at = DateTime.UtcNow; _ = _session?.TryChangePlaybackPositionAsync(TimeSpan.FromSeconds(_position).Ticks); } };

        _shuffle = new ToggleButton { Style = (Style)Application.Current.FindResource("IconButton"), Tag = "shuffle", Padding = new Thickness(3, 2, 3, 2), ToolTip = L.T("Shuffle") };
        _repeat = new ToggleButton { Style = (Style)Application.Current.FindResource("IconButton"), Tag = "repeat", Padding = new Thickness(3, 2, 3, 2), ToolTip = L.T("Repeat") };
        _play = new ToggleButton { Style = (Style)Application.Current.FindResource("PlayButton"), Margin = new Thickness(12, 0, 12, 0) };
        var prev = new Button { Style = (Style)Application.Current.FindResource("IconButton"), Tag = "skip-back-fill", Padding = new Thickness(3, 2, 3, 2), ToolTip = L.T("Previous") };
        var next = new Button { Style = (Style)Application.Current.FindResource("IconButton"), Tag = "skip-forward-fill", Padding = new Thickness(3, 2, 3, 2), ToolTip = L.T("Next") };
        _play.Click += (_, _) => TogglePlay();
        prev.Click += (_, _) => Previous();
        next.Click += (_, _) => Next();
        _shuffle.Click += (_, _) => { _ctlAt = Environment.TickCount64; _ = _session?.TryChangeShuffleActiveAsync(_shuffle.IsChecked == true); };
        _repeat.Click += (_, _) => { _ctlAt = Environment.TickCount64; _repeat.Tag = "repeat"; _ = _session?.TryChangeAutoRepeatModeAsync(_repeat.IsChecked == true ? Windows.Media.MediaPlaybackAutoRepeatMode.List : Windows.Media.MediaPlaybackAutoRepeatMode.None); };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 10, 0, 0) };
        foreach (var b in new Control[] { _shuffle, prev, _play, next, _repeat }) { b.Margin = new Thickness(b == _play ? 12 : 6, 0, b == _play ? 12 : 6, 0); b.VerticalAlignment = VerticalAlignment.Center; buttons.Children.Add(b); }

        var times = new Grid();
        times.Children.Add(_time);
        times.Children.Add(_length);
        _volMute.Style = (Style)Application.Current.FindResource("IconButton");
        _volMute.Click += (_, _) =>
        {
            var muted = _volMute.IsChecked == true;
            if (_webVol)
            {
                if (muted) _muteWas = _vol.Value;
                var to = muted ? 0 : _muteWas > 0.01 ? _muteWas : 0.5;
                _vol.Value = to;
                SpotifyApi.SetVolume(to);
            }
            else if (_proc is { } app) OtherAudio.Set(app, null, muted);
            else return;
            _vol.Muted = muted;
            _volMute.Tag = muted ? "speaker-x" : "speaker-high";
        };
        _vol.Changed += v =>
        {
            if (_webVol) SpotifyApi.SetVolume(v);
            else if (_proc is { } app) OtherAudio.Set(app, (float)v, null);
        };
        _volRow.Children.Add(_volMute);
        _volRow.Children.Add(_vol);
        var left = _left = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center, Width = 360, Children = { _art, _app, _title, _artist, _seek, times, buttons, _volRow } };

        _lyricsTab = Tab("Lyrics", () => Show(_lyrics));
        _queueTab = Tab("Queue", () => Show(_queueScroll));
        _mixerTab = Tab("Mixer", () => Show(_mixerScroll));
        _queueScroll = new ScrollViewer { Content = _queue, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Visibility = Visibility.Collapsed, Margin = new Thickness(0, 12, 0, 0) };
        var groupPlay = new Button { Content = L.T("Group: play/pause"), Style = (Style)Application.Current.FindResource("SecondaryButton"), Height = 32, Padding = new Thickness(14, 0, 14, 0), Margin = new Thickness(0, 0, 12, 0) };
        groupPlay.Click += (_, _) => GroupPlay();
        _presets.Style = (Style)Application.Current.FindResource("Dropdown");
        _presets.SelectionChanged += (_, _) => { if (!_syncing && !_presets.IsDropDownOpen && _presets.SelectedItem is ComboBoxItem { Content: string name }) ApplyPreset(name); };
        var savePreset = new Button { Style = (Style)Application.Current.FindResource("IconButton"), Tag = "floppy-disk", Padding = new Thickness(3, 2, 3, 2), ToolTip = L.T("Save preset") };
        var deletePreset = new Button { Style = (Style)Application.Current.FindResource("IconButton"), Tag = "trash", Padding = new Thickness(3, 2, 3, 2), ToolTip = L.T("Delete preset") };
        savePreset.Click += (_, _) => SavePreset();
        deletePreset.Click += (_, _) => DeletePreset();
        var mixerBar = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 14), Children = { groupPlay, _presets, savePreset, deletePreset } };
        _mixerScroll = new ScrollViewer { Content = new StackPanel { Children = { mixerBar, _empty, _mixer } }, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Visibility = Visibility.Collapsed, Margin = new Thickness(0, 12, 0, 0) };
        _mixerScroll.IsVisibleChanged += (_, _) => { SyncMixPoll(); if (_mixerScroll.IsVisible) RefreshMixer(); };
        _scene.Sung = () => _lyrics.Singing();
        _scene.Toned = () => { _lyrics.Recolor(); ApplyBg(); };
        _scene.CoverInside = inside =>
        {
            _cover.Opacity = inside ? 0 : 1;
            if (inside) _art.Background = Brushes.Transparent;
            else _art.SetResourceReference(Border.BackgroundProperty, "BgB1");
        };
        _scene.Cover = () => _art.IsVisible && _art.ActualWidth > 0 ? _art.TransformToVisual(_scene).TransformBounds(new Rect(_art.RenderSize)) : null;
        _scene.Text = () =>
        {
            Rect Bounds(FrameworkElement e) => e.TransformToVisual(_scene).TransformBounds(new Rect(e.RenderSize));
            return _title.IsVisible && _title.ActualWidth > 0 ? Rect.Union(Bounds(_title), Bounds(_artist)) : null;
        };
        Loaded += (_, _) => { Motion.AsleepChanged -= SyncMixPoll; Motion.AsleepChanged += SyncMixPoll; Settings.Changed -= OnSetting; Settings.Changed += OnSetting; Lyrics.Shared -= OnShared; Lyrics.Shared += OnShared; ApplyBg(); };
        Unloaded += (_, _) => { Motion.AsleepChanged -= SyncMixPoll; Settings.Changed -= OnSetting; Lyrics.Shared -= OnShared; CancelLyrics(); Unsolo(); StopViz(); };
        Application.Current.Exit += (_, _) => Unsolo();
        LoadPresets();
        _lyrics.Clock = () => Now + (LyricsKey is { } k ? Library.Data.LyricOffsets.GetValueOrDefault(k) : 0);
        _lyrics.Seek += s => { s = Math.Max(0, s - (LyricsKey is { } k ? Library.Data.LyricOffsets.GetValueOrDefault(k) : 0)); _position = s; _at = DateTime.UtcNow; _ = _session?.TryChangePlaybackPositionAsync(TimeSpan.FromSeconds(s).Ticks); };
        _lyrics.Length = () => _length0;
        _lyrics.Margin = new Thickness(0, 12, 0, 0);
        _lyricTools.Children.Add(LyricsTools.StyleButton());
        _lyricTools.Children.Add(LyricsTools.VizButton());
        _lyricTools.Children.Add(LyricsTools.OnlyButton(() => (Window.GetWindow(this) as MainWindow)?.OpenLyricsWindow()));
        var tabs = new StackPanel { Orientation = Orientation.Horizontal, Children = { _lyricsTab, _queueTab, _mixerTab, _lyricTools } };
        var right = new DockPanel();
        DockPanel.SetDock(tabs, Dock.Top);
        right.Children.Add(tabs);
        right.Children.Add(new Grid { Children = { _lyrics, _queueScroll, _mixerScroll } });

        var layout = _layout = new Grid { Margin = new Thickness(40, 56, 40, 28), ColumnDefinitions = { new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) }, new ColumnDefinition { Width = new GridLength(1.5, GridUnitType.Star) } } };
        layout.SizeChanged += (_, _) => left.Width = Math.Clamp(layout.ActualWidth * 0.4 - 40, Math.Min(240, layout.ActualWidth * 0.4), 360);
        Grid.SetColumn(right, 1);
        right.Margin = new Thickness(40, 0, 0, 0);
        layout.Children.Add(left);
        layout.Children.Add(right);
        Children.Add(layout);
        _empty.Text = L.T("Nothing is playing in other apps. Start a song in Spotify, Yandex Music or a browser, and it shows here.");
        _empty.SetResourceReference(TextBlock.ForegroundProperty, "FgA2");
        var close = new Button { Style = (Style)Application.Current.FindResource("IconButton"), Tag = "x", Padding = new Thickness(3, 2, 3, 2),
            HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 14, 16, 0), ToolTip = L.T("Close") };
        close.Click += (_, _) => { CancelLyrics(); Unsolo(); Closed?.Invoke(); };
        Children.Add(close);
        MouseRightButtonUp += (_, e) =>
        {
            DependencyObject? src = e.OriginalSource as DependencyObject;
            while (src != null && src is not Visual) src = LogicalTreeHelper.GetParent(src);
            if (_for == null || src is Visual v && (v.IsDescendantOf(_queueScroll) || v.IsDescendantOf(_mixerScroll)) || Window.GetWindow(this) is not MainWindow w) return;
            w.ShowRemoteMenu(this);
            e.Handled = true;
        };
        Show(_lyrics);
        ShowEmpty();
        SyncMixerTab();

        _poll = new DispatcherTimer(TimeSpan.FromSeconds(1.5), DispatcherPriority.Background, async (_, _) => await Refresh(), Dispatcher) { IsEnabled = false };
        _mixPoll = new DispatcherTimer(TimeSpan.FromSeconds(2), DispatcherPriority.Background, (_, _) => RefreshMixer(), Dispatcher) { IsEnabled = false };
        var tick = new DispatcherTimer(TimeSpan.FromMilliseconds(250), DispatcherPriority.Background, (_, _) => ShowTime(), Dispatcher) { IsEnabled = false };
        IsVisibleChanged += (_, _) => { tick.IsEnabled = IsVisible; if (!IsVisible) StopViz(); else if (_session != null && _for != null) { _audioAt = 0; SyncAudio(true); } _lyrics.Visibility = IsVisible && _lyricsTab.Tag is true ? Visibility.Visible : Visibility.Collapsed; };
    }

    Button Tab(string text, Action click)
    {
        var b = new Button { Content = L.T(text), Style = (Style)Application.Current.FindResource("SecondaryButton"), Height = 32, Padding = new Thickness(16, 0, 16, 0), Margin = new Thickness(0, 0, 8, 0) };
        b.Click += (_, _) => click();
        return b;
    }

    void Show(UIElement page)
    {
        _lyricsTab.Tag = page == _lyrics;
        _lyricTools.Visibility = page == _lyrics && HasSession ? Visibility.Visible : Visibility.Collapsed;
        var animate = Motion.ByPointer && IsVisible && IsLoaded;
        foreach (var (tab, p) in new[] { (_lyricsTab, (UIElement)_lyrics), (_queueTab, _queueScroll), (_mixerTab, _mixerScroll) })
        {
            var on = p == page;
            p.IsHitTestVisible = on;
            if (on) Motion.In(p, dy: 4, spring: Spring.Press, animate: animate);
            else Motion.Out(p, () => p.Visibility = Visibility.Collapsed, dy: 4, spring: Spring.Press, animate: animate);
            if (on) tab.SetResourceReference(BackgroundProperty, "BgRaised");
            else tab.Background = Brushes.Transparent;
            tab.SetResourceReference(Control.ForegroundProperty, on ? "FgA0" : "FgA3");
        }
        if (page == _queueScroll) _ = LoadQueue();
    }

    sealed class MixRow
    {
        public required string App;
        public GlobalSystemMediaTransportControlsSession? Session;
        public readonly TextBlock Name = new() { Width = 130, FontSize = 14, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
        public readonly VolumeBar Volume = new() { VerticalAlignment = VerticalAlignment.Center };
        public readonly ComboBox Rate = new() { Width = 84, Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        public CheckBox Group = null!;
        public ToggleButton Mute = null!, Play = null!;
        public Button Prev = null!, Next = null!, Solo = null!;
    }

    internal sealed record MixPreset(float Volume, bool Muted, bool Group);

    static readonly double[] Rates = [0.5, 0.75, 1, 1.25, 1.5, 2];

    public static string ProcessOf(string aumid)
    {
        var id = aumid.ToLowerInvariant();
        return id.Contains("spotify") ? "Spotify" : id.Contains("msedge") || id.Contains("microsoftedge") ? "msedge" : id.Contains("chrome") ? "chrome"
            : id.Contains("firefox") ? "firefox" : id.Contains("yandex") ? "browser"
            : aumid.Split('!') is not [var package, var app] ? Path.GetFileNameWithoutExtension(aumid)
            : app.Equals("App", StringComparison.OrdinalIgnoreCase) ? package.Split('_')[0].Split('.')[^1] : app;
    }

    static readonly string[] KnownProcesses = ["browser", "chrome", "msedge", "firefox", "spotify"];

    public static bool Same(string process, string guess) =>
        KnownProcesses.Contains(process, StringComparer.OrdinalIgnoreCase) || KnownProcesses.Contains(guess, StringComparer.OrdinalIgnoreCase)
            ? process.Equals(guess, StringComparison.OrdinalIgnoreCase)
            : process.Length >= 4 && guess.Length >= 4 && (process.Contains(guess, StringComparison.OrdinalIgnoreCase) || guess.Contains(process, StringComparison.OrdinalIgnoreCase));

    void SyncMixPoll() => _mixPoll.IsEnabled = _mixerScroll.IsVisible && !Motion.Asleep;

    static void Try(Action act)
    {
        try { act(); }
        catch (Exception e) when (e is System.Runtime.InteropServices.COMException or InvalidOperationException or UnauthorizedAccessException) { }
    }

    bool _mixBusy, _mixAgain;

    async void RefreshMixer()
    {
        if (_mixBusy) { _mixAgain = true; return; }
        _mixBusy = true;
        Dictionary<string, (float Volume, bool Muted)> audio;
        try { audio = await Task.Run(OtherAudio.Apps); }
        finally
        {
            _mixBusy = false;
            if (_mixAgain) { _mixAgain = false; Dispatcher.BeginInvoke(RefreshMixer); }
        }
        var media = new List<(string App, GlobalSystemMediaTransportControlsSession Session)>();
        Try(() =>
        {
            foreach (var s in _manager?.GetSessions() ?? [])
            {
                if (s.SourceAppUserModelId.Contains("Pylon", StringComparison.OrdinalIgnoreCase)) continue;
                var guess = ProcessOf(s.SourceAppUserModelId);
                var app = audio.Keys.FirstOrDefault(a => Same(a, guess)) ?? guess;
                if (!media.Any(m => m.App.Equals(app, StringComparison.OrdinalIgnoreCase))) media.Add((app, s));
            }
        });
        var apps = media.Select(m => m.App).Concat(audio.Keys).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase).ToList();
        if (!apps.SequenceEqual(_rows.Select(r => r.App), StringComparer.OrdinalIgnoreCase))
        {
            _rows.Clear();
            _mixer.Children.Clear();
            foreach (var app in apps) _rows.Add(AddRow(app));
        }
        foreach (var r in _rows)
        {
            r.Session = media.FirstOrDefault(m => m.App.Equals(r.App, StringComparison.OrdinalIgnoreCase)).Session;
            UpdateRow(r, audio);
        }
        if (_session != null && _for != null) SyncAudio(true, audio);
    }

    /// <summary>The left column's volume and the visualizer follow the shown app's audio session; both are hidden while it has none.</summary>
    void ShowVolume(double volume, bool muted)
    {
        if (!_vol.IsMouseCaptured) _vol.Value = volume;
        _vol.Muted = muted;
        _volMute.IsChecked = muted;
        _volMute.Tag = muted ? "speaker-x" : "speaker-high";
    }

    async Task ShowSpotifyVolume((float Volume, bool Muted)? a)
    {
        if (SpotifyApi.VolumeRecent) return;
        var v = await SpotifyApi.VolumeAsync();
        if (!_spotify) return;
        _webVol = v != null;
        var mixer = a != null && OtherAudio.Mixer;
        _volRow.Visibility = _webVol || mixer ? Visibility.Visible : Visibility.Collapsed;
        if (v is { } x) ShowVolume(x, x < 0.005);
        else if (mixer) ShowVolume(a!.Value.Volume, a.Value.Muted);
    }

    void SyncMixerTab()
    {
        _mixerTab.Visibility = OtherAudio.Mixer ? Visibility.Visible : Visibility.Collapsed;
        if (OtherAudio.Mixer || !_mixerScroll.IsHitTestVisible) return;
        _autoMixer = false;
        Show(_lyrics);
    }

    void SyncAudio(bool on, Dictionary<string, (float Volume, bool Muted)>? audio = null)
    {
        string? app = null;
        if (audio == null && on && Environment.TickCount64 - _audioAt < 2000) { SyncViz(true); return; } // the COM walk: on a change and every 2 s, not every poll
        if (on && _session != null)
        {
            if (audio == null) { audio = OtherAudio.Apps(); _audioAt = Environment.TickCount64; }
            string? aumid = null;
            Try(() => aumid = _session.SourceAppUserModelId);
            _spotify = aumid?.Contains("Spotify", StringComparison.OrdinalIgnoreCase) == true;
            if (aumid != null) { var guess = ProcessOf(aumid); app = audio.Keys.FirstOrDefault(a => Same(a, guess)); }
        }
        _proc = app;
        _pid = app != null ? OtherAudio.RootPid(app) : 0;
        if (on && _session != null && _spotify) _ = ShowSpotifyVolume(app != null ? audio![app] : null);
        else
        {
            _webVol = false;
            var show = app != null && OtherAudio.Mixer;
            _volRow.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            if (show) ShowVolume(audio![app!].Volume, audio[app!].Muted);
        }
        SyncViz(on && _session != null);
    }

    void SyncViz(bool on)
    {
        var bars = on && Spectrum.On;
        var scene = on && SceneView.On;
        var live = _proc != null && _playing && IsVisible;
        _viz.Visibility = bars ? Visibility.Visible : Visibility.Collapsed;
        _layout.Margin = new Thickness(40, 56, 40, bars ? 92 : 28);
        if (live && (bars || scene)) AudioTap.Claim(this, _pid); // before Active: the capture starts on the right process at once
        _viz.Active = bars && live;
        _viz.Idle = bars && IsVisible && !live;
        _scene.Active = scene && live;
        _scene.Idle = scene && IsVisible && !live;
        if (!live || !bars && !scene) AudioTap.Release(this);
    }

    void ApplyBg()
    {
        var mode = Settings.Str("ui.musicbg");
        var blurred = mode is not ("Theme color" or "Cover color");
        _backdrop.Visibility = blurred ? Visibility.Visible : Visibility.Collapsed;
        _backdrop.Live = blurred && Settings.Bool("ui.livebg") && !Motion.Lite;
        _art.Visibility = Settings.Bool("ui.cover") ? Visibility.Visible : Visibility.Hidden;
        if (mode == "Cover color" && _cover.Source is BitmapSource bmp && TryFindResource("StageBg") is SolidColorBrush stage)
        {
            var c = SceneView.Palette(bmp, (TryFindResource("Accent") as SolidColorBrush)?.Color ?? Colors.Orange).Item1;
            var tone = new SolidColorBrush(Color.FromRgb((byte)(c.R + (stage.Color.R - c.R) * 0.4), (byte)(c.G + (stage.Color.G - c.G) * 0.4), (byte)(c.B + (stage.Color.B - c.B) * 0.4)));
            tone.Freeze();
            _bg.Fill = tone;
        }
        else _bg.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, "StageBg");
    }

    void StopViz()
    {
        _viz.Active = _viz.Idle = _scene.Active = _scene.Idle = false;
        AudioTap.Release(this);
    }

    void OnSetting(string key)
    {
        if (key is "ui.scene" or "ui.scenefps" or "ui.scenegain" or "ui.scenecolors" or "ui.scenepalette") _scene.Restyle();
        if (key == "ui.sceneopacity") _scene.Opacity = SceneView.Brightness;
        if (key is "ui.musicbg" or "ui.livebg" or "ui.cover" or "*") ApplyBg();
        if (key is "other.mixer" or "*") { SyncMixerTab(); if (!OtherAudio.Mixer) Unsolo(); }
        if (key is "other.mixer" or "ui.scene" or "ui.spectrum" or "ui.spectrumstyle" or "*" && _session != null && _for != null) { _audioAt = 0; SyncAudio(true); }
    }

    MixRow AddRow(string app)
    {
        Style S(string key) => (Style)Application.Current.FindResource(key);
        var r = new MixRow { App = app };
        r.Group = new CheckBox { Style = S("ToggleSwitch"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0), ToolTip = L.T("In group") };
        r.Group.Click += (_, _) => { if (r.Group.IsChecked == true) _group.Add(app); else _group.Remove(app); };
        r.Prev = new Button { Style = S("IconButton"), Tag = "skip-back-fill", Padding = new Thickness(3, 2, 3, 2), ToolTip = L.T("Previous"), VerticalAlignment = VerticalAlignment.Center };
        r.Next = new Button { Style = S("IconButton"), Tag = "skip-forward-fill", Padding = new Thickness(3, 2, 3, 2), ToolTip = L.T("Next"), VerticalAlignment = VerticalAlignment.Center };
        r.Play = new ToggleButton { Style = S("PlayButton"), Margin = new Thickness(6, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center };
        r.Prev.Click += (_, _) => Try(() => _ = r.Session?.TrySkipPreviousAsync());
        r.Next.Click += (_, _) => Try(() => _ = r.Session?.TrySkipNextAsync());
        r.Play.Click += (_, _) => Try(() => _ = r.Session?.TryTogglePlayPauseAsync());
        r.Mute = new ToggleButton { Style = S("IconButton"), Tag = "speaker-high", Padding = new Thickness(3, 2, 3, 2), Margin = new Thickness(16, 0, 4, 0), ToolTip = L.T("Mute"), VerticalAlignment = VerticalAlignment.Center };
        r.Mute.Click += (_, _) =>
        {
            var muted = r.Mute.IsChecked == true;
            OtherAudio.Set(app, null, muted);
            r.Volume.Muted = muted;
            r.Mute.Tag = muted ? "speaker-x" : "speaker-high";
        };
        r.Volume.AutomationMaximum = 100;
        r.Volume.Changed += v => OtherAudio.Set(app, (float)v, null);
        r.Rate.Style = S("Dropdown");
        r.Rate.ToolTip = L.T("Playback speed");
        foreach (var rate in Rates) r.Rate.Items.Add(new ComboBoxItem { Content = $"{rate}×", Tag = rate });
        r.Rate.SelectionChanged += (_, _) => { if (!_syncing && r.Rate.SelectedItem is ComboBoxItem { Tag: double rate }) Try(() => _ = r.Session?.TryChangePlaybackRateAsync(rate)); };
        r.Solo = new Button { Content = L.T("Only this"), Style = S("SecondaryButton"), Height = 28, Padding = new Thickness(12, 0, 12, 0), Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        r.Solo.Click += (_, _) => Solo(app);
        r.Name.SetResourceReference(TextBlock.ForegroundProperty, "FgA0");
        _mixer.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 10), Children = { r.Group, r.Name, r.Prev, r.Play, r.Next, r.Mute, r.Volume, r.Rate, r.Solo } });
        return r;
    }

    void UpdateRow(MixRow r, Dictionary<string, (float Volume, bool Muted)> audio)
    {
        static Visibility Vis(bool on) => on ? Visibility.Visible : Visibility.Hidden;
        var has = audio.TryGetValue(r.App, out var a);
        r.Mute.Visibility = r.Volume.Visibility = r.Solo.Visibility = Vis(has);
        if (has)
        {
            if (!r.Volume.IsMouseCaptured) r.Volume.Value = a.Volume;
            r.Volume.Muted = a.Muted;
            r.Mute.IsChecked = a.Muted;
            r.Mute.Tag = a.Muted ? "speaker-x" : "speaker-high";
        }
        r.Group.IsChecked = _group.Contains(r.App);
        GlobalSystemMediaTransportControlsSessionPlaybackInfo? info = null;
        string? aumid = null;
        Try(() => { info = r.Session?.GetPlaybackInfo(); aumid = r.Session?.SourceAppUserModelId; });
        var c = info?.Controls;
        r.Name.Text = aumid != null ? AppName(aumid) : r.App;
        r.Prev.Visibility = Vis(c?.IsPreviousEnabled == true);
        r.Next.Visibility = Vis(c?.IsNextEnabled == true);
        r.Play.Visibility = Vis(c != null && (c.IsPlayEnabled || c.IsPauseEnabled || c.IsPlayPauseToggleEnabled));
        r.Play.IsChecked = info?.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
        r.Rate.Visibility = Vis(c?.IsPlaybackRateEnabled == true);
        if (r.Rate.IsDropDownOpen) return;
        var current = info?.PlaybackRate ?? 1;
        _syncing = true;
        r.Rate.SelectedItem = r.Rate.Items.Cast<ComboBoxItem>().FirstOrDefault(i => Math.Abs((double)i.Tag - current) < 0.01);
        _syncing = false;
    }

    void GroupPlay()
    {
        var group = _rows.Where(r => r.Session != null && _group.Contains(r.App)).Select(r => r.Session!).ToList();
        var pause = group.Any(s =>
        {
            var playing = false;
            Try(() => playing = s.GetPlaybackInfo().PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing);
            return playing;
        });
        foreach (var s in group) Try(() => _ = pause ? s.TryPauseAsync() : s.TryPlayAsync());
    }

    internal void Unsolo()
    {
        if (_soloWas != null) foreach (var (a, muted) in _soloWas) OtherAudio.Set(a, null, muted);
        _soloWas = null;
        _solo = null;
    }

    void Solo(string app)
    {
        var again = app.Equals(_solo, StringComparison.OrdinalIgnoreCase);
        Unsolo();
        if (!again)
        {
            var live = OtherAudio.Apps();
            _soloWas = live.ToDictionary(p => p.Key, p => p.Value.Muted, StringComparer.OrdinalIgnoreCase);
            _solo = app;
            foreach (var a in live.Keys) OtherAudio.Set(a, null, !a.Equals(app, StringComparison.OrdinalIgnoreCase));
        }
        RefreshMixer();
    }

    static Dictionary<string, Dictionary<string, MixPreset>> Presets()
    {
        try { return JsonSerializer.Deserialize<Dictionary<string, Dictionary<string, MixPreset>>>(Settings.Str("mixer.presets")) ?? []; }
        catch (JsonException) { return []; }
    }

    void LoadPresets(string? select = null)
    {
        _syncing = true;
        _presets.Items.Clear();
        foreach (var name in Presets().Keys)
        {
            var item = new ComboBoxItem { Content = name };
            item.PreviewMouseLeftButtonUp += (_, _) => ApplyPreset(name);
            _presets.Items.Add(item);
            if (name == select) _presets.SelectedItem = item;
        }
        _syncing = false;
    }

    void SavePreset()
    {
        var all = Presets();
        var n = 1;
        while (all.ContainsKey(L.F("Preset {0}", n))) n++;
        if (DialogWindow.AskName(Window.GetWindow(this)!, "Save preset", "Preset name", "", "Preset name", L.F("Preset {0}", n)) is not { } name) return;
        all[name] = OtherAudio.Apps().ToDictionary(p => p.Key, p => new MixPreset(p.Value.Volume, p.Value.Muted, _group.Contains(p.Key)));
        Settings.Set("mixer.presets", JsonSerializer.Serialize(all));
        LoadPresets(name);
    }

    void DeletePreset()
    {
        if (_presets.SelectedItem is not ComboBoxItem { Content: string name }) return;
        var all = Presets();
        all.Remove(name);
        Settings.Set("mixer.presets", JsonSerializer.Serialize(all));
        LoadPresets();
    }

    void ApplyPreset(string name)
    {
        if (!Presets().TryGetValue(name, out var preset) || preset == null) return;
        var live = OtherAudio.Apps();
        _soloWas = null;
        _solo = null;
        foreach (var (app, p) in preset)
        {
            if (p == null) continue;
            var audible = live.ContainsKey(app);
            if (!audible && !_rows.Any(r => r.App.Equals(app, StringComparison.OrdinalIgnoreCase))) continue;
            if (p.Group) _group.Add(app);
            else _group.Remove(app);
            if (audible) Try(() => OtherAudio.Set(app, Math.Clamp(p.Volume, 0, 1), p.Muted));
        }
        RefreshMixer();
    }

    public void TogglePlay() { if (_session == null) { _play.IsChecked = false; return; } _position = Now; _playing = !_playing; _at = DateTime.UtcNow; _play.IsChecked = _playing; _ = _session.TryTogglePlayPauseAsync(); }
    public void Next() { _ = _session?.TrySkipNextAsync(); }
    public void Previous() { _ = _session?.TrySkipPreviousAsync(); }

    void ShowTime()
    {
        // browsers often report no length: then there's nothing to seek in or count
        var known = _length0 > 0;
        _seek.Visibility = _time.Visibility = _length.Visibility = known ? Visibility.Visible : Visibility.Hidden;
        if (!known) return;
        var now = Math.Min(Now, _length0);
        if (!_seek.IsDragging) _seek.Value = now / _length0;
        _time.Text = TimeSpan.FromSeconds(now).ToString(@"m\:ss");
        _length.Text = TimeSpan.FromSeconds(_length0).ToString(@"m\:ss");
    }

#if DEBUG
    /// <summary>Snapshot tests: a paused session counts too (nothing may be playing on the test machine).</summary>
    public static bool DebugAnySession;
#endif

    /// <summary>
    /// Spotify if it's playing; else another app that's playing; else the one shown already, also when paused (pausing it
    /// from here mustn't make the remote vanish). Never Pylon itself.
    /// </summary>
    GlobalSystemMediaTransportControlsSession? Pick()
    {
        var pick = Pick(_manager!, _session is { } cur && _for != null ? cur.SourceAppUserModelId : null);
#if DEBUG
        if (DebugAnySession) pick ??= _manager!.GetSessions().FirstOrDefault(s => !s.SourceAppUserModelId.Contains("Pylon", StringComparison.OrdinalIgnoreCase));
#endif
        return pick;
    }

    internal static GlobalSystemMediaTransportControlsSession? Pick(GlobalSystemMediaTransportControlsSessionManager manager, string? shown)
    {
        var all = manager.GetSessions().Where(s => !s.SourceAppUserModelId.Contains("Pylon", StringComparison.OrdinalIgnoreCase)).ToList();
        static bool Playing(GlobalSystemMediaTransportControlsSession s) =>
            s.GetPlaybackInfo().PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
        return all.FirstOrDefault(s => s.SourceAppUserModelId.Contains("Spotify", StringComparison.OrdinalIgnoreCase) && Playing(s))
            ?? all.FirstOrDefault(Playing) ?? all.FirstOrDefault(s => s.SourceAppUserModelId == shown);
    }

    internal static (double Pos, bool Playing, double Rate) Position(GlobalSystemMediaTransportControlsSession s, double was, ref DateTimeOffset updated)
    {
        var info = s.GetPlaybackInfo();
        var timeline = s.GetTimelineProperties();
        var playing = info.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
        var rate = info.PlaybackRate is > 0 and var r ? r : 1;
        var pos = !playing && timeline.LastUpdatedTime <= updated ? was
            : timeline.Position.TotalSeconds + (playing ? Math.Max(0, (DateTime.UtcNow - timeline.LastUpdatedTime.UtcDateTime).TotalSeconds) * rate : 0);
        updated = timeline.LastUpdatedTime;
        return (pos, playing, rate);
    }

    internal static string AppName(string aumid)
    {
        var id = aumid.ToLowerInvariant();
        return id.Contains("spotify") ? "Spotify" : id.Contains("yandex") ? L.T("Yandex Music") : id.Contains("chrome") ? "Chrome" : id.Contains("msedge") ? "Edge"
            : id.Contains("firefox") ? "Firefox" : id.Contains("opera") ? "Opera" : id.Contains("vk") ? "VK"
            : System.Text.RegularExpressions.Regex.IsMatch(aumid, "^[0-9A-Fa-f]{8,}$") ? L.T("Another player") // a browser tab's hash
            : Path.GetFileNameWithoutExtension(aumid.Split('!')[0]);
    }

    bool _announced;

    /// <summary>Tells the host when there came to be something to show, or stopped being.</summary>
    void Announce()
    {
        ShowEmpty();
        if (HasSession == _announced) return;
        _announced = HasSession;
        AvailabilityChanged?.Invoke();
    }

    void ShowEmpty()
    {
        _left.Visibility = _lyricsTab.Visibility = _queueTab.Visibility = HasSession ? Visibility.Visible : Visibility.Collapsed;
        _empty.Visibility = HasSession ? Visibility.Collapsed : Visibility.Visible;
        _layout.ColumnDefinitions[0].Width = HasSession ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
        ((FrameworkElement)_layout.Children[1]).Margin = new Thickness(HasSession ? 40 : 0, 0, 0, 0);
        if (!HasSession && (_lyrics.Doc != null || _lyrics.Message != _empty.Text)) { CancelLyrics(); _lyrics.ShowMessage(_empty.Text); }
        if (!HasSession && OtherAudio.Mixer && !_mixerScroll.IsHitTestVisible) { _autoMixer = true; Show(_mixerScroll); }
        else if (HasSession && _autoMixer || !HasSession && !OtherAudio.Mixer && !_lyrics.IsHitTestVisible) { _autoMixer = false; Show(_lyrics); }
        _lyricTools.Visibility = HasSession && _lyricsTab.Tag is true ? Visibility.Visible : Visibility.Collapsed;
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
        if (s != null) { s.TimelinePropertiesChanged += Changed; s.PlaybackInfoChanged += Changed; s.MediaPropertiesChanged += Changed; }
    }

    void Changed<T>(GlobalSystemMediaTransportControlsSession s, T e) => Dispatcher.InvokeAsync(Refresh, DispatcherPriority.Background);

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
            _manager ??= await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
            var session = Pick();
            _session = session;
            Hook(_poll.IsEnabled ? session : null);
            if (session == null) { _for = null; _playing = false; SyncAudio(false); Announce(); return; }
            var info = session.GetPlaybackInfo();
            var timeline = session.GetTimelineProperties();
            var est = Now;
            var wasPlaying = _playing;
            var (p, nowPlaying, rate) = Position(session, est, ref _updated);
            var err = p - est;
            (_position, _playing, _rate) = wasPlaying && nowPlaying && Math.Abs(err) < 1 ? (est + err * 0.2, true, rate) : (p, nowPlaying, rate);
            _play.IsChecked = _playing;
            if (Environment.TickCount64 - _ctlAt > 1500)
            {
                _shuffle.IsChecked = info.IsShuffleActive == true;
                _repeat.IsChecked = info.AutoRepeatMode is Windows.Media.MediaPlaybackAutoRepeatMode.List or Windows.Media.MediaPlaybackAutoRepeatMode.Track;
                _repeat.Tag = info.AutoRepeatMode == Windows.Media.MediaPlaybackAutoRepeatMode.Track ? "repeat-once" : "repeat";
            }
            _shuffle.IsEnabled = info.Controls.IsShuffleEnabled;
            _repeat.IsEnabled = info.Controls.IsRepeatEnabled;
            _length0 = (timeline.EndTime - timeline.StartTime).TotalSeconds;
            _at = DateTime.UtcNow;
            var props = await session.TryGetMediaPropertiesAsync();
            if (string.IsNullOrWhiteSpace(props.Title)) { _for = null; SyncAudio(false); Announce(); return; }
            _app.Text = AppName(session.SourceAppUserModelId);
            if ($"{props.Artist}|{props.Title}" != _for) _audioAt = 0;
            SyncAudio(true);
            var key = $"{props.Artist}|{props.Title}";
            if (key == _for) return;
            _for = key;
            _spotifyId = null;
            _updated = default;
            if (!_playing) _position = timeline.Position.TotalSeconds;
            Announce();
            _ = LoadTrack(session, props, key);
        }
        catch (Exception e) when (e is System.Runtime.InteropServices.COMException or InvalidOperationException or UnauthorizedAccessException) { }
    }

    void SetArt(ImageSource? art)
    {
        _cover.Source = art;
        _backdrop.SetImage(art);
        var bmp = art as BitmapSource;
        _scene.SetCover(bmp);
        _viz.Tint = bmp != null ? SceneView.Palette(bmp, (TryFindResource("Accent") as SolidColorBrush)?.Color ?? Colors.Orange).Item1 : null;
        _lyrics.SetCover(bmp);
        ApplyBg();
    }

    async Task LateArt(GlobalSystemMediaTransportControlsSession session, string key)
    {
        if (await LyricsOnlyWindow.FreshThumbnail(session, () => _for != key, _cover.Source) is { } art && _for == key) SetArt(art);
    }

    async Task LoadTrack(GlobalSystemMediaTransportControlsSession session, GlobalSystemMediaTransportControlsSessionMediaProperties props, string key, bool fresh = false)
    {
        CancelLyrics();
        var cts = _lyricsCts = new CancellationTokenSource();
        try
        {
            _title.Text = props.Title;
            _artist.Text = props.Artist;
            _lyrics.ShowMessage(L.T("Looking for lyrics…"));
            var art = await LyricsOnlyWindow.Thumbnail(props);
            if (_for != key) return;
            SetArt(art);
            _ = LateArt(session, key);
            if (_queueScroll.Visibility == Visibility.Visible || session.SourceAppUserModelId.Contains("Spotify", StringComparison.OrdinalIgnoreCase)) await LoadQueue();
            if (_for != key || _lyricsCts != cts) return;
            _lyrics.SetCover(art as System.Windows.Media.Imaging.BitmapSource); // "From the cover": this song's cover
            var tags = _spotifyId != null ? "spotify:track:" + _spotifyId : "";
            var length = await LyricsOnlyWindow.Duration(session, () => _for != key);
            if (_for != key) return;
            if (_length0 <= 0) _length0 = length;
            var result = await Lyrics.FindDetailedAsync("remote://" + key, props.Title, props.Artist, props.AlbumTitle, length, tags, cts.Token,
                early => { if (_for == key && _lyricsCts == cts && !cts.IsCancellationRequested) _lyrics.Show(early); }, fresh);
            if (_for != key || _lyricsCts != cts) return;
            if (result.Document is { } doc)
            {
                if (!ReferenceEquals(_lyrics.Doc, doc)) _lyrics.Show(doc);
                if (fresh) Lyrics.Share("remote://" + key, doc);
            }
            else
            {
                _lyrics.ShowMessage(Lyrics.Missing(result.ServiceFailed, false));
                _lyrics.MessageActions(ReloadLyrics, FindOtherLyrics);
            }
        }
        catch (Exception e) when (e is System.Runtime.InteropServices.COMException or InvalidOperationException or UnauthorizedAccessException or OperationCanceledException) { }
    }

    /// <summary>The Queue tab: Spotify's own list when signed in; else how to get it.</summary>
    async Task LoadQueue()
    {
        var spotify = _session?.SourceAppUserModelId.Contains("Spotify", StringComparison.OrdinalIgnoreCase) == true;
        if (!spotify) { QueueNote(L.T("Windows doesn't tell what comes next. Pylon can show the queue for Spotify.")); return; }
        if (!SpotifyApi.SignedIn)
        {
            QueueNote(L.T("Sign in to Spotify to see what comes next."), signIn: true);
            return;
        }
        var q = await SpotifyApi.QueueAsync();
        if (q is not { } got) { QueueNote(L.T("Spotify didn't send the queue. It shows when something plays.")); return; }
        _spotifyId = got.Now is { } now && Norm(now.Title) == Norm(_title.Text) ? now.Id : null;
        _next = got.Next;
        _queue.Children.Clear();
        for (var i = 0; i < _next.Count && i < 50; i++)
        {
            var song = _next[i];
            var skip = i + 1;
            var img = new Image { Width = 40, Height = 40, Stretch = Stretch.UniformToFill, Margin = new Thickness(0, 0, 12, 0) };
            if (song.Art != null) img.Source = new BitmapImage(new Uri(song.Art)) { DecodePixelWidth = 80 };
            var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children =
            {
                new TextBlock { Text = song.Title, FontSize = 15, Foreground = R("FgA0"), TextTrimming = TextTrimming.CharacterEllipsis },
                new TextBlock { Text = song.Artist, FontSize = 13, Foreground = R("FgA3"), TextTrimming = TextTrimming.CharacterEllipsis },
            } };
            var row = new DockPanel { Margin = new Thickness(0, 0, 0, 10), Background = Brushes.Transparent, Cursor = Cursors.Hand, ToolTip = L.T("Play this one (Spotify Premium)") };
            DockPanel.SetDock(img, Dock.Left);
            row.Children.Add(img);
            row.Children.Add(text);
            row.MouseLeftButtonUp += async (_, _) =>
            {
                if (await SpotifyApi.SkipAsync(skip) is var status && status != HttpStatusCode.OK)
                    QueueNote(L.T(status == HttpStatusCode.Forbidden ? "Spotify allows skipping ahead with Premium only." : "Spotify didn't skip. Check your connection and sign-in, then try again."), keep: true);
            };
            _queue.Children.Add(row);
        }
        if (_next.Count == 0) QueueNote(L.T("Nothing queued after this song."));
    }

    void QueueNote(string text, bool signIn = false, bool keep = false)
    {
        if (!keep) _queue.Children.Clear();
        else if (_queue.Children.Count > 0 && _queue.Children[0] is TextBlock) _queue.Children.RemoveAt(0);
        _queue.Children.Insert(0, new TextBlock { Text = text, FontSize = 14, Foreground = R("FgA3"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 12) });
        if (!signIn) return;
        var b = new Button { Content = L.T("Sign in to Spotify"), Style = (Style)Application.Current.FindResource("PrimaryButton"), Height = 36, Padding = new Thickness(18, 0, 18, 0), HorizontalAlignment = HorizontalAlignment.Left };
        b.Click += async (_, _) =>
        {
            b.IsEnabled = false;
            var ok = await SpotifyApi.SignInAsync();
            b.IsEnabled = true;
            if (ok) await LoadQueue();
            else QueueNote(SpotifyApi.LastError ?? L.T("Spotify sign-in didn't finish. Try again from Pylon."), signIn: true);
        };
        _queue.Children.Insert(1, b);
    }

    static Brush R(string key) => (Brush)Application.Current.FindResource(key);
}
