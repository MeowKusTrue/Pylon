using System.Globalization;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Pylon;

/// <summary>
/// Spicy Lyrics' public API (api.spicylyrics.org, key from developers.spicylyrics.org). It answers only by Spotify track id,
/// so the id comes from the file's tags (spotdl and many download bots store the Spotify link), from ListenBrainz's
/// metadata → Spotify mapping (free, no key), or from the Spotify Web API when the user added a developer.spotify.com app.
/// </summary>
public static class SpicyLyrics
{
    static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(12), DefaultRequestHeaders = { { "User-Agent", "Pylon (https://github.com/MeowKusTrue/Pylon)" } } };
    static readonly Regex SpotifyLink = new(@"(?:open\.spotify\.com/(?:intl-[a-z]+/)?track/|spotify:track:)([A-Za-z0-9]{22})", RegexOptions.Compiled);
    static string? _token;
    static DateTime _tokenUntil;

    /// <summary>
    /// Pylon's publishable key ("No Origin header" on, as Spicy's docs say for native clients): public by design, so every
    /// copy works without setup. A key in settings wins.
    /// </summary>
    const string BuiltInKey = "sl_pk_6Z61PHzbtjSmooaAx3XRxpUGdQjrfscg66r81Z-ZuOc";

    static string Key => Settings.Str("lyrics.spicykey").Trim() is { Length: > 0 } own ? own : BuiltInKey;

    public static bool Enabled => Key.Length > 0;

    public static async Task<string> CheckKeyAsync()
    {
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, "https://api.spicylyrics.org/v1/lyrics/1QV6tiMFM6fSOKOGLMHYYg");
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", Key);
            using var res = await Http.SendAsync(req);
            if ((int)res.StatusCode is 401 or 403) return "Spicy Lyrics refused the key.";
            if ((int)res.StatusCode == 429) return "Too many requests. Try again in a minute.";
            res.EnsureSuccessStatusCode();
            using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync());
            return doc.RootElement.TryGetProperty("Body", out var body) && Str(body, "source") == "spicy_lyrics"
                ? "The key works. Word-by-word community lyrics are available."
                : "The key works, but without community lyrics.";
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException or FormatException or InvalidOperationException)
        {
            return "Couldn't reach Spicy Lyrics.";
        }
    }

    /// <summary>The Spicy Lyrics JSON for the track (raw, for the cache), or null.</summary>
    public static async Task<string?> FetchAsync(string path, string title, string artist, double duration, string tags, CancellationToken cancel = default, string? album = null)
    {
        var linked = SpotifyLink.Match(tags) is { Success: true } m ? m.Groups[1].Value : LinkInFile(path);
        var tried = new HashSet<string>(StringComparer.Ordinal);
        Exception? lookupError = null;
        static async Task<string?> FetchId(string id, SemaphoreSlim gate, CancellationToken token)
        {
            await gate.WaitAsync(token);
            try
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
                timeout.CancelAfter(TimeSpan.FromSeconds(8));
                using var req = new HttpRequestMessage(HttpMethod.Get, $"https://api.spicylyrics.org/v1/lyrics/{id}");
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", Key);
                using var res = await Http.SendAsync(req, timeout.Token);
                if (res.StatusCode == System.Net.HttpStatusCode.NotFound) return null;
                res.EnsureSuccessStatusCode(); // auth, throttling and outages must not become cached misses
                var json = await res.Content.ReadAsStringAsync(timeout.Token);
                if (Parse(json) != null) return json;
                throw new JsonException("Spicy returned no usable lyrics body");
            }
            finally { gate.Release(); }
        }
        async Task<string?> TryIds(IEnumerable<string> ids)
        {
            var list = ids.Where(id => Regex.IsMatch(id, "^[A-Za-z0-9]{22}$") && tried.Add(id)).ToArray();
            if (list.Length == 0) return null;
            using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancel);
            using var gate = new SemaphoreSlim(3);
            var tasks = list.Select(id => FetchId(id, gate, stop.Token)).ToArray();
            try
            {
                foreach (var task in tasks)
                {
                    try { if (await task is { } json) return json; }
                    catch (Exception e) when (e is HttpRequestException or OperationCanceledException or JsonException)
                    { cancel.ThrowIfCancellationRequested(); lookupError = e; }
                }
                return null;
            }
            finally
            {
                stop.Cancel();
                try { await Task.WhenAll(tasks); } catch { }
            }
        }
        if (linked != null && await TryIds([linked]) is { } tagged) return tagged;
        try { if (await TryIds(await SearchIdsAsync(title, artist, album, duration, cancel)) is { } searched) return searched; }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException or InvalidOperationException or KeyNotFoundException)
        { cancel.ThrowIfCancellationRequested(); lookupError = e; }
        foreach (var (queryTitle, queryArtist) in Queries(title, artist))
        {
            string[] ids;
            try { ids = await Lookup(queryTitle, queryArtist, cancel); }
            catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException or InvalidOperationException)
            { cancel.ThrowIfCancellationRequested(); lookupError = e; continue; }
            if (await TryIds(ids) is { } lyrics) return lyrics;
        }
        string[] spotifyIds = [];
        try { spotifyIds = await SpotifySearchIdsAsync(title, artist, duration, cancel); }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException or InvalidOperationException)
        { cancel.ThrowIfCancellationRequested(); lookupError = e; }
        if (await TryIds(spotifyIds) is { } spotify) return spotify;
        if (lookupError != null) throw new HttpRequestException("Spotify metadata lookup failed", lookupError);
        return null;
    }

    /// <summary>Spicy's own track search: ids of the best-scored hits (with their other releases), cleaned name tried first.</summary>
    static async Task<string[]> SearchIdsAsync(string title, string artist, string? album, double duration, CancellationToken cancel)
    {
        if (string.IsNullOrWhiteSpace(artist)) return [];
        var cleanTitle = Lyrics.Extras.Replace(title, "").Trim();
        foreach (var (queryTitle, queryArtist, queryAlbum) in new[] { (cleanTitle, Lyrics.FirstArtist(artist), album), (title, artist, (string?)null) }.Distinct())
        {
            if (queryTitle.Length == 0) continue;
            var query = $"title={Uri.EscapeDataString(queryTitle)}&artist={Uri.EscapeDataString(queryArtist)}&limit=5"
                + (string.IsNullOrWhiteSpace(queryAlbum) ? "" : "&album=" + Uri.EscapeDataString(queryAlbum))
                + (duration > 0 ? "&duration=" + Math.Round(duration).ToString(CultureInfo.InvariantCulture) : "");
            using var req = new HttpRequestMessage(HttpMethod.Get, "https://api.spicylyrics.org/v1/tracks/search?" + query);
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", Key);
            using var res = await Http.SendAsync(req, cancel);
            if ((int)res.StatusCode is 401 or 403 or 429 or >= 500) res.EnsureSuccessStatusCode();
            if (!res.IsSuccessStatusCode) continue;
            using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync(cancel));
            if (!doc.RootElement.TryGetProperty("Body", out var body) || body.ValueKind != JsonValueKind.Object
                || !body.TryGetProperty("results", out var results) || results.ValueKind != JsonValueKind.Array) continue;
            string[] ids = [.. results.EnumerateArray()
                .Select(r => (Hit: r, Score: Lyrics.Score(title, artist, duration, Str(r, "title") ?? "",
                    r.TryGetProperty("artists", out var a) && a.ValueKind == JsonValueKind.Array ? [.. a.EnumerateArray().Select(x => x.ValueKind == JsonValueKind.String ? x.GetString() ?? "" : "")] : [],
                    Num(r, "duration") ?? 0)))
                .Where(x => x.Score >= 0).OrderByDescending(x => x.Score)
                .SelectMany(x => new[] { Str(x.Hit, "id") }.Concat(x.Hit.TryGetProperty("variants", out var v) && v.ValueKind == JsonValueKind.Array ? v.EnumerateArray().Select(y => Str(y, "id")) : []))
                .OfType<string>().Distinct().Take(8)];
            if (ids.Length > 0) return ids;
        }
        return [];
    }

    /// <summary>
    /// ListenBrainz Labs maps artist + title to Spotify ids (no key); up to eight, most relevant first. Tags often say more
    /// than Spotify's names ("Song (feat. X) [Remastered]", "A, B & C"), so a cleaned title and the first artist are tried too.
    /// </summary>
    /// <summary>Spotify ids for a song by its names (ListenBrainz, no key); also used for covers.</summary>
    public static async Task<string[]> SpotifyIdsAsync(string title, string artist)
    {
        try { return await ListenBrainzIdsAsync(title, artist); }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException or InvalidOperationException) { return []; }
    }

    static async Task<string[]> ListenBrainzIdsAsync(string title, string artist, CancellationToken cancel = default)
    {
        foreach (var (queryTitle, queryArtist) in Queries(title, artist))
        {
            var ids = await Lookup(queryTitle, queryArtist, cancel);
            if (ids.Length > 0) return ids;
        }
        return [];
    }

    static readonly string[] CyrLatin = ["а", "a", "б", "b", "в", "v", "г", "g", "д", "d", "е", "e", "ё", "e", "ж", "zh", "з", "z", "и", "i", "й", "y", "к", "k", "л", "l", "м", "m", "н", "n", "о", "o", "п", "p", "р", "r", "с", "s", "т", "t", "у", "u", "ф", "f", "х", "kh", "ц", "ts", "ч", "ch", "ш", "sh", "щ", "shch", "ъ", "", "ы", "y", "ь", "", "э", "e", "ю", "yu", "я", "ya"];
    static readonly string[] LatinCyr = ["shch", "щ", "sch", "щ", "zh", "ж", "kh", "х", "ts", "ц", "ch", "ч", "sh", "ш", "yu", "ю", "ya", "я", "yo", "ё", "a", "а", "b", "б", "c", "к", "d", "д", "e", "е", "f", "ф", "g", "г", "h", "х", "i", "и", "j", "дж", "k", "к", "l", "л", "m", "м", "n", "н", "o", "о", "p", "п", "q", "к", "r", "р", "s", "с", "t", "т", "u", "у", "v", "в", "w", "в", "x", "кс", "y", "й", "z", "з"];

    internal static string Transliterate(string text)
    {
        var table = text.Any(c => c is >= 'а' and <= 'я' or >= 'А' and <= 'Я' or 'ё' or 'Ё') ? CyrLatin : LatinCyr;
        var lower = text.ToLowerInvariant();
        var sb = new StringBuilder();
        for (var i = 0; i < lower.Length;)
        {
            var hit = -1;
            for (var k = 0; k < table.Length; k += 2)
                if (string.CompareOrdinal(lower, i, table[k], 0, table[k].Length) == 0 && (hit < 0 || table[k].Length > table[hit].Length)) hit = k;
            if (hit < 0) sb.Append(lower[i++]);
            else { sb.Append(table[hit + 1]); i += table[hit].Length; }
        }
        return CultureInfo.InvariantCulture.TextInfo.ToTitleCase(sb.ToString());
    }

    static IEnumerable<(string Title, string Artist)> Queries(string title, string artist)
    {
        title = Regex.Replace(title, @"\s+", " ").Trim();
        artist = Regex.Replace(artist, @"\s+", " ").Trim();
        if (title.Length == 0 || artist.Length == 0) yield break;
        yield return (title, artist);
        var cleanTitle = Lyrics.Extras.Replace(title, "").Trim();
        var firstArtist = Lyrics.FirstArtist(artist);
        if (cleanTitle.Length > 0 && cleanTitle != title) yield return (cleanTitle, artist);
        if (firstArtist.Length > 0 && firstArtist != artist)
        {
            yield return (title, firstArtist);
            if (cleanTitle.Length > 0 && cleanTitle != title) yield return (cleanTitle, firstArtist);
        }
    }

    static async Task<string[]> Lookup(string title, string artist, CancellationToken cancel = default)
    {
        var body = JsonSerializer.Serialize(new[] { new { artist_name = artist, release_name = "", track_name = title } });
        using var res = await Http.PostAsync("https://labs.api.listenbrainz.org/spotify-id-from-metadata/json", new StringContent(body, Encoding.UTF8, "application/json"), cancel);
        res.EnsureSuccessStatusCode();
        using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync(cancel));
        var hits = doc.RootElement;
        return hits.GetArrayLength() > 0 && hits[0].TryGetProperty("spotify_track_ids", out var ids)
            ? [.. ids.EnumerateArray().Select(i => i.GetString()).OfType<string>().Where(i => Regex.IsMatch(i, "^[A-Za-z0-9]{22}$")).Distinct().Take(8)] : [];
    }

    /// <summary>A Spotify link anywhere in the file's tag area (ID3 comment / WOAS, Vorbis comments, MP4 atoms): libVLC doesn't expose those.</summary>
    static string? LinkInFile(string path)
    {
        if (path.Contains("://") || !System.IO.File.Exists(path)) return null;
        try
        {
            using var f = System.IO.File.OpenRead(path);
            var head = new byte[(int)Math.Min(f.Length, 512 * 1024)];
            f.ReadExactly(head);
            if (SpotifyLink.Match(Encoding.Latin1.GetString(head)) is { Success: true } a) return a.Groups[1].Value;
            if (SpotifyLink.Match(Encoding.Unicode.GetString(head)) is { Success: true } u) return u.Groups[1].Value; // UTF-16 ID3 frames
            if (f.Length > head.Length) // tags at the end (ID3v1, APE, some MP4 files)
            {
                var tail = new byte[(int)Math.Min(f.Length - head.Length, 256 * 1024)];
                f.Seek(-tail.Length, System.IO.SeekOrigin.End);
                f.ReadExactly(tail);
                if (SpotifyLink.Match(Encoding.Latin1.GetString(tail)) is { Success: true } t) return t.Groups[1].Value;
            }
        }
        catch (System.IO.IOException) { }
        catch (UnauthorizedAccessException) { }
        return null;
    }

    static async Task<string[]> SpotifySearchIdsAsync(string title, string artist, double duration, CancellationToken cancel)
    {
        if (string.IsNullOrWhiteSpace(title) || string.IsNullOrWhiteSpace(artist) || await SpotifyTokenAsync(cancel) is not { } token) return [];
        string? isrc = null;
        try { isrc = await DeezerIsrcAsync(title, artist, duration, cancel); }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException) { cancel.ThrowIfCancellationRequested(); } // optional exact-recording hint
        var queries = Queries(title, artist).Select(q => $"track:{q.Title} artist:{q.Artist}");
        if (isrc != null) queries = new[] { $"isrc:{isrc}" }.Concat(queries);
        foreach (var query in queries)
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, "https://api.spotify.com/v1/search?type=track&limit=5&q=" + Uri.EscapeDataString(query));
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            using var res = await Http.SendAsync(req, cancel);
            res.EnsureSuccessStatusCode();
            using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync(cancel));
            var items = doc.RootElement.GetProperty("tracks").GetProperty("items").EnumerateArray().ToList();
            double Off(JsonElement t) => duration > 0 && t.TryGetProperty("duration_ms", out var d) ? Math.Abs(d.GetDouble() / 1000 - duration) : 0;
            // Search relevance alone is not enough: reject different titles/artists and incompatible versions.
            static string Name(string value) => new(value.Normalize(NormalizationForm.FormKC).Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant).ToArray());
            var ids = items.Where(t => Off(t) <= 4 && (query.StartsWith("isrc:", StringComparison.Ordinal)
                    || Name(Lyrics.Extras.Replace(t.GetProperty("name").GetString() ?? "", "")) == Name(Lyrics.Extras.Replace(title, ""))
                    && t.GetProperty("artists").EnumerateArray().Any(a => Queries(title, artist).Any(q => Name(a.GetProperty("name").GetString() ?? "") == Name(q.Artist)))))
                .OrderBy(Off).Select(t => t.GetProperty("id").GetString()).OfType<string>().Distinct().ToArray();
            if (ids.Length > 0) return ids;
        }
        return [];
    }
    static async Task<string?> DeezerIsrcAsync(string title, string artist, double duration, CancellationToken cancel) => (await Deezer.FindAsync(title, artist, duration, cancel))?.Isrc;

    /// <summary>Client-credentials token (no user login): enough for search.</summary>
    static async Task<string?> SpotifyTokenAsync(CancellationToken cancel = default)
    {
        if (_token != null && DateTime.UtcNow < _tokenUntil) return _token;
        var id = Settings.Str("lyrics.spotifyid").Trim();
        var secret = Settings.Str("lyrics.spotifysecret").Trim();
        if (id.Length == 0 || secret.Length == 0) return null;
        using var req = new HttpRequestMessage(HttpMethod.Post, "https://accounts.spotify.com/api/token")
        {
            Content = new FormUrlEncodedContent([new("grant_type", "client_credentials")]),
        };
        req.Headers.Authorization = new AuthenticationHeaderValue("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes($"{id}:{secret}")));
        using var res = await Http.SendAsync(req, cancel);
        res.EnsureSuccessStatusCode();
        using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync(cancel));
        var json = doc.RootElement;
        _token = json.GetProperty("access_token").GetString();
        _tokenUntil = DateTime.UtcNow.AddSeconds(json.GetProperty("expires_in").GetDouble() - 60);
        return _token;
    }

    // ───────── response → lines ─────────

    public static bool Downgrades(string kept, string fresh)
    {
        static (string?, string?) Of(string json)
        {
            using var doc = JsonDocument.Parse(json);
            return doc.RootElement.TryGetProperty("Body", out var body) ? (Str(body, "id"), Str(body, "source")) : (null, null);
        }
        try
        {
            var (a, b) = (Of(kept), Of(fresh));
            return a.Item1 == b.Item1 && a.Item2 == "spicy_lyrics" && b.Item2 != "spicy_lyrics";
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException) { return false; }
    }

    /// <summary>Spicy's { Body: { Type, Content, source, UploadAttribution } } → our lyrics, with the attribution the API asks for.</summary>
    public static LyricsDoc? Parse(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("Body", out var body) || body.ValueKind != JsonValueKind.Object) return null;
        var content = body.TryGetProperty("Content", out var cList) && cList.ValueKind == JsonValueKind.Array ? cList : default;
        var type = Str(body, "Type");
        var lines = new List<LyricLine>();
        foreach (var c in content.ValueKind == JsonValueKind.Array ? content.EnumerateArray() : Enumerable.Empty<JsonElement>())
        {
            if (Str(c, "Type") is { } t && t != "Vocal") continue;
            var opposite = c.TryGetProperty("OppositeAligned", out var o) && o.ValueKind == JsonValueKind.True;
            var bg = c.TryGetProperty("Background", out var b) && b.ValueKind == JsonValueKind.Array
                ? b.EnumerateArray().Where(x => x.TryGetProperty("Syllables", out _)).SelectMany(x => Syllables(x.GetProperty("Syllables"))).ToArray() : [];
            if (c.TryGetProperty("Lead", out var lead) && lead.TryGetProperty("Syllables", out var syl) || bg.Length > 0)
            {
                var words = lead.ValueKind == JsonValueKind.Object && lead.TryGetProperty("Syllables", out syl) ? Syllables(syl) : [];
                // a line may be background vocals only (empty lead): it still goes word by word
                var shown = words.Length > 0 ? words : bg;
                if (shown.Length == 0) continue;
                var text = string.Concat(shown.Select(w => w.Joined ? w.Text : w.Text + " ")).Trim();
                lines.Add(new LyricLine(Num(lead, "StartTime") ?? shown[0].Start, Num(lead, "EndTime") ?? shown[^1].End, text,
                    type == "Syllable" ? words : [], opposite, type == "Syllable" ? bg : []));
            }
            else if (Str(c, "Text") is { Length: > 0 } text)
                lines.Add(new LyricLine(Num(c, "StartTime") ?? 0, Num(c, "EndTime") ?? 0, text, [], opposite, []));
        }
        if (lines.Count == 0 && body.TryGetProperty("Lines", out var plain) && plain.ValueKind == JsonValueKind.Array) // "Static": plain text, no timings
            lines.AddRange(plain.EnumerateArray().Select(l => Str(l, "Text")).Where(t => t != null).Select(t => new LyricLine(0, 0, t!, [], false, [])));
        if (lines.Count == 0) return null;

        var credits = new List<(string Text, string? Url)>
        {
            (Str(body, "source") switch { "apple_music" => "Apple Music", "spotify" => "Spotify", "musixmatch" => "Musixmatch", _ => "Spicy Lyrics" }, "https://spicylyrics.org"),
        };
        if (Str(body, "source") == "spicy_lyrics" && body.TryGetProperty("UploadAttribution", out var up))
            foreach (var (role, label) in new[] { ("Uploader", "uploaded by"), ("Maker", "synced by") })
                if (up.TryGetProperty(role, out var who) && Str(who, "username") is { Length: > 0 } name)
                    credits.Add((L.F(label + " {0}", name), Str(who, "url")));
        return new LyricsDoc([.. lines.OrderBy(l => l.Start)], type != "Static", "Spicy Lyrics", credits);
    }

    static Syllable[] Syllables(JsonElement list) => [.. list.EnumerateArray()
        .Where(s => Str(s, "Text") is { Length: > 0 })
        .Select(s => new Syllable(Num(s, "StartTime") ?? 0, Num(s, "EndTime") ?? 0, Str(s, "Text")!.Trim(), s.TryGetProperty("IsPartOfWord", out var p) && p.ValueKind == JsonValueKind.True))];

    static string? Str(JsonElement e, string name) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
    static double? Num(JsonElement e, string name) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : null;
}
