using System.Text.RegularExpressions;
using Tellie.Core.Models;

namespace Tellie.Core.Parsing;

/// <summary>Result of parsing an M3U/M3U8 playlist.</summary>
public sealed class M3uResult
{
    public List<Category> Categories { get; } = new();
    public List<Channel> Channels { get; } = new();
    public List<Movie> Movies { get; } = new();
    public List<Series> Series { get; } = new();
    /// <summary>Guide URLs from the header's url-tvg / x-tvg-url attribute.</summary>
    public List<string> EpgUrls { get; } = new();
}

/// <summary>
/// Streaming M3U parser: #EXTINF attributes (tvg-id, tvg-name, tvg-logo, tvg-chno, group-title, catchup*),
/// #KODIPROP DRM lines and #EXTVLCOPT user agents. Entries whose URL has /movie/ or /series/ are
/// treated as VOD (the Xtream-style M3U layout); everything else is live TV.
/// </summary>
public static class M3uParser
{
    private static readonly Regex Attr = new("([\\w-]+)=\"([^\"]*)\"", RegexOptions.Compiled);

    public static async Task<M3uResult> ParseAsync(TextReader reader, CancellationToken ct = default)
    {
        var res = new M3uResult();
        var cats = new Dictionary<(Kind, string), Category>();
        string? header = null;
        Pending? p = null;
        string? line;
        while ((line = await reader.ReadLineAsync(ct).ConfigureAwait(false)) != null)
        {
            line = line.Trim();
            if (line.Length == 0) continue;
            if (line.StartsWith("#EXTM3U", StringComparison.OrdinalIgnoreCase)) { header = line; continue; }
            if (line.StartsWith("#EXTINF", StringComparison.OrdinalIgnoreCase)) { p = ParseExtInf(line); continue; }
            if (line.StartsWith("#KODIPROP:", StringComparison.OrdinalIgnoreCase) && p != null)
            {
                var kv = line[10..];
                var eq = kv.IndexOf('=');
                if (eq > 0)
                {
                    var key = kv[..eq].Trim(); var val = kv[(eq + 1)..].Trim();
                    if (key.EndsWith("license_type", StringComparison.OrdinalIgnoreCase)) p.DrmType = val;
                    else if (key.EndsWith("license_key", StringComparison.OrdinalIgnoreCase)) p.DrmKey = val;
                }
                continue;
            }
            if (line.StartsWith("#EXTVLCOPT:", StringComparison.OrdinalIgnoreCase) && p != null)
            {
                var kv = line[11..];
                if (kv.StartsWith("http-user-agent=", StringComparison.OrdinalIgnoreCase)) p.UserAgent = kv[16..];
                continue;
            }
            if (line.StartsWith('#')) continue;
            if (p == null) continue; // a URL with no #EXTINF is ignored
            Emit(res, cats, p, line);
            p = null;
        }
        if (header != null)
            foreach (var m in Attr.Matches(header).Cast<Match>())
                if (m.Groups[1].Value is "url-tvg" or "x-tvg-url" or "tvg-url")
                    foreach (var u in m.Groups[2].Value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                        res.EpgUrls.Add(u);
        return res;
    }

    public static Task<M3uResult> ParseAsync(string text, CancellationToken ct = default) =>
        ParseAsync(new StringReader(text), ct);

    private sealed class Pending
    {
        public string Name = "";
        public Dictionary<string, string> Attrs = new(StringComparer.OrdinalIgnoreCase);
        public string? DrmType, DrmKey, UserAgent;
    }

    private static Pending ParseExtInf(string line)
    {
        var p = new Pending();
        // Name is whatever follows the first comma that is outside double quotes.
        var inQuote = false; var comma = -1;
        for (var i = 0; i < line.Length; i++)
        {
            if (line[i] == '"') inQuote = !inQuote;
            else if (line[i] == ',' && !inQuote) { comma = i; break; }
        }
        var head = comma >= 0 ? line[..comma] : line;
        p.Name = comma >= 0 ? line[(comma + 1)..].Trim() : "";
        foreach (var m in Attr.Matches(head).Cast<Match>()) p.Attrs[m.Groups[1].Value] = m.Groups[2].Value;
        if (p.Name.Length == 0 && p.Attrs.TryGetValue("tvg-name", out var tn)) p.Name = tn;
        return p;
    }

    private static string? A(Pending p, string key) => p.Attrs.TryGetValue(key, out var v) && v.Length > 0 ? v : null;

    private static void Emit(M3uResult res, Dictionary<(Kind, string), Category> cats, Pending p, string url)
    {
        var kind = url.Contains("/movie/", StringComparison.OrdinalIgnoreCase) ? Kind.Movie
                 : url.Contains("/series/", StringComparison.OrdinalIgnoreCase) ? Kind.Series : Kind.Live;
        var group = A(p, "group-title") ?? "Uncategorised";
        if (!cats.TryGetValue((kind, group), out var cat))
        {
            cat = new Category { Kind = kind, RemoteId = group, Name = group, SortOrder = cats.Count };
            cats[(kind, group)] = cat;
            res.Categories.Add(cat);
        }
        var logo = A(p, "tvg-logo");
        switch (kind)
        {
            case Kind.Movie:
                res.Movies.Add(new Movie { RemoteId = url, Name = p.Name, Poster = logo, StreamUrl = url, CategoryRemoteId = group });
                break;
            case Kind.Series:
                res.Series.Add(new Series { RemoteId = url, Name = p.Name, Poster = logo, CategoryRemoteId = group });
                break;
            default:
                int? num = int.TryParse(A(p, "tvg-chno"), out var n) ? n : null;
                int? days = int.TryParse(A(p, "catchup-days"), out var d) ? d : null;
                string? cu = null;
                var cuType = A(p, "catchup");
                if (cuType != null || A(p, "catchup-source") != null) cu = $"{cuType ?? "default"}|{A(p, "catchup-source") ?? ""}";
                res.Channels.Add(new Channel
                {
                    RemoteId = A(p, "tvg-id") is { } id && !res.Channels.Any(c => c.RemoteId == id) ? id : url,
                    Name = p.Name,
                    Logo = logo,
                    Number = num,
                    TvgId = A(p, "tvg-id"),
                    StreamUrl = url,
                    CategoryRemoteId = group,
                    ArchiveDays = days ?? (cu != null ? 7 : null),
                    CatchupSource = cu,
                    DrmType = p.DrmType,
                    DrmKey = p.DrmKey,
                });
                break;
        }
    }
}
