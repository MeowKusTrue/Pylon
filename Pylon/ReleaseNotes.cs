using System.Text.RegularExpressions;

namespace Pylon;

public static class ReleaseNotes
{
    public static List<(Version Version, string Body)> ParseChangelog(string md) =>
        [.. Regex.Matches(md.Replace("\r\n", "\n"), @"^## v?(\d+(?:\.\d+){1,3})[^\n]*\n(.*?)(?=^## |\z)", RegexOptions.Multiline | RegexOptions.Singleline)
            .Where(m => Version.TryParse(m.Groups[1].Value, out _))
            .Select(m => (Version.Parse(m.Groups[1].Value), m.Groups[2].Value.Trim()))];

    public static List<string> Pick(string body, bool ru)
    {
        var from = body.IndexOf("<!-- ru -->", StringComparison.Ordinal);
        var to = body.IndexOf("<!-- en -->", StringComparison.Ordinal);
        if (from >= 0 && to >= 0)
        {
            var (a, b) = ru ? (from, to > from ? to : body.Length) : (to, from > to ? from : body.Length);
            body = body[(a + 11)..b];
        }
        return [.. body.Replace("\r\n", "\n").Split('\n').Select(l => l.Trim())
            .Where(l => l.StartsWith("- ") || l.StartsWith("* "))
            .Select(l => l[2..].Replace("**", "").Replace("`", "").Trim())
            .Where(l => l.Length > 0)];
    }

    static Version Norm(Version v) => new(v.Major, v.Minor, Math.Max(0, v.Build));

    public static List<(Version Version, List<string> Items)> Collect(IEnumerable<(Version Version, string Body)> all, Version after, Version upTo, bool ru) =>
        [.. all.Select(e => (Version: Norm(e.Version), e.Body))
            .Where(e => e.Version > Norm(after) && e.Version <= Norm(upTo))
            .GroupBy(e => e.Version).Select(g => g.First())
            .OrderByDescending(e => e.Version)
            .Select(e => (e.Version, Pick(e.Body, ru)))
            .Where(e => e.Item2.Count > 0)];
}
