using System.Net;
using System.Net.Http;
using System.Text.Json;

namespace Pylon;

/// <summary>
/// Booppad's lyrics proxy: one request answers with TTML from whichever source had the track (word-synced ones first).
/// Address and answer format live here only. Draft contract: GET {Endpoint}?title&artist&album&duration&isrc,
/// 200 { ttml, sync: "word"|"line", source, attribution: { text, url }|null }, 404 nothing, 429/503 + Retry-After.
/// </summary>
public static class LyricsProxy
{
    static readonly string[] Endpoints = Environment.GetEnvironmentVariable("PYLON_LYRICS_PROXY") is { Length: > 0 } custom
        ? [custom]
        : ["https://api-l-g.booppad.pw/v1/lyrics", "https://api-l.booppad.pw/v1/lyrics"];
    static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(10), DefaultRequestHeaders = { { "User-Agent", "Pylon (https://github.com/MeowKusTrue/Pylon)" } } };
    static DateTime _pausedUntil;

    public static bool Paused => DateTime.UtcNow < _pausedUntil;

    /// <summary>Json = the proxy's answer; Missing = it has nothing for the track (cache that). Both empty = busy or unreachable: ask again later.</summary>
    public static async Task<(string? Json, bool Missing)> FetchAsync(string title, string artist, string? album, double duration, CancellationToken cancel)
    {
        if (Paused) return (null, false);
        var query = $"?title={Uri.EscapeDataString(title)}&artist={Uri.EscapeDataString(artist)}&duration={(int)Math.Round(duration)}"
                    + (string.IsNullOrWhiteSpace(album) ? "" : $"&album={Uri.EscapeDataString(album)}");
        double? wait = null;
        foreach (var endpoint in Endpoints)
        {
            try
            {
                using var r = await Http.GetAsync(endpoint + query, cancel);
                if (r.StatusCode == HttpStatusCode.OK) return (await r.Content.ReadAsStringAsync(cancel), false);
                if (r.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.BadRequest) return (null, true);
                wait = r.Headers.RetryAfter?.Delta?.TotalSeconds ?? 60;
                if (r.StatusCode is HttpStatusCode.TooManyRequests or HttpStatusCode.ServiceUnavailable) break;
            }
            catch (Exception e) when (e is HttpRequestException or TaskCanceledException && !cancel.IsCancellationRequested)
            {
                wait = 300;
            }
        }
        if (wait is { } w) Pause(w);
        return (null, false);
    }

    static void Pause(double seconds) => _pausedUntil = DateTime.UtcNow.AddSeconds(Math.Clamp(seconds, 30, 3600));

    /// <summary>Only word-synced answers: lines are what LRCLIB gives us directly.</summary>
    public static LyricsDoc? Parse(string json)
    {
        using var d = JsonDocument.Parse(json);
        var root = d.RootElement;
        if (root.GetProperty("sync").GetString() != "word" || root.GetProperty("ttml").GetString() is not { Length: > 0 } ttml) return null;
        var source = root.TryGetProperty("source", out var s) && s.GetString() is { Length: > 0 } name ? name : "Booppad";
        if (Lyrics.ParseTtml(ttml, source) is not { } doc || !doc.Lines.Any(l => l.Words.Length > 0)) return null;
        if (root.TryGetProperty("attribution", out var a) && a.ValueKind == JsonValueKind.Object && a.TryGetProperty("text", out var t) && t.GetString() is { Length: > 0 } text)
            return doc with { Credits = [(text, a.TryGetProperty("url", out var u) ? u.GetString() : null)] };
        return doc;
    }
}
