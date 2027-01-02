using System.Text.Json;
using Tellie.Core.Vod;
using Tellie.Core.Models;

namespace Tellie.Core.Xtream;

public sealed class XtreamAuthException : Exception
{
    public XtreamAuthException(string message) : base(message) { }
}

public sealed record XtreamAuth(
    bool Active, string? Status, int MaxConnections, int ActiveConnections, DateTimeOffset? Expires, bool IsTrial, string BaseUrl);

/// <summary>Client for the Xtream Codes player_api.php. Providers vary: numbers often arrive as strings.</summary>
public sealed class XtreamClient
{
    private readonly HttpClient _http;
    private readonly string _base;
    private readonly string _user;
    private readonly string _pass;
    private readonly StreamFormat _format;

    public XtreamClient(HttpClient http, string baseUrl, string username, string password, StreamFormat format = StreamFormat.Ts)
    {
        _http = http;
        _base = NormaliseBase(baseUrl);
        _user = username;
        _pass = password;
        _format = format;
    }

    public static string NormaliseBase(string url)
    {
        url = url.Trim();
        if (!url.Contains("://")) url = "http://" + url;
        var u = new Uri(url);
        // Users paste "http://host:port/player_api.php?..." or "http://host/c/": keep scheme://authority only.
        return $"{u.Scheme}://{u.Authority}";
    }

    private string Api(string? action = null, string? extra = null)
    {
        var q = $"{_base}/player_api.php?username={Uri.EscapeDataString(_user)}&password={Uri.EscapeDataString(_pass)}";
        if (action != null) q += "&action=" + action;
        if (extra != null) q += "&" + extra;
        return q;
    }

    public string XmltvUrl => $"{_base}/xmltv.php?username={Uri.EscapeDataString(_user)}&password={Uri.EscapeDataString(_pass)}";

    private async Task<JsonDocument> GetJson(string url, CancellationToken ct)
    {
        using var resp = await _http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        if ((int)resp.StatusCode is 401 or 403) throw new XtreamAuthException("The server refused the login.");
        resp.EnsureSuccessStatusCode();
        await using var s = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        return await JsonDocument.ParseAsync(s, cancellationToken: ct).ConfigureAwait(false);
    }

    public async Task<XtreamAuth> AuthenticateAsync(CancellationToken ct = default)
    {
        using var doc = await GetJson(Api(), ct).ConfigureAwait(false);
        var root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("user_info", out var ui) || ui.ValueKind != JsonValueKind.Object)
            throw new XtreamAuthException("Not an Xtream server, or the login was refused.");
        var auth = ui.Int("auth");
        if (auth == 0) throw new XtreamAuthException("The username or password was refused.");
        var status = ui.Str("status");
        long? exp = ui.Long("exp_date");
        return new XtreamAuth(
            Active: string.Equals(status, "Active", StringComparison.OrdinalIgnoreCase) || status == null,
            Status: status,
            MaxConnections: ui.Int("max_connections") ?? 0,
            ActiveConnections: ui.Int("active_cons") ?? 0,
            Expires: exp is > 0 ? DateTimeOffset.FromUnixTimeSeconds(exp.Value) : null,
            IsTrial: ui.Int("is_trial") == 1,
            BaseUrl: _base);
    }

    public async Task<List<Category>> GetCategoriesAsync(Kind kind, CancellationToken ct = default)
    {
        var action = kind switch { Kind.Live => "get_live_categories", Kind.Movie => "get_vod_categories", _ => "get_series_categories" };
        using var doc = await GetJson(Api(action), ct).ConfigureAwait(false);
        var list = new List<Category>();
        if (doc.RootElement.ValueKind != JsonValueKind.Array) return list;
        var i = 0;
        foreach (var e in doc.RootElement.EnumerateArray())
        {
            var id = e.Str("category_id");
            if (id == null) continue;
            list.Add(new Category { Kind = kind, RemoteId = id, Name = e.Str("category_name") ?? id, SortOrder = i++ });
        }
        return list;
    }

    public async Task<List<Channel>> GetLiveStreamsAsync(CancellationToken ct = default)
    {
        using var doc = await GetJson(Api("get_live_streams"), ct).ConfigureAwait(false);
        var list = new List<Channel>();
        if (doc.RootElement.ValueKind != JsonValueKind.Array) return list;
        var ext = _format == StreamFormat.Hls ? "m3u8" : "ts";
        foreach (var e in doc.RootElement.EnumerateArray())
        {
            var id = e.Str("stream_id");
            if (id == null) continue;
            var epgId = e.Str("epg_channel_id");
            list.Add(new Channel
            {
                RemoteId = id,
                Name = e.Str("name") ?? id,
                Logo = NullIfEmpty(e.Str("stream_icon")),
                Number = e.Int("num"),
                TvgId = NullIfEmpty(epgId),
                EpgChannelId = NullIfEmpty(epgId),
                CategoryRemoteId = e.Str("category_id"),
                ArchiveDays = e.Int("tv_archive") == 1 ? (e.Int("tv_archive_duration") is > 0 and var d ? d : 7) : null,
                StreamUrl = $"{_base}/live/{UrlTokens.User}/{UrlTokens.Pass}/{id}.{ext}",
            });
        }
        return list;
    }

    public async Task<List<Movie>> GetVodStreamsAsync(CancellationToken ct = default)
    {
        using var doc = await GetJson(Api("get_vod_streams"), ct).ConfigureAwait(false);
        var list = new List<Movie>();
        if (doc.RootElement.ValueKind != JsonValueKind.Array) return list;
        foreach (var e in doc.RootElement.EnumerateArray())
        {
            var id = e.Str("stream_id");
            if (id == null) continue;
            var ext = NullIfEmpty(e.Str("container_extension")) ?? "mp4";
            list.Add(new Movie
            {
                RemoteId = id,
                Name = e.Str("name") ?? id,
                Poster = NullIfEmpty(e.Str("stream_icon")),
                Year = ParseYear(e.Str("year")) ?? ParseYear(e.Str("releasedate")),
                Rating = e.Double("rating"),
                AddedAt = (e.Long("added") ?? 0) * 1000,
                CategoryRemoteId = e.Str("category_id"),
                StreamUrl = $"{_base}/movie/{UrlTokens.User}/{UrlTokens.Pass}/{id}.{ext}",
            });
        }
        return list;
    }

    public async Task<Movie> GetVodInfoAsync(Movie movie, CancellationToken ct = default)
    {
        using var doc = await GetJson(Api("get_vod_info", "vod_id=" + Uri.EscapeDataString(movie.RemoteId)), ct).ConfigureAwait(false);
        movie.Trailer = "";
        if (doc.RootElement.ValueKind == JsonValueKind.Object && doc.RootElement.TryGetProperty("info", out var info) && info.ValueKind == JsonValueKind.Object)
        {
            movie.Trailer = Trailers.YouTube(info.Str("youtube_trailer")) ?? "";
            movie.Plot = NullIfEmpty(info.Str("plot") ?? info.Str("description"));
            movie.Genre = NullIfEmpty(info.Str("genre"));
            movie.Director = NullIfEmpty(info.Str("director"));
            movie.Cast = NullIfEmpty(info.Str("cast") ?? info.Str("actors"));
            movie.Backdrop = FirstString(info, "backdrop_path");
            movie.DurationSecs = info.Int("duration_secs");
            movie.Poster ??= NullIfEmpty(info.Str("movie_image"));
            movie.Year ??= ParseYear(info.Str("releasedate"));
        }
        return movie;
    }

    public async Task<List<Series>> GetSeriesAsync(CancellationToken ct = default)
    {
        using var doc = await GetJson(Api("get_series"), ct).ConfigureAwait(false);
        var list = new List<Series>();
        if (doc.RootElement.ValueKind != JsonValueKind.Array) return list;
        foreach (var e in doc.RootElement.EnumerateArray())
        {
            var id = e.Str("series_id");
            if (id == null) continue;
            list.Add(new Series
            {
                RemoteId = id,
                Name = e.Str("name") ?? id,
                Poster = NullIfEmpty(e.Str("cover")),
                Year = ParseYear(e.Str("releaseDate") ?? e.Str("release_date") ?? e.Str("year")),
                Rating = e.Double("rating"),
                AddedAt = (e.Long("last_modified") ?? 0) * 1000,
                Plot = NullIfEmpty(e.Str("plot")),
                Genre = NullIfEmpty(e.Str("genre")),
                Backdrop = FirstString(e, "backdrop_path"),
                CategoryRemoteId = e.Str("category_id"),
            });
        }
        return list;
    }

    public async Task<(Series series, List<Episode> episodes)> GetSeriesInfoAsync(Series series, CancellationToken ct = default)
    {
        using var doc = await GetJson(Api("get_series_info", "series_id=" + Uri.EscapeDataString(series.RemoteId)), ct).ConfigureAwait(false);
        var eps = new List<Episode>();
        var root = doc.RootElement;
        series.Trailer = "";
        if (root.ValueKind != JsonValueKind.Object) return (series, eps);
        if (root.TryGetProperty("info", out var info) && info.ValueKind == JsonValueKind.Object)
        {
            series.Trailer = Trailers.YouTube(info.Str("youtube_trailer")) ?? "";
            series.Plot ??= NullIfEmpty(info.Str("plot"));
            series.Genre ??= NullIfEmpty(info.Str("genre"));
            series.Backdrop ??= FirstString(info, "backdrop_path");
            series.Poster ??= NullIfEmpty(info.Str("cover"));
        }
        if (root.TryGetProperty("episodes", out var episodes))
        {
            // Either { "1": [..], "2": [..] } or a flat array of episodes.
            IEnumerable<JsonElement> all = episodes.ValueKind switch
            {
                JsonValueKind.Object => episodes.EnumerateObject().SelectMany(p => p.Value.ValueKind == JsonValueKind.Array ? p.Value.EnumerateArray() : Enumerable.Empty<JsonElement>()),
                JsonValueKind.Array => episodes.EnumerateArray().SelectMany(x => x.ValueKind == JsonValueKind.Array ? (IEnumerable<JsonElement>)x.EnumerateArray() : new[] { x }),
                _ => Enumerable.Empty<JsonElement>(),
            };
            foreach (var e in all)
            {
                var id = e.Str("id");
                if (id == null) continue;
                var ext = NullIfEmpty(e.Str("container_extension")) ?? "mp4";
                JsonElement einfo = default;
                var hasInfo = e.TryGetProperty("info", out einfo) && einfo.ValueKind == JsonValueKind.Object;
                eps.Add(new Episode
                {
                    RemoteId = id,
                    Season = e.Int("season") ?? 1,
                    Number = e.Int("episode_num") ?? 0,
                    Title = e.Str("title") ?? $"Episode {e.Int("episode_num")}",
                    Plot = hasInfo ? NullIfEmpty(einfo.Str("plot")) : null,
                    Thumb = hasInfo ? NullIfEmpty(einfo.Str("movie_image")) : null,
                    DurationSecs = hasInfo ? einfo.Int("duration_secs") : null,
                    StreamUrl = $"{_base}/series/{UrlTokens.User}/{UrlTokens.Pass}/{id}.{ext}",
                });
            }
        }
        eps.Sort((a, b) => a.Season != b.Season ? a.Season.CompareTo(b.Season) : a.Number.CompareTo(b.Number));
        return (series, eps);
    }

    /// <summary>Xtream catch-up ("timeshift") link for a programme that has aired.</summary>
    public static string CatchUpUrl(string baseUrl, string user, string pass, string streamId, DateTimeOffset start, int minutes, string ext = "ts")
    {
        // The server expects its own local time; most panels accept UTC when the user's timezone is unknown.
        var stamp = start.UtcDateTime.ToString("yyyy-MM-dd:HH-mm", System.Globalization.CultureInfo.InvariantCulture);
        return $"{NormaliseBase(baseUrl)}/timeshift/{Uri.EscapeDataString(user)}/{Uri.EscapeDataString(pass)}/{minutes}/{stamp}/{streamId}.{ext}";
    }

    private static string? NullIfEmpty(string? s) => string.IsNullOrWhiteSpace(s) ? null : s;

    private static int? ParseYear(string? s)
    {
        if (s is { Length: >= 4 } && int.TryParse(s.AsSpan(0, 4), out var y) && y is > 1880 and < 2200) return y;
        return null;
    }

    private static string? FirstString(JsonElement e, string prop)
    {
        if (!e.TryGetProperty(prop, out var v)) return null;
        if (v.ValueKind == JsonValueKind.Array) return v.EnumerateArray().Select(x => x.ValueKind == JsonValueKind.String ? x.GetString() : null).FirstOrDefault(x => !string.IsNullOrEmpty(x));
        return v.ValueKind == JsonValueKind.String && !string.IsNullOrEmpty(v.GetString()) ? v.GetString() : null;
    }
}

/// <summary>Tolerant JSON accessors: Xtream panels return numbers as strings and strings as numbers.</summary>
internal static class JsonExt
{
    public static string? Str(this JsonElement e, string prop)
    {
        if (e.ValueKind != JsonValueKind.Object || !e.TryGetProperty(prop, out var v)) return null;
        return v.ValueKind switch
        {
            JsonValueKind.String => v.GetString(),
            JsonValueKind.Number => v.GetRawText(),
            JsonValueKind.True => "true",
            JsonValueKind.False => "false",
            _ => null,
        };
    }

    public static long? Long(this JsonElement e, string prop) =>
        long.TryParse(e.Str(prop), out var n) ? n : double.TryParse(e.Str(prop), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var d) ? (long)d : null;

    public static int? Int(this JsonElement e, string prop) => Long(e, prop) is { } n and >= int.MinValue and <= int.MaxValue ? (int)n : null;

    public static double? Double(this JsonElement e, string prop) =>
        double.TryParse(e.Str(prop), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var d) ? d : null;
}
