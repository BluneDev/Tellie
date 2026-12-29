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
    /// <summary>Each series' episodes, by its remote id: a playlist lists them all, so there is nothing to ask for later.</summary>
    public Dictionary<string, List<Episode>> Episodes { get; } = new();
    /// <summary>Guide URLs from the header's url-tvg / x-tvg-url attribute.</summary>
    public List<string> EpgUrls { get; } = new();
}

/// <summary>
/// Streaming M3U parser: #EXTINF attributes (tvg-id, tvg-name, tvg-logo, tvg-chno, group-title, catchup*),
/// #KODIPROP DRM lines and #EXTVLCOPT user agents. Entries whose URL has /movie/ or /series/, or ends in a
/// video file's extension, are VOD; everything else is live TV. Episodes (SxxEyy in the name) make one series per show.
/// The rules and the series ids are the Android app's, so that favourites and progress cross between the two.
/// </summary>
public static class M3uParser
{
    private static readonly Regex Attr = new("([\\w-]+)=\"([^\"]*)\"", RegexOptions.Compiled);

    public static async Task<M3uResult> ParseAsync(TextReader reader, CancellationToken ct = default)
    {
        var res = new M3uResult();
        var cats = new Dictionary<(Kind, string), Category>();
        var ids = new Dictionary<string, string>(StringComparer.Ordinal); // channel id -> the group it was given out in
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
            Emit(res, cats, ids, p, line);
            p = null;
        }
        foreach (var show in res.Episodes.Keys.ToList())
            res.Episodes[show] = res.Episodes[show].OrderBy(e => e.Season).ThenBy(e => e.Number).ToList();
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

    private static readonly Regex SeasonEpisode = new(@"\bS(\d{1,2})\s*E(\d{1,3})\b", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly HashSet<string> VideoFiles = new(StringComparer.OrdinalIgnoreCase) { "mp4", "mkv", "avi", "mov", "m4v", "wmv", "flv", "webm", "mpg", "mpeg" };

    /// <summary>The address without its "|Header=…" suffix: what an episode is known by, so that a header change doesn't lose its progress.</summary>
    private static string Address(string url) => url.Split('|')[0];

    private static Kind Classify(string url)
    {
        var path = url.Split('|', '?', '#')[0];
        if (path.Contains("/movie/", StringComparison.OrdinalIgnoreCase)) return Kind.Movie;
        if (path.Contains("/series/", StringComparison.OrdinalIgnoreCase)) return Kind.Series;
        var file = path[(path.LastIndexOf('/') + 1)..];
        var dot = file.LastIndexOf('.');
        return dot >= 0 && VideoFiles.Contains(file[(dot + 1)..]) ? Kind.Movie : Kind.Live;
    }

    /// <summary>
    /// A channel is known by its guide id, or by its address when that is missing or taken. An address listed again in another
    /// category is a channel there too, under "address#in=category" (the Android app's id for it); the first keeps the plain one.
    /// </summary>
    private static string ChannelId(Dictionary<string, string> ids, Pending p, string url)
    {
        var group = A(p, "group-title") ?? "";
        var id = A(p, "tvg-id") is { } guide && !ids.ContainsKey(guide) ? guide : url;
        if (id == url && ids.TryGetValue(url, out var first) && first != group) id = $"{url}#in={group}";
        ids.TryAdd(id, group);
        return id;
    }

    private static void Emit(M3uResult res, Dictionary<(Kind, string), Category> cats, Dictionary<string, string> ids, Pending p, string url)
    {
        var kind = Classify(url);
        var numbered = kind == Kind.Live ? null : SeasonEpisode.Match(p.Name) is { Success: true } m ? m : null;
        var show = numbered == null ? "" : p.Name[..numbered.Index].Trim().TrimEnd('-', '|', ':', '.').Trim();
        if (show.Length > 0) kind = Kind.Series;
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
                var title = show.Length > 0 ? show : p.Name;
                var seriesId = "series:" + title.Trim().ToLowerInvariant();
                if (!res.Episodes.TryGetValue(seriesId, out var episodes))
                {
                    res.Episodes[seriesId] = episodes = new();
                    res.Series.Add(new Series { RemoteId = seriesId, Name = title, Poster = logo, CategoryRemoteId = group });
                }
                var key = Address(url);
                if (episodes.Any(e => e.RemoteId == key)) break;
                var found = SeasonEpisode.Match(p.Name);
                episodes.Add(new Episode
                {
                    RemoteId = key, Title = p.Name, Thumb = logo, StreamUrl = url,
                    Season = found.Success ? int.Parse(found.Groups[1].Value) : 1,
                    Number = found.Success ? int.Parse(found.Groups[2].Value) : episodes.Count + 1,
                });
                break;
            default:
                int? num = int.TryParse(A(p, "tvg-chno"), out var n) ? n : null;
                int? days = int.TryParse(A(p, "catchup-days"), out var d) ? d : null;
                string? cu = null;
                var cuType = A(p, "catchup");
                if (cuType != null || A(p, "catchup-source") != null) cu = $"{cuType ?? "default"}|{A(p, "catchup-source") ?? ""}";
                res.Channels.Add(new Channel
                {
                    RemoteId = ChannelId(ids, p, url),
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
