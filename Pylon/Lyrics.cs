using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace Pylon;

/// <summary>A sung unit (word or syllable). <see cref="Joined"/>: no space before the next one (syllables of one word).</summary>
public record Syllable(double Start, double End, string Text, bool Joined);

/// <summary>
/// One lyric line; <see cref="Words"/> is empty for line-synced lyrics. <see cref="Opposite"/>: second singer (right-aligned).
/// <see cref="Translation"/>: shown small under the line.
/// </summary>
public record LyricLine(double Start, double End, string Text, Syllable[] Words, bool Opposite, Syllable[] Background, string? Translation = null);

/// <summary><see cref="Credits"/>: attribution to show with the lyrics (text, optional link).</summary>
public record LyricsDoc(LyricLine[] Lines, bool Synced, string Source, IReadOnlyList<(string Text, string? Url)>? Credits = null);

/// <summary>Finds lyrics for a track: a .ttml / .lrc next to the file, then the cache, then Spicy Lyrics (with a key), then LRCLIB.</summary>
public static class Lyrics
{
    static readonly string CacheDir = Path.Combine(Library.Dir, "lyrics");
    static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(10), DefaultRequestHeaders = { { "User-Agent", "Pylon (https://github.com/MeowKusTrue/Pylon)" } } };
    static readonly SemaphoreSlim Requests = new(2);
#if DEBUG
    internal static Func<string, string, CancellationToken, Task<LyricsDoc?>>? DebugLookup;
#endif

    /// <param name="tags">All of the file's text tags joined, searched for a Spotify link.</param>
    public record Result(LyricsDoc? Document, bool ServiceFailed);

    public static async Task<LyricsDoc?> FindAsync(string path, string title, string? artist, string? album, double duration, string tags = "") =>
        (await FindDetailedAsync(path, title, artist, album, duration, tags)).Document;

    public static async Task<Result> FindDetailedAsync(string path, string title, string? artist, string? album, double duration, string tags = "", CancellationToken cancel = default)
    {
        cancel.ThrowIfCancellationRequested();
        var failed = false;
        await Requests.WaitAsync(cancel);
        try { return new(await FindCoreAsync(path, title, artist, album, duration, tags, () => failed = true, cancel), failed); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return new(null, true); }
        finally { Requests.Release(); }
    }

    static async Task<LyricsDoc?> FindCoreAsync(string path, string title, string? artist, string? album, double duration, string tags, Action failure, CancellationToken cancel)
    {
#if DEBUG
        if (DebugLookup is { } lookup) return await lookup(path, title, cancel);
#endif
        if (Library.Data.LyricFiles.GetValueOrDefault(path) is { } picked && File.Exists(picked)
            && Parse(await File.ReadAllTextAsync(picked, cancel), Path.GetFileName(picked)) is { } chosen) return chosen;
        if (!path.Contains("://"))
        {
            // sidecar files win: TTML from spicy-translate / Apple, LRC from anywhere
            foreach (var ext in new[] { ".ttml", ".lrc" })
            {
                var side = Path.ChangeExtension(path, ext);
                if (File.Exists(side) && Parse(await File.ReadAllTextAsync(side, cancel), Path.GetFileName(side)) is { } doc) return doc;
            }
        }
        if (string.IsNullOrWhiteSpace(title)) return null;
        var key = Key(title, artist, album, duration);
        var cached = Path.Combine(CacheDir, key + ".lrc");
        var spicyCache = Path.Combine(CacheDir, key + ".spicy.json");
        var spicyMiss = Path.Combine(CacheDir, key + ".spicy6.none"); // Spicy has nothing for it: don't ask again
        // a cache cut short (killed mid-write) threw here, in an async void, and closed the player whenever the song came up:
        // now it's fetched again and overwritten below
        if (File.Exists(spicyCache))
            try { if (SpicyLyrics.Parse(await File.ReadAllTextAsync(spicyCache, cancel)) is { } fromSpicy) return fromSpicy; }
            catch (Exception e) when (e is JsonException or IOException or KeyNotFoundException or InvalidOperationException) { }
        // word-synced Spicy Lyrics come first when there's a key, even over lyrics LRCLIB gave earlier
        // a miss is asked again after a week: Spicy and ListenBrainz keep growing
        var missed = File.Exists(spicyMiss) && DateTime.UtcNow - File.GetLastWriteTimeUtc(spicyMiss) < TimeSpan.FromDays(7);
        if (SpicyLyrics.Enabled && Settings.Bool("lyrics.online") && !missed)
            try
            {
                Directory.CreateDirectory(CacheDir);
                if (await SpicyLyrics.FetchAsync(path, title, artist ?? "", duration, tags, cancel, album) is { } json && SpicyLyrics.Parse(json) is { } doc)
                {
                    await WriteCacheAsync(spicyCache, json, cancel);
                    return doc;
                }
                await WriteCacheAsync(spicyMiss, "", cancel);
            }
            catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException or IOException or KeyNotFoundException or InvalidOperationException) { cancel.ThrowIfCancellationRequested(); failure(); } // offline etc.: LRCLIB below, retry next time
        if (File.Exists(cached)) return Parse(await File.ReadAllTextAsync(cached, cancel), "LRCLIB");
        var neteaseCached = Path.Combine(CacheDir, key + ".netease.lrc");
        if (File.Exists(neteaseCached)) return Parse(await File.ReadAllTextAsync(neteaseCached, cancel), "NetEase");
        var linesMiss = Path.Combine(CacheDir, key + ".lines.none");
        if (!Settings.Bool("lyrics.online") || string.IsNullOrWhiteSpace(artist)
            || File.Exists(linesMiss) && DateTime.UtcNow - File.GetLastWriteTimeUtc(linesMiss) < TimeSpan.FromDays(7)) return null;
        try
        {
            Directory.CreateDirectory(CacheDir);
            if (await LineLyrics(title, artist!, album, duration, cancel) is not (var lrc, var source, var complete))
            {
                await WriteCacheAsync(linesMiss, "", cancel);
                return null;
            }
            if (complete) await WriteCacheAsync(source == "NetEase" ? neteaseCached : cached, lrc, cancel);
            return Parse(lrc, source);
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException or IOException) { cancel.ThrowIfCancellationRequested(); failure(); return null; }
    }

    static string Key(string title, string? artist, string? album, double duration) =>
        Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes($"{artist}|{title}|{album}|{Math.Round(duration)}".ToLowerInvariant())))[..20];

    static async Task WriteCacheAsync(string path, string text, CancellationToken cancel)
    {
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            await File.WriteAllTextAsync(temporary, text, cancel);
            cancel.ThrowIfCancellationRequested();
            File.Move(temporary, path, overwrite: true);
        }
        finally { try { File.Delete(temporary); } catch (IOException) { } }
    }

    /// <summary>
    /// "Find lyrics…": looks the song up under the artist and title the user typed (Spicy Lyrics, then LRCLIB) and keeps the
    /// result as this track's lyrics. Null when nothing turned up.
    /// </summary>
    public static async Task<LyricsDoc?> SearchAsync(string title, string? artist, string? album, double duration, string queryArtist, string queryTitle)
        => (await SearchDetailedAsync(title, artist, album, duration, queryArtist, queryTitle)).Document;

    public static async Task<Result> SearchDetailedAsync(string title, string? artist, string? album, double duration, string queryArtist, string queryTitle, CancellationToken cancel = default)
    {
        cancel.ThrowIfCancellationRequested();
        var failed = false;
        await Requests.WaitAsync(cancel);
        try { return new(await SearchCoreAsync(title, artist, album, duration, queryArtist, queryTitle, () => failed = true, cancel), failed); }
        finally { Requests.Release(); }
    }

    static async Task<LyricsDoc?> SearchCoreAsync(string title, string? artist, string? album, double duration, string queryArtist, string queryTitle, Action failure, CancellationToken cancel)
    {
        var key = Key(title, artist, album, duration);
        try
        {
            Directory.CreateDirectory(CacheDir);
            var spicyFailed = false;
            try
            {
                if (SpicyLyrics.Enabled && await SpicyLyrics.FetchAsync("", queryTitle, queryArtist, duration, "", cancel) is { } json && SpicyLyrics.Parse(json) is { } spicy)
                {
                    await WriteCacheAsync(Path.Combine(CacheDir, key + ".spicy.json"), json, cancel);
                    return spicy;
                }
            }
            catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException or KeyNotFoundException or InvalidOperationException) { cancel.ThrowIfCancellationRequested(); spicyFailed = true; failure(); }
            if (await LineLyrics(queryTitle, queryArtist, null, 0, cancel) is not (var lrc, var source, var complete)) return null;
            File.Delete(Path.Combine(CacheDir, key + ".spicy.json")); // the old pick was wrong
            File.Delete(Path.Combine(CacheDir, key + ".lrc"));
            File.Delete(Path.Combine(CacheDir, key + ".netease.lrc"));
            File.Delete(Path.Combine(CacheDir, key + ".lines.none"));
            if (!spicyFailed) await WriteCacheAsync(Path.Combine(CacheDir, key + ".spicy6.none"), "", cancel);
            if (complete) await WriteCacheAsync(Path.Combine(CacheDir, key + (source == "NetEase" ? ".netease.lrc" : ".lrc")), lrc, cancel);
            return Parse(lrc, source);
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException or IOException or UnauthorizedAccessException or KeyNotFoundException or InvalidOperationException) { cancel.ThrowIfCancellationRequested(); failure(); return null; }
    }

    /// <summary>
    /// LRCLIB, then NetEase when LRCLIB has no synced lyrics. Source is "LRCLIB" or "NetEase"; Complete = no source failed,
    /// so the pick may be cached. Null = nothing anywhere; throws when nothing was found and a source failed.
    /// </summary>
    static async Task<(string Text, string Source, bool Complete)?> LineLyrics(string title, string artist, string? album, double duration, CancellationToken cancel)
    {
        string? lrc = null;
        Exception? error = null;
        try { lrc = await FromLrclib(title, artist, album, duration, cancel); }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException or InvalidOperationException) { cancel.ThrowIfCancellationRequested(); error = e; }
        if (lrc != null && ParseLrc(lrc, "") is { Synced: true }) return (lrc, "LRCLIB", true);
        try { if (await FromNetEase(title, artist, duration, cancel) is { } netease) return (netease, "NetEase", error == null); }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException or InvalidOperationException or KeyNotFoundException) { cancel.ThrowIfCancellationRequested(); error ??= e; }
        if (lrc != null) return (lrc, "LRCLIB", error == null);
        if (error != null) throw error;
        return null;
    }

    /// <summary>Exact match first (LRCLIB tolerates ±2 s), then search: the best-scored candidate wins, synced on a tie.</summary>
    static async Task<string?> FromLrclib(string title, string artist, string? album, double duration, CancellationToken cancel)
    {
        static string Q(params (string k, string? v)[] p) => string.Join("&", p.Where(x => !string.IsNullOrEmpty(x.v)).Select(x => $"{x.k}={Uri.EscapeDataString(x.v!)}"));
        var cleanTitle = Extras.Replace(title, "").Trim() is { Length: > 0 } c ? c : title;
        var firstArtist = FirstArtist(artist) is { Length: > 0 } f ? f : artist;
        var length = duration > 0 ? Math.Round(duration).ToString(CultureInfo.InvariantCulture) : null;
        foreach (var (t, a, al) in new[] { (title, artist, album), (cleanTitle, firstArtist, (string?)null) }.Distinct())
            using (var r = await Http.GetAsync("https://lrclib.net/api/get?" + Q(("track_name", t), ("artist_name", a), ("album_name", al), ("duration", length)), cancel))
                if (r.IsSuccessStatusCode && JsonDocument.Parse(await r.Content.ReadAsStringAsync(cancel)).RootElement is var hit && Text(hit, "syncedLyrics") is { } synced)
                    return synced;
        using var s = await Http.GetAsync("https://lrclib.net/api/search?" + Q(("track_name", cleanTitle), ("artist_name", firstArtist)), cancel);
        s.EnsureSuccessStatusCode();
        var list = JsonDocument.Parse(await s.Content.ReadAsStringAsync(cancel)).RootElement.EnumerateArray().ToList();
        double Length(JsonElement e) => e.TryGetProperty("duration", out var d) && d.ValueKind == JsonValueKind.Number ? d.GetDouble() : 0;
        return list.Select(e => (Score: Score(title, artist, duration, Text(e, "trackName") ?? "", [Text(e, "artistName") ?? ""], Length(e)), Synced: Text(e, "syncedLyrics"), Plain: Text(e, "plainLyrics")))
            .Where(x => x.Score >= 0 && (x.Synced ?? x.Plain) != null)
            .OrderByDescending(x => x.Score).ThenBy(x => x.Synced == null)
            .Select(x => x.Synced ?? x.Plain).FirstOrDefault(); // unsynced text still reads fine as a static page
    }

    static readonly HttpClient NetEaseHttp = new() { Timeout = TimeSpan.FromSeconds(10), DefaultRequestHeaders = { { "User-Agent", "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/130.0 Safari/537.36" }, { "Referer", "https://music.163.com/" } } };
    static readonly Regex NetEaseCredit = new(@"^\[[^\]]*\]\s*(?:[^\n:：]{0,6}(?:作词|作曲|编曲|制作人|制作|混音|母带|和声|吉他|贝斯|鼓|监制|出品|录音|编写|词|曲)|lyrics by|composed by|arranged by|producer|written by)\s*[:：].*$", RegexOptions.Multiline | RegexOptions.IgnoreCase | RegexOptions.Compiled);

    /// <summary>NetEase Cloud Music (no key): best-scored search hit with synced lyrics, credit lines ("作词 : …") dropped.</summary>
    static async Task<string?> FromNetEase(string title, string artist, double duration, CancellationToken cancel)
    {
        var query = $"{(Extras.Replace(title, "").Trim() is { Length: > 0 } c ? c : title)} {FirstArtist(artist)}";
        using var s = await NetEaseHttp.GetAsync("https://music.163.com/api/search/get?type=1&limit=10&s=" + Uri.EscapeDataString(query), cancel);
        s.EnsureSuccessStatusCode();
        using var found = JsonDocument.Parse(await s.Content.ReadAsStringAsync(cancel));
        if (!found.RootElement.TryGetProperty("result", out var result) || !result.TryGetProperty("songs", out var songs) || songs.ValueKind != JsonValueKind.Array) return null;
        var ids = songs.EnumerateArray()
            .Select(e => (Id: e.GetProperty("id").GetInt64(), Score: Score(title, artist, duration, Text(e, "name") ?? "",
                e.TryGetProperty("artists", out var a) && a.ValueKind == JsonValueKind.Array ? [.. a.EnumerateArray().Select(x => Text(x, "name") ?? "")] : [],
                e.TryGetProperty("duration", out var d) && d.ValueKind == JsonValueKind.Number ? d.GetDouble() / 1000 : 0)))
            .Where(x => x.Score >= 0).OrderByDescending(x => x.Score).Select(x => x.Id).Take(2);
        foreach (var id in ids)
        {
            using var r = await NetEaseHttp.GetAsync($"https://music.163.com/api/song/lyric?id={id}&lv=1&kv=1&tv=-1", cancel);
            r.EnsureSuccessStatusCode();
            using var doc = JsonDocument.Parse(await r.Content.ReadAsStringAsync(cancel));
            if (doc.RootElement.TryGetProperty("lrc", out var lrc) && Text(lrc, "lyric") is { } text
                && NetEaseCredit.Replace(text, "") is var clean && ParseLrc(clean, "") is { Synced: true, Lines.Length: > 0 } parsed
                && !(parsed.Lines.Length == 1 && parsed.Lines[0].Text.Contains("纯音乐"))) return clean;
        }
        return null;
    }

    internal static readonly Regex Extras = new(@"\s*[\(\[][^\)\]]*[\)\]]|\s+(feat\.?|ft\.?|featuring)\s.*$|\s+-\s+(\d{4}\s+)?(remaster(ed)?|live|radio edit|single version|edit|version|deluxe|explicit|mono|stereo)\b.*$", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    // Keep names such as AC/DC intact; only explicit collaborator separators are relaxed.
    static readonly Regex ArtistSplit = new(@",|;|\s+&\s+|\s+(?:feat\.?|ft\.?|featuring|x|и|and)\s+", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    internal static string FirstArtist(string artist) => ArtistSplit.Split(artist)[0].Trim();

    /// <summary>
    /// How well a found track matches ours (after Lyricify's CompareHelper): title, artist and length, 0–7 each, scaled to 21
    /// when a part is unknown. -1 = reject: title or artist below 4, or lengths 5 s or more apart.
    /// </summary>
    public static int Score(string title, string? artist, double duration, string candTitle, IEnumerable<string> candArtists, double candDuration)
    {
        static string Norm(string s) => Regex.Replace(s.Normalize(NormalizationForm.FormKC).ToLowerInvariant().Replace('ё', 'е').Replace('’', '\'').Replace('[', '(').Replace(']', ')'), @"\s+", " ").Trim();
        static string Clean(string s) => new([.. Extras.Replace(Norm(s), "").Where(char.IsLetterOrDigit)]);
        static double Similar(string a, string b)
        {
            if (a.Length == 0 || b.Length == 0) return 0;
            var row = Enumerable.Range(0, b.Length + 1).ToArray();
            for (var i = 1; i <= a.Length; i++)
            {
                var diagonal = row[0];
                row[0] = i;
                for (var j = 1; j <= b.Length; j++)
                    (diagonal, row[j]) = (row[j], Math.Min(Math.Min(row[j], row[j - 1]) + 1, diagonal + (a[i - 1] == b[j - 1] ? 0 : 1)));
            }
            return 1 - (double)row[b.Length] / Math.Max(a.Length, b.Length);
        }
        string ta = Clean(title), tb = Clean(candTitle);
        var similar = Similar(ta, tb);
        var titleScore = Norm(title) == Norm(candTitle) ? 7 : ta.Length > 0 && ta == tb ? 6 : ta.Length > 0 && tb.Length > 0 && Math.Min(ta.Length, tb.Length) >= 0.5 * Math.Max(ta.Length, tb.Length) && (ta.Contains(tb) || tb.Contains(ta)) ? 4
            : similar >= 0.8 ? 4 : similar >= 0.6 ? 2 : 0;
        if (titleScore < 4) return -1;
        int total = titleScore, max = 7;
        var ours = ArtistSplit.Split(artist ?? "").Select(Clean).Where(a => a.Length > 0).ToArray();
        if (ours.Length > 0)
        {
            var theirs = candArtists.SelectMany(a => ArtistSplit.Split(a)).Select(Clean).Where(a => a.Length > 0).ToArray();
            var artistScore = ours.Any(theirs.Contains) ? 7 : ours.Any(a => theirs.Any(b => Math.Min(a.Length, b.Length) >= 3 && (a.Contains(b) || b.Contains(a)))) ? 4
                : ours.Any(a => theirs.Any(b => Math.Min(a.Length, b.Length) >= 5 && (Latin(a) != a || Latin(b) != b) && Similar(Latin(a), Latin(b)) >= 0.75)) ? 4 : 0; // "Элджей" is "Eldzhey" on Spotify
            if (artistScore < 4) return -1;
            (total, max) = (total + artistScore, max + 7);
        }
        if (duration > 0 && candDuration > 0)
        {
            var off = Math.Abs(duration - candDuration);
            if (off >= 5) return -1;
            (total, max) = (total + (off < 0.5 ? 7 : off < 1.5 ? 5 : off < 3.5 ? 2 : 0), max + 7);
        }
        return total * 21 / max;
    }

    const string Cyr = "абвгдеёжзийклмнопрстуфхцчшщъыьэюя";
    static readonly string[] Lat = ["a", "b", "v", "g", "d", "e", "e", "zh", "z", "i", "y", "k", "l", "m", "n", "o", "p", "r", "s", "t", "u", "f", "kh", "ts", "ch", "sh", "shch", "", "y", "", "e", "yu", "ya"];
    static string Latin(string s) => string.Concat(s.Select(c => Cyr.IndexOf(c) is var i and >= 0 ? Lat[i] : c.ToString()));

    static string? Text(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String && v.GetString() is { Length: > 0 } t ? t : null;

    public static LyricsDoc? Parse(string text, string source) =>
        text.TrimStart().StartsWith('<') ? ParseTtml(text, source) : ParseLrc(text, source);

    // ───────── TTML (Apple Music / Spicy Lyrics / spicy-translate) ─────────

    public static LyricsDoc? ParseTtml(string xml, string source)
    {
        XDocument doc;
        try { doc = XDocument.Parse(xml, LoadOptions.PreserveWhitespace); }
        catch (System.Xml.XmlException) { return null; }
        XNamespace ttm = "http://www.w3.org/ns/ttml#metadata";
        XNamespace itunes = "http://music.apple.com/lyric-ttml-internal";
        var translations = doc.Descendants().Where(e => e.Name.LocalName == "translation").Take(1)
            .SelectMany(t => t.Elements().Where(x => x.Name.LocalName == "text"))
            .Where(x => x.Attribute("for") != null)
            .GroupBy(x => (string)x.Attribute("for")!)
            .ToDictionary(g => g.Key, g => g.First().Value.Trim());
        var lines = new List<LyricLine>();
        foreach (var p in doc.Descendants().Where(e => e.Name.LocalName == "p"))
        {
            var inline = p.Elements().FirstOrDefault(e => (string?)e.Attribute(ttm + "role") == "x-translation");
            inline?.Remove();
            var translation = inline?.Value.Trim() is { Length: > 0 } it ? it
                : (string?)p.Attribute(itunes + "key") is { } k && translations.GetValueOrDefault(k) is { Length: > 0 } tt ? tt : null;
            var start = Time((string?)p.Attribute("begin"));
            var end = Time((string?)p.Attribute("end"));
            var lead = new List<Syllable>();
            var bg = new List<Syllable>();
            CollectSpans(p, lead, bg, ttm, inBackground: false);
            var words = lead.ToArray();
            var shown = words.Length > 0 ? words : bg.ToArray(); // a <p> with only x-bg = a background-only line
            var lineText = shown.Length > 0 ? Join(shown) : p.Value.Trim();
            if (lineText.Length == 0) continue;
            if (start < 0) start = shown.Length > 0 ? shown[0].Start : 0;
            if (end <= start) end = shown.Length > 0 ? shown[^1].End : start + 3;
            var opposite = (string?)p.Attribute(ttm + "agent") is { } agent && agent != "v1" && agent != "v1000";
            lines.Add(new LyricLine(start, end, lineText, words, opposite, [.. bg], translation));
        }
        var timed = lines.Any(l => l.End > 0);
        return lines.Count == 0 ? null : new LyricsDoc([.. lines.OrderBy(l => l.Start)], timed, source);
    }

    static void CollectSpans(XElement parent, List<Syllable> lead, List<Syllable> bg, XNamespace ttm, bool inBackground)
    {
        foreach (var node in parent.Nodes())
        {
            if (node is not XElement span || span.Name.LocalName != "span") continue;
            var isBg = inBackground || (string?)span.Attribute(ttm + "role") == "x-bg";
            if (span.Elements().Any(e => e.Name.LocalName == "span")) { CollectSpans(span, lead, bg, ttm, isBg); continue; }
            var text = span.Value.Trim().Trim('(', ')');
            if (text.Length == 0) continue;
            // no whitespace right after this span = the next span continues the same word
            var next = span.NextNode;
            var joined = next is XElement || (next is XText nt && nt.Value.Length == 0);
            var target = isBg ? bg : lead;
            target.Add(new Syllable(Time((string?)span.Attribute("begin")), Time((string?)span.Attribute("end")), text, joined));
        }
        for (var list = 0; list < 2; list++) // the last unit of a part always ends a word
        {
            var l = list == 0 ? lead : bg;
            if (l.Count > 0) l[^1] = l[^1] with { Joined = false };
        }
    }

    static string Join(IEnumerable<Syllable> s) => string.Concat(s.Select(x => x.Joined ? x.Text : x.Text + " ")).Trim();

    /// <summary>"1:02:03.456", "02:03.456", "3.456", "3.456s" or "500ms" → seconds (-1 when missing).</summary>
    static double Time(string? t)
    {
        if (string.IsNullOrWhiteSpace(t)) return -1;
        t = t.Trim();
        if (t.EndsWith("ms")) return double.TryParse(t[..^2], NumberStyles.Float, CultureInfo.InvariantCulture, out var ms) ? ms / 1000 : -1;
        if (t.EndsWith('s')) t = t[..^1];
        double total = 0;
        foreach (var part in t.Split(':'))
        {
            if (!double.TryParse(part, NumberStyles.Float, CultureInfo.InvariantCulture, out var v)) return -1;
            total = total * 60 + v;
        }
        return total;
    }

    // ───────── LRC, including "enhanced" LRC with <mm:ss.xx> word tags ─────────

    static readonly Regex LineTag = new(@"\[(\d+):(\d+(?:[.:]\d+)?)\]", RegexOptions.Compiled);
    static readonly Regex WordTag = new(@"<(\d+):(\d+(?:[.:]\d+)?)>", RegexOptions.Compiled);
    static readonly Regex OffsetTag = new(@"^\[offset:\s*([+-]?\d+)\]", RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.Multiline);

    static double Clock(Match m) => int.TryParse(m.Groups[1].Value, out var minutes)
        && double.TryParse(m.Groups[2].Value.Replace(':', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var seconds)
        && double.IsFinite(seconds) && seconds < 60 ? minutes * 60.0 + seconds : double.NaN;

    public static LyricsDoc? ParseLrc(string text, string source)
    {
        var offset = OffsetTag.Match(text) is { Success: true } o && int.TryParse(o.Groups[1].Value, out var milliseconds) ? milliseconds / 1000.0 : 0;
        var raw = new List<(double Start, string Body)>();
        var plain = new List<string>();
        foreach (var line in text.Replace("\r", "").Split('\n'))
        {
            var tags = LineTag.Matches(line);
            if (tags.Count == 0)
            {
                if (!line.TrimStart().StartsWith('[') && line.Trim().Length > 0) plain.Add(line.Trim());
                continue;
            }
            var body = line[(tags[^1].Index + tags[^1].Length)..];
            foreach (Match tag in tags)
                if (Clock(tag) is var time && double.IsFinite(time)) raw.Add((time - offset, body));
        }
        if (raw.Count == 0)
            return plain.Count == 0 ? null : new LyricsDoc([.. plain.Select(p => new LyricLine(0, 0, p, [], false, []))], false, source);

        raw = [.. raw.OrderBy(r => r.Start)]; // stable: a translation stays after its line
        var lines = new List<LyricLine>();
        for (var i = 0; i < raw.Count; i++)
        {
            var (start, body) = raw[i];
            if (lines.Count > 0 && Math.Abs(lines[^1].Start - start) < 0.001 && WordTag.Replace(body, "").Trim() is { Length: > 0 } tr)
            {
                if (tr != lines[^1].Text && lines[^1].Translation?.Split('\n').Contains(tr) != true) lines[^1] = lines[^1] with { Translation = lines[^1].Translation is { } had ? had + "\n" + tr : tr };
                continue;
            }
            var next = raw.Skip(i + 1).FirstOrDefault(r => r.Start > start + 0.001);
            var end = next.Body != null ? next.Start : start + 5;
            var words = WordTimes(body, start, end, offset);
            var lineText = WordTag.Replace(body, "").Trim();
            if (lineText.Length == 0) { if (lines.Count > 0) lines[^1] = lines[^1] with { End = Math.Min(lines[^1].End, start) }; continue; } // empty line = end of the previous one
            lines.Add(new LyricLine(start, end, lineText, words, false, []));
        }
        return new LyricsDoc([.. lines], true, source);
    }

    static Syllable[] WordTimes(string body, double lineStart, double lineEnd, double offset)
    {
        var tags = WordTag.Matches(body);
        if (tags.Count == 0) return [];
        var words = new List<Syllable>();
        for (var i = 0; i < tags.Count; i++)
        {
            var from = tags[i].Index + tags[i].Length;
            var to = i + 1 < tags.Count ? tags[i + 1].Index : body.Length;
            var piece = body[from..to];
            if (piece.Trim().Length == 0) continue;
            var start = Clock(tags[i]) - offset;
            var end = i + 1 < tags.Count ? Clock(tags[i + 1]) - offset : lineEnd;
            if (!double.IsFinite(start)) continue;
            if (!double.IsFinite(end)) end = lineEnd;
            words.Add(new Syllable(start, Math.Max(start + 0.05, end), piece.Trim(), !piece.EndsWith(' ') && i + 1 < tags.Count && !body[to..].StartsWith(' ')));
        }
        return [.. words];
    }
}
