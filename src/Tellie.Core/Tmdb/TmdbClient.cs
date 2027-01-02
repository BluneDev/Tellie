using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Tellie.Core.Vod;

namespace Tellie.Core.Tmdb;

/// <summary>A film or series as TMDB lists it.</summary>
public sealed record TmdbEntry(int Id, string Title, string OriginalTitle, int? Year, double Rating, int Votes, IReadOnlyList<int> Genres);

public sealed class TmdbException : Exception
{
    public TmdbException(string message, bool badKey = false) : base(message) { BadKey = badKey; }
    public bool BadKey { get; }
}

/// <summary>What Tellie asks TMDB (with the user's own key): search, this week's trending films and series, and who is in a film.</summary>
public sealed class TmdbClient
{
    private const string Base = "https://api.themoviedb.org/3/";
    private const string Photos = "https://image.tmdb.org/t/p/w185";
    private readonly HttpClient _http;
    private readonly string _key;
    public TmdbClient(HttpClient http, string key) { _http = http; _key = key.Trim(); }

    public async Task<List<TmdbEntry>> SearchAsync(bool series, string title, CancellationToken ct = default) =>
        Parse(await GetAsync($"search/{(series ? "tv" : "movie")}?include_adult=false&query={Uri.EscapeDataString(title)}", ct));

    /// <summary>Who is in a film, first billed first.</summary>
    public async Task<List<CastMember>> CreditsAsync(int movieId, CancellationToken ct = default) =>
        ParseCredits(await GetAsync($"movie/{movieId}/credits?language=en-US", ct));

    /// <summary>The trailer of a film or series, as a YouTube address.</summary>
    public async Task<string?> TrailerAsync(bool series, int id, CancellationToken ct = default) =>
        ParseVideos(await GetAsync($"{(series ? "tv" : "movie")}/{id}/videos?language=en-US", ct));

    /// <summary>A trailer before a teaser, TMDB's official ones first, then the newest; null when there is neither.</summary>
    public static string? ParseVideos(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("results", out var results) || results.ValueKind != JsonValueKind.Array) return null;
            string Text(JsonElement e, string key) => e.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()! : "";
            return results.EnumerateArray()
                .Where(v => Text(v, "site") == "YouTube" && Text(v, "type") is "Trailer" or "Teaser")
                .OrderByDescending(v => Text(v, "type") == "Trailer")
                .ThenByDescending(v => v.TryGetProperty("official", out var o) && o.ValueKind == JsonValueKind.True)
                .ThenByDescending(v => Text(v, "published_at"), StringComparer.Ordinal)
                .Select(v => Trailers.YouTube(Text(v, "key")))
                .FirstOrDefault(u => u != null);
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException) { throw new TmdbException("TMDB sent something that could not be read."); }
    }

    public static List<CastMember> ParseCredits(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("cast", out var cast) || cast.ValueKind != JsonValueKind.Array) return new();
            string? Text(JsonElement e, string key) => e.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(v.GetString()) ? v.GetString() : null;
            return cast.EnumerateArray()
                .OrderBy(p => p.TryGetProperty("order", out var o) && o.ValueKind == JsonValueKind.Number ? o.GetInt32() : int.MaxValue)
                .Select(p => Text(p, "name") is { } name ? new CastMember(name, Text(p, "character"), Text(p, "profile_path") is { } path ? Photos + path : null) : null)
                .OfType<CastMember>().Take(12).ToList();
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or FormatException) { throw new TmdbException("TMDB sent something that could not be read."); }
    }

    public async Task<List<TmdbEntry>> TrendingAsync(bool series, CancellationToken ct = default)
    {
        var all = new List<TmdbEntry>();
        for (var page = 1; page <= 3; page++) all.AddRange(Parse(await GetAsync($"trending/{(series ? "tv" : "movie")}/week?page={page}", ct)));
        return all;
    }

    private async Task<string> GetAsync(string path, CancellationToken ct)
    {
        // A short key goes in the address; the long "read access token" goes in a header.
        var token = _key.Length > 40;
        using var request = new HttpRequestMessage(HttpMethod.Get, Base + path + (token ? "" : "&api_key=" + Uri.EscapeDataString(_key)));
        if (token) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _key);
        using var response = await _http.SendAsync(request, ct);
        if (response.StatusCode == HttpStatusCode.Unauthorized) throw new TmdbException("TMDB did not accept the key.", badKey: true);
        if (!response.IsSuccessStatusCode) throw new TmdbException($"TMDB answered {(int)response.StatusCode}.");
        return await response.Content.ReadAsStringAsync(ct);
    }

    public static List<TmdbEntry> Parse(string json)
    {
        var list = new List<TmdbEntry>();
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("results", out var results) || results.ValueKind != JsonValueKind.Array) return list;
            foreach (var r in results.EnumerateArray())
            {
                string Text(string a, string b) => r.TryGetProperty(a, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()! : r.TryGetProperty(b, out var w) && w.ValueKind == JsonValueKind.String ? w.GetString()! : "";
                var date = Text("release_date", "first_air_date");
                list.Add(new TmdbEntry(
                    r.GetProperty("id").GetInt32(), Text("title", "name"), Text("original_title", "original_name"),
                    date.Length >= 4 && int.TryParse(date.AsSpan(0, 4), out var y) ? y : null,
                    r.TryGetProperty("vote_average", out var va) && va.ValueKind == JsonValueKind.Number ? va.GetDouble() : 0,
                    r.TryGetProperty("vote_count", out var vc) && vc.ValueKind == JsonValueKind.Number ? vc.GetInt32() : 0,
                    r.TryGetProperty("genre_ids", out var g) && g.ValueKind == JsonValueKind.Array ? g.EnumerateArray().Select(x => x.GetInt32()).ToList() : []));
            }
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or KeyNotFoundException or FormatException) { throw new TmdbException("TMDB sent something that could not be read."); }
        return list;
    }

    /// <summary>The entry that is this title, or null: a wrong score is worse than none. The year may be one out.</summary>
    public static TmdbEntry? Best(IEnumerable<TmdbEntry> found, string title, int? year)
    {
        var key = TmdbTitle.Key(title);
        if (key.Length == 0) return null;
        var same = found.Where(e => TmdbTitle.Key(e.Title) == key || TmdbTitle.Key(e.OriginalTitle) == key).ToList();
        if (year is not { } y) return same.FirstOrDefault();
        return same.FirstOrDefault(e => e.Year == y) ?? same.FirstOrDefault(e => e.Year is { } other && Math.Abs(other - y) <= 1);
    }
}

public static class TmdbGenres
{
    public static readonly IReadOnlyList<(int Id, string Name)> Films =
    [
        (28, "Action"), (12, "Adventure"), (16, "Animation"), (35, "Comedy"), (80, "Crime"), (99, "Documentary"), (18, "Drama"), (10751, "Family"),
        (14, "Fantasy"), (36, "History"), (27, "Horror"), (10402, "Music"), (9648, "Mystery"), (10749, "Romance"), (878, "Science Fiction"),
        (53, "Thriller"), (10752, "War"), (37, "Western"),
    ];

    public static readonly IReadOnlyList<(int Id, string Name)> Series =
    [
        (10759, "Action & Adventure"), (16, "Animation"), (35, "Comedy"), (80, "Crime"), (99, "Documentary"), (18, "Drama"), (10751, "Family"),
        (10762, "Kids"), (9648, "Mystery"), (10764, "Reality"), (10765, "Sci-Fi & Fantasy"), (10766, "Soap"), (10767, "Talk"), (10768, "War & Politics"), (37, "Western"),
    ];
}
