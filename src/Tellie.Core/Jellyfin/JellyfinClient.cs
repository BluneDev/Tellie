using System.Net;
using System.Net.Http.Headers;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using Tellie.Core.Models;
using Tellie.Core.Vod;
using Tellie.Core.Xtream;

namespace Tellie.Core.Jellyfin;

/// <summary>A signed-in user: the token goes in a header (and, as <see cref="UrlTokens.Pass"/>, in stream links).</summary>
public sealed record JellyfinSession(string Token, string UserId);

public sealed record JellyfinLibrary(string Id, string Name, Kind Kind);

/// <summary>A part-watched movie or episode on the server. <c>ItemRemoteId</c> is the movie, or the series for an episode.</summary>
public sealed record JellyfinResume(Kind Kind, string ItemRemoteId, string EpisodeRemoteId, long PositionMs, long DurationMs, long UpdatedAt);

/// <summary>An InvalidOperationException so the places that already show sync problems to the person show this one too.</summary>
public sealed class JellyfinException : InvalidOperationException
{
    public int Code { get; }
    public bool WrongLogin => Code == 401;
    public JellyfinException(int code, string path, bool emby)
        : base(code == 401 ? "Wrong username or password." : $"{(emby ? "Emby" : "Jellyfin")} answered HTTP {code} ({path}).") => Code = code;
}

/// <summary>
/// A Jellyfin or Emby server as a source of Movies and Series. Emby is the API Jellyfin was forked from: the same calls
/// under /emby, with X-Emby headers. Stored stream links carry <see cref="UrlTokens.Pass"/>, never the token itself.
/// </summary>
public sealed class JellyfinClient
{
    public const int PageSize = 2000;
    private const long TicksPerMs = 10_000;

    private readonly HttpClient _http;
    private readonly bool _emby;
    private readonly string _header;
    private string _base;

    public JellyfinClient(HttpClient http, string typedAddress, bool emby, string deviceId, string deviceName, string appVersion)
    {
        _http = http; _emby = emby;
        _base = emby ? JellyfinAddress.EmbyBase(typedAddress) : JellyfinAddress.Base(typedAddress);
        _header = $"MediaBrowser Client=\"Tellie\", Device=\"{deviceName.Replace("\"", "")}\", DeviceId=\"{deviceId}\", Version=\"{appVersion}\"";
    }

    /// <summary>The address in use (after <see cref="ResolveAsync"/>, the one the server really answered at).</summary>
    public string BaseUrl => _base;

    /// <summary>A stable id for this PC, so the server lists one device and not a new one per sign-in.</summary>
    public static string DeviceIdFor(string machineName) =>
        Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes("Tellie|" + machineName)))[..32].ToLowerInvariant();

    /// <summary>The stored link of one item; the token is put in when it is played.</summary>
    public static string StreamUrl(string baseUrl, string itemId) =>
        $"{baseUrl.TrimEnd('/')}/Videos/{Uri.EscapeDataString(itemId)}/stream?static=true&api_key={UrlTokens.Pass}";

    // ---- requests -----------------------------------------------------------------------------------------------

    private HttpRequestMessage Request(HttpMethod method, string path, string? token)
    {
        var req = new HttpRequestMessage(method, _base + path);
        req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        if (_emby)
        {
            req.Headers.TryAddWithoutValidation("X-Emby-Authorization", _header);
            if (token != null) req.Headers.TryAddWithoutValidation("X-Emby-Token", token);
        }
        else req.Headers.TryAddWithoutValidation("Authorization", token == null ? _header : $"{_header}, Token=\"{token}\"");
        return req;
    }

    private async Task<HttpResponseMessage> SendAsync(HttpRequestMessage req, string path, CancellationToken ct)
    {
        var resp = await _http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        if (!resp.IsSuccessStatusCode)
        {
            var code = (int)resp.StatusCode;
            resp.Dispose();
            throw new JellyfinException(code, path, _emby);
        }
        return resp;
    }

    private async Task<JsonDocument> GetJsonAsync(string path, string? token, CancellationToken ct)
    {
        using var resp = await SendAsync(Request(HttpMethod.Get, path, token), path, ct).ConfigureAwait(false);
        await using var s = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        return await JsonDocument.ParseAsync(s, cancellationToken: ct).ConfigureAwait(false);
    }

    private static string Q(string s) => Uri.EscapeDataString(s);

    // ---- sign in ------------------------------------------------------------------------------------------------

    /// <summary>
    /// Asks the server who it is. Follows redirects ("nas:8096" may land on https, and a redirected sign-in POST turns into
    /// a GET), so the address that answered is the one kept. Throws when nothing there answers like Jellyfin or Emby.
    /// </summary>
    public async Task<(string Base, string ServerName)> ResolveAsync(CancellationToken ct = default)
    {
        const string path = "/System/Info/Public";
        using var resp = await SendAsync(Request(HttpMethod.Get, path, null), path, ct).ConfigureAwait(false);
        using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false));
        var landed = resp.RequestMessage?.RequestUri?.ToString() ?? _base + path;
        var at = landed.IndexOf(path, StringComparison.OrdinalIgnoreCase);
        if (at > 0) _base = landed[..at];
        return (_base, doc.RootElement.Str("ServerName") ?? (_emby ? "Emby" : "Jellyfin"));
    }

    public async Task<JellyfinSession> SignInAsync(string user, string password, CancellationToken ct = default)
    {
        const string path = "/Users/AuthenticateByName";
        using var req = Request(HttpMethod.Post, path, null);
        req.Content = new StringContent(JsonSerializer.Serialize(new Dictionary<string, string> { ["Username"] = user, ["Pw"] = password }), Encoding.UTF8, "application/json");
        using var resp = await SendAsync(req, path, ct).ConfigureAwait(false);
        using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false));
        var token = doc.RootElement.Str("AccessToken");
        var id = doc.RootElement.TryGetProperty("User", out var u) ? u.Str("Id") : null;
        if (token == null || id == null) throw new JellyfinException(401, path, _emby);
        return new JellyfinSession(token, id);
    }

    // ---- libraries ----------------------------------------------------------------------------------------------

    /// <summary>The movie and show libraries (music, photos and the rest are left out).</summary>
    public async Task<List<JellyfinLibrary>> LibrariesAsync(JellyfinSession s, CancellationToken ct = default)
    {
        using var doc = await GetJsonAsync($"/Users/{s.UserId}/Views", s.Token, ct).ConfigureAwait(false);
        var list = new List<JellyfinLibrary>();
        foreach (var v in Items(doc))
        {
            var id = v.Str("Id");
            var kind = v.Str("CollectionType") switch { "movies" => (Kind?)Kind.Movie, "tvshows" => Kind.Series, _ => null };
            if (id != null && kind != null) list.Add(new JellyfinLibrary(id, v.Str("Name") ?? id, kind.Value));
        }
        return list;
    }

    private static IEnumerable<JsonElement> Items(JsonDocument doc) =>
        doc.RootElement.ValueKind == JsonValueKind.Object && doc.RootElement.TryGetProperty("Items", out var a) && a.ValueKind == JsonValueKind.Array
            ? a.EnumerateArray() : Enumerable.Empty<JsonElement>();

    /// <summary>One page at a time, so a big library is saved as it arrives and never held whole.</summary>
    private async IAsyncEnumerable<List<JsonElement>> PagesAsync(JellyfinSession s, string libraryId, string type, [EnumeratorCancellation] CancellationToken ct)
    {
        var start = 0;
        while (true)
        {
            var path = $"/Users/{s.UserId}/Items?ParentId={Q(libraryId)}&IncludeItemTypes={type}&Recursive=true&CollapseBoxSetItems=false&Fields=DateCreated&SortBy=SortName" +
                       $"&EnableUserData=false&EnableImageTypes=Primary&ImageTypeLimit=1&StartIndex={start}&Limit={PageSize}";
            using var doc = await GetJsonAsync(path, s.Token, ct).ConfigureAwait(false);
            var rows = Items(doc).Select(e => e.Clone()).ToList(); // outlive the document
            if (rows.Count == 0) yield break;
            yield return rows;
            start += rows.Count; // by the items returned: a server may send fewer than asked
            var total = doc.RootElement.Long("TotalRecordCount");
            if (total != null && start >= total) yield break;
        }
    }

    public async IAsyncEnumerable<List<Movie>> MoviesAsync(JellyfinSession s, string libraryId, [EnumeratorCancellation] CancellationToken ct = default)
    {
        await foreach (var rows in PagesAsync(s, libraryId, "Movie", ct).ConfigureAwait(false))
            yield return rows.Select(e => MovieFrom(e, libraryId)).Where(m => m != null).Select(m => m!).ToList();
    }

    public async IAsyncEnumerable<List<Series>> SeriesAsync(JellyfinSession s, string libraryId, [EnumeratorCancellation] CancellationToken ct = default)
    {
        await foreach (var rows in PagesAsync(s, libraryId, "Series", ct).ConfigureAwait(false))
            yield return rows.Select(e => SeriesFrom(e, libraryId)).Where(m => m != null).Select(m => m!).ToList();
    }

    private string? Image(JsonElement e, string id, int width) =>
        e.TryGetProperty("ImageTags", out var tags) && tags.ValueKind == JsonValueKind.Object && tags.TryGetProperty("Primary", out _)
            ? $"{_base}/Items/{Q(id)}/Images/Primary?maxWidth={width}" : null;

    private string? Backdrop(JsonElement e, string id) =>
        e.TryGetProperty("BackdropImageTags", out var b) && b.ValueKind == JsonValueKind.Array && b.GetArrayLength() > 0
            ? $"{_base}/Items/{Q(id)}/Images/Backdrop?maxWidth=1280" : null;

    private static long AddedMs(JsonElement e) =>
        DateTimeOffset.TryParse(e.Str("DateCreated"), System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AssumeUniversal, out var d) ? d.ToUnixTimeMilliseconds() : 0;

    private static int? Secs(JsonElement e) => e.Long("RunTimeTicks") is long t and > 0 ? (int)(t / (TicksPerMs * 1000)) : null;

    private Movie? MovieFrom(JsonElement e, string libraryId)
    {
        var id = e.Str("Id");
        if (id == null) return null;
        return new Movie
        {
            RemoteId = id, Name = e.Str("Name") ?? id, Poster = Image(e, id, 300), Year = e.Int("ProductionYear"), Rating = e.Double("CommunityRating"),
            StreamUrl = StreamUrl(_base, id), AddedAt = AddedMs(e), DurationSecs = Secs(e), CategoryRemoteId = libraryId,
        };
    }

    private Series? SeriesFrom(JsonElement e, string libraryId)
    {
        var id = e.Str("Id");
        if (id == null) return null;
        return new Series { RemoteId = id, Name = e.Str("Name") ?? id, Poster = Image(e, id, 300), Year = e.Int("ProductionYear"), Rating = e.Double("CommunityRating"), AddedAt = AddedMs(e), CategoryRemoteId = libraryId };
    }

    private static string? Joined(JsonElement e, string prop) =>
        e.TryGetProperty(prop, out var a) && a.ValueKind == JsonValueKind.Array
            ? string.Join(", ", a.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.String).Select(x => x.GetString())).NullIfEmpty() : null;

    private static string? People(JsonElement e, string type, int max) =>
        e.TryGetProperty("People", out var a) && a.ValueKind == JsonValueKind.Array
            ? string.Join(", ", a.EnumerateArray().Where(p => p.Str("Type") == type).Select(p => p.Str("Name")).Where(n => n != null).Take(max)).NullIfEmpty() : null;

    // ---- detail pages -------------------------------------------------------------------------------------------

    public async Task<Movie> MovieDetailAsync(JellyfinSession s, Movie movie, CancellationToken ct = default)
    {
        using var doc = await GetJsonAsync($"/Users/{s.UserId}/Items/{Q(movie.RemoteId)}", s.Token, ct).ConfigureAwait(false);
        var m = doc.RootElement;
        movie.Plot = m.Str("Overview").NullIfEmpty();
        movie.Genre = Joined(m, "Genres");
        movie.Director = People(m, "Director", 3);
        movie.Cast = People(m, "Actor", 6);
        movie.Backdrop = Backdrop(m, movie.RemoteId);
        movie.DurationSecs ??= Secs(m);
        return movie;
    }

    public async Task<(Series Series, List<Episode> Episodes)> SeriesDetailAsync(JellyfinSession s, Series series, CancellationToken ct = default)
    {
        using (var doc = await GetJsonAsync($"/Users/{s.UserId}/Items/{Q(series.RemoteId)}", s.Token, ct).ConfigureAwait(false))
        {
            series.Plot ??= doc.RootElement.Str("Overview").NullIfEmpty();
            series.Genre ??= Joined(doc.RootElement, "Genres");
            series.Backdrop ??= Backdrop(doc.RootElement, series.RemoteId);
        }
        var eps = new List<Episode>();
        using (var doc = await GetJsonAsync($"/Shows/{Q(series.RemoteId)}/Episodes?UserId={s.UserId}&Fields=Overview", s.Token, ct).ConfigureAwait(false))
            foreach (var e in Items(doc))
            {
                var id = e.Str("Id");
                if (id == null || e.Str("LocationType") == "Virtual") continue; // listed as missing: no file
                var number = e.Int("IndexNumber") ?? 0;
                eps.Add(new Episode
                {
                    RemoteId = id, Season = e.Int("ParentIndexNumber") ?? 0, Number = number, Title = e.Str("Name") ?? $"Episode {number}",
                    Plot = e.Str("Overview").NullIfEmpty(), Thumb = Image(e, id, 400), DurationSecs = Secs(e), StreamUrl = StreamUrl(_base, id),
                });
            }
        eps.Sort((a, b) => a.Season != b.Season ? a.Season.CompareTo(b.Season) : a.Number.CompareTo(b.Number));
        return (series, eps);
    }

    /// <summary>As Jellyfin's own apps do: a trailer file on the server if there is one, else the first web link it knows.</summary>
    public async Task<Trailer?> TrailerAsync(JellyfinSession s, string itemId, CancellationToken ct = default)
    {
        using var doc = await GetJsonAsync($"/Users/{s.UserId}/Items/{Q(itemId)}", s.Token, ct).ConfigureAwait(false);
        var item = doc.RootElement;
        if (item.Long("LocalTrailerCount") > 0)
        {
            using var files = await GetJsonAsync($"/Users/{s.UserId}/Items/{Q(itemId)}/LocalTrailers", s.Token, ct).ConfigureAwait(false);
            if (files.RootElement.ValueKind == JsonValueKind.Array)
                foreach (var file in files.RootElement.EnumerateArray())
                    if (file.Str("Id") is { } id) return new Trailer(StreamUrl(_base, id), IsFile: true);
        }
        if (item.TryGetProperty("RemoteTrailers", out var links) && links.ValueKind == JsonValueKind.Array)
            foreach (var link in links.EnumerateArray())
                if (Trailers.Web(link.Str("Url")) is { } url) return new Trailer(url, IsFile: false);
        return null;
    }

    // ---- what you were watching ---------------------------------------------------------------------------------

    public async Task<List<JellyfinResume>> ResumePointsAsync(JellyfinSession s, CancellationToken ct = default)
    {
        using var doc = await GetJsonAsync($"/Users/{s.UserId}/Items/Resume?IncludeItemTypes=Movie,Episode&Recursive=true&Fields=RunTimeTicks&EnableImages=false", s.Token, ct).ConfigureAwait(false);
        var list = new List<JellyfinResume>();
        foreach (var i in Items(doc))
        {
            var id = i.Str("Id");
            if (id == null || !i.TryGetProperty("UserData", out var ud)) continue;
            var pos = (ud.Long("PlaybackPositionTicks") ?? 0) / TicksPerMs;
            if (pos <= 0) continue;
            var dur = (i.Long("RunTimeTicks") ?? 0) / TicksPerMs;
            var at = DateTimeOffset.TryParse(ud.Str("LastPlayedDate"), System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AssumeUniversal, out var d) ? d.ToUnixTimeMilliseconds() : 0;
            switch (i.Str("Type"))
            {
                case "Movie": list.Add(new JellyfinResume(Kind.Movie, id, "", pos, dur, at)); break;
                case "Episode" when i.Str("SeriesId") is { } seriesId: list.Add(new JellyfinResume(Kind.Series, seriesId, id, pos, dur, at)); break;
            }
        }
        return list;
    }

    /// <summary>Watched, unwatched, or a position saved the way a Jellyfin app does when you stop.</summary>
    public async Task ReportProgressAsync(JellyfinSession s, string itemId, long positionMs, bool watched, CancellationToken ct = default)
    {
        HttpRequestMessage req;
        string path;
        if (watched) { path = $"/Users/{s.UserId}/PlayedItems/{Q(itemId)}"; req = Request(HttpMethod.Post, path, s.Token); }
        else if (positionMs > 0)
        {
            path = "/Sessions/Playing/Stopped";
            req = Request(HttpMethod.Post, path, s.Token);
            req.Content = new StringContent(JsonSerializer.Serialize(new { ItemId = itemId, PositionTicks = positionMs * TicksPerMs }), Encoding.UTF8, "application/json");
        }
        else { path = $"/Users/{s.UserId}/PlayedItems/{Q(itemId)}"; req = Request(HttpMethod.Delete, path, s.Token); }
        using (req) using (await SendAsync(req, path, ct).ConfigureAwait(false)) { }
    }
}

internal static class JellyfinText
{
    public static string? NullIfEmpty(this string? s) => string.IsNullOrWhiteSpace(s) ? null : s;
}
