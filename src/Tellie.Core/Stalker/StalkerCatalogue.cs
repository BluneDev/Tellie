using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Tellie.Core.Models;
using static Tellie.Core.Stalker.StalkerClient;

namespace Tellie.Core.Stalker;

public sealed record StalkerVod(List<Category> MovieCategories, List<Movie> Movies, List<Category> SeriesCategories, List<Series> Series);

/// <summary>A Stalker portal as live channels, movies and series (one instance per sync).</summary>
public sealed class StalkerCatalogue(StalkerClient client, long providerId)
{
    /// <summary>Told what is being loaded and how far it has got, e.g. "Loading movies... 3,200 titles (category 4 of 31)".</summary>
    public Action<string>? Progress { get; set; }

    /// <summary>At most this many empty genres are asked for channels left out of get_all_channels.</summary>
    private const int LeftOutGenreLimit = 40;

    private string? Logo(string? s) =>
        s == null ? null
        : s.StartsWith("http", StringComparison.OrdinalIgnoreCase) ? s
        : s.StartsWith('/') && Uri.TryCreate(client.Base + s, UriKind.Absolute, out var u) ? u.ToString() : null;

    private static List<Category> Categories(JsonElement js, Kind kind, string prefix = "") =>
        Rows(js).Select(c => (Id: Field(c, "id"), Title: Field(c, "title")))
            .Where(c => c.Id != null && c.Id != "*")
            .Select((c, i) => new Category { Kind = kind, RemoteId = prefix + c.Id, Name = c.Title ?? c.Id!, SortOrder = i }).ToList();

    // ---- live ---------------------------------------------------------------------------------------------------

    public async Task<List<Category>> LiveCategoriesAsync(CancellationToken ct = default) =>
        Categories(await client.CallAsync(ct, ("type", "itv"), ("action", "get_genres")).ConfigureAwait(false), Kind.Live);

    public async Task<List<Channel>> LiveChannelsAsync(IReadOnlyList<Category> genres, CancellationToken ct = default)
    {
        var all = new List<StalkerChannelRow>();
        try { all = await client.AllChannelsAsync(ct).ConfigureAwait(false); } catch (HttpRequestException) { }
        var rows = all.Count == 0 ? await PerGenreAsync(genres.Select(g => g.RemoteId), ct).ConfigureAwait(false)
                                  : all.Concat(await LeftOutAsync(all, genres.Select(g => g.RemoteId).ToList(), ct).ConfigureAwait(false)).ToList();
        var seen = new HashSet<string>();
        var channels = new List<Channel>();
        foreach (var r in rows)
        {
            if (r.Id == null || r.Cmd == null || !seen.Add(r.Id)) continue;
            channels.Add(new Channel
            {
                RemoteId = r.Id, CategoryRemoteId = r.Genre, Name = r.Name ?? r.Id, Logo = Logo(r.Logo),
                Number = int.TryParse(r.Number, out var n) ? n : null, TvgId = r.XmltvId, StreamUrl = new StalkerLink(providerId, "itv", r.Cmd).ToString(),
            });
        }
        return channels;
    }

    private async Task<List<StalkerChannelRow>> PerGenreAsync(IEnumerable<string> genres, CancellationToken ct)
    {
        var rows = new List<StalkerChannelRow>();
        foreach (var g in genres)
            foreach (var r in await client.PagedAsync(ct, ("type", "itv"), ("genre", g)).ConfigureAwait(false))
                rows.Add(new StalkerChannelRow { Id = Field(r, "id"), Name = Field(r, "name"), Cmd = Field(r, "cmd"), Genre = Field(r, "tv_genre_id") ?? g, Logo = Field(r, "logo"), Number = Field(r, "number"), XmltvId = Field(r, "xmltv_id") });
        return rows;
    }

    /// <summary>Some portals leave censored genres out of get_all_channels and give them only per genre; each empty genre is asked once.</summary>
    private async Task<List<StalkerChannelRow>> LeftOutAsync(List<StalkerChannelRow> all, List<string> genres, CancellationToken ct)
    {
        var have = all.Select(r => r.Genre).Where(g => g != null).ToHashSet();
        var empty = genres.Where(g => !have.Contains(g)).Take(LeftOutGenreLimit).ToList();
        var got = new List<StalkerChannelRow>();
        foreach (var g in empty)
        {
            try { got.AddRange(await PerGenreAsync(new[] { g }, ct).ConfigureAwait(false)); }
            catch (Exception e) when (e is HttpRequestException or StalkerException) { }
        }
        return got;
    }

    // ---- movies and series --------------------------------------------------------------------------------------

    /// <summary>Movies and the old-style series (is_series=1) come from the same pages.</summary>
    public async Task<StalkerVod> VodAsync(CancellationToken ct = default)
    {
        var cats = Categories(await client.CallAsync(ct, ("type", "vod"), ("action", "get_categories")).ConfigureAwait(false), Kind.Movie);
        var movies = new List<Movie>();
        var series = new List<Series>();
        var seriesCats = new Dictionary<string, Category>();
        var done = 0; var seen = 0;
        client.RowsRead = n => { var total = Interlocked.Add(ref seen, n); Progress?.Invoke($"Loading movies... {total:N0} titles (category {Volatile.Read(ref done)} of {cats.Count})"); };
        foreach (var c in cats)
        {
            Interlocked.Increment(ref done);
            foreach (var r in await client.PagedAsync(ct, ("type", "vod"), ("category", c.RemoteId), ("sortby", "added")).ConfigureAwait(false))
            {
                var id = Field(r, "id");
                if (id == null) continue;
                var name = Field(r, "name") ?? Field(r, "o_name") ?? id;
                if (Field(r, "is_series") == "1")
                {
                    series.Add(new Series
                    {
                        RemoteId = "vod:" + id, CategoryRemoteId = "vod:" + c.RemoteId, Name = name, Poster = Logo(Field(r, "screenshot_uri")),
                        Year = Year(Field(r, "year")), Rating = Rating(r), AddedAt = AddedMs(Field(r, "added")) ?? 0,
                    });
                    seriesCats["vod:" + c.RemoteId] = new Category { Kind = Kind.Series, RemoteId = "vod:" + c.RemoteId, Name = c.Name };
                }
                else if (Field(r, "cmd") is { } cmd)
                    movies.Add(new Movie
                    {
                        RemoteId = id, CategoryRemoteId = c.RemoteId, Name = name, Poster = Logo(Field(r, "screenshot_uri")), Year = Year(Field(r, "year")),
                        Rating = Rating(r), StreamUrl = new StalkerLink(providerId, "vod", cmd).ToString(), AddedAt = AddedMs(Field(r, "added")) ?? 0,
                    });
            }
        }
        client.RowsRead = null;
        return new StalkerVod(cats, movies, seriesCats.Values.ToList(), series);
    }

    /// <summary>Older portals have no series module: then only the ones inside the video list.</summary>
    public async Task<(List<Category> Categories, List<Series> Series)> SeriesModuleAsync(CancellationToken ct = default)
    {
        try
        {
            var cats = Categories(await client.CallAsync(ct, ("type", "series"), ("action", "get_categories")).ConfigureAwait(false), Kind.Series);
            var list = new List<Series>();
            var done = 0; var seen = 0;
            client.RowsRead = n => { var total = Interlocked.Add(ref seen, n); Progress?.Invoke($"Loading series... {total:N0} titles (category {Volatile.Read(ref done)} of {cats.Count})"); };
            foreach (var c in cats)
            {
                Interlocked.Increment(ref done);
                foreach (var r in await client.PagedAsync(ct, ("type", "series"), ("category", c.RemoteId)).ConfigureAwait(false))
                    if (Field(r, "id") is { } id)
                        list.Add(new Series { RemoteId = id, CategoryRemoteId = c.RemoteId, Name = Field(r, "name") ?? id, Poster = Logo(Field(r, "screenshot_uri")), Year = Year(Field(r, "year")), Rating = Rating(r) });
            }
            return (cats, list);
        }
        catch (StalkerException) { throw; }
        catch (Exception e) when (e is HttpRequestException or JsonException) { return (new(), new()); }
    }

    public async Task<(Series Series, List<Episode> Episodes)> SeriesDetailAsync(Series series, CancellationToken ct = default)
    {
        var module = series.RemoteId.StartsWith("vod:", StringComparison.Ordinal) ? "vod" : "series";
        var movieId = series.RemoteId.StartsWith("vod:", StringComparison.Ordinal) ? series.RemoteId[4..] : series.RemoteId;
        var seasons = await client.PagedAsync(ct, ("type", module), ("movie_id", movieId), ("season_id", "0"), ("episode_id", "0")).ConfigureAwait(false);
        var episodes = new List<Episode>();
        for (var i = 0; i < seasons.Count; i++)
        {
            var s = seasons[i];
            var seasonNo = IntField(s, "season_number") ?? (Field(s, "name") is { } nm && Regex.Match(nm, @"\d+") is { Success: true } m && int.TryParse(m.Value, out var k) ? k : i + 1);
            var numbers = s.TryGetProperty("series", out var arr) && arr.ValueKind == JsonValueKind.Array
                ? arr.EnumerateArray().Select(x => int.TryParse(x.ValueKind == JsonValueKind.Number ? x.GetRawText() : x.GetString(), out var n) ? (int?)n : null).Where(n => n != null).Select(n => n!.Value).ToList()
                : new List<int>();
            var seasonCmd = Field(s, "cmd");
            if (numbers.Count > 0 && seasonCmd != null)
            {
                // Old style: the season's cmd plus series=<episode>.
                foreach (var n in numbers)
                    episodes.Add(new Episode { RemoteId = $"{Field(s, "id")}:{n}", Season = seasonNo, Number = n, Title = $"Episode {n}", StreamUrl = new StalkerLink(providerId, "vod", seasonCmd, n).ToString() });
                continue;
            }
            if (Field(s, "id") is not { } seasonId) continue;
            var rows = await client.PagedAsync(ct, ("type", module), ("movie_id", movieId), ("season_id", seasonId), ("episode_id", "0")).ConfigureAwait(false);
            for (var j = 0; j < rows.Count; j++)
            {
                if (Field(rows[j], "cmd") is not { } cmd) continue;
                var n = IntField(rows[j], "series_number") ?? j + 1;
                episodes.Add(new Episode
                {
                    RemoteId = Field(rows[j], "id") ?? $"{seasonId}:{n}", Season = seasonNo, Number = n, Title = Field(rows[j], "name") ?? $"Episode {n}",
                    Plot = Field(rows[j], "description"), Thumb = Logo(Field(rows[j], "screenshot_uri")), StreamUrl = new StalkerLink(providerId, "vod", cmd).ToString(),
                });
            }
        }
        episodes = episodes.GroupBy(e => e.RemoteId).Select(g => g.First()).OrderBy(e => e.Season).ThenBy(e => e.Number).ToList();
        if (seasons.Count > 0)
        {
            series.Plot ??= Field(seasons[0], "description");
            series.Genre ??= Field(seasons[0], "genres_str");
        }
        return (series, episodes);
    }

    // ---- small readers ------------------------------------------------------------------------------------------

    private static int? Year(string? s) => s is { Length: >= 4 } && int.TryParse(s.AsSpan(0, 4), out var y) && y is > 1880 and < 2200 ? y : null;

    private static double? Rating(JsonElement r) => double.TryParse(Field(r, "rating_imdb"), NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : null;

    /// <summary>"2024-05-01 18:30:00" (portal time, taken as UTC: only the order matters); null when absent or odd.</summary>
    public static long? AddedMs(string? s) =>
        s != null && DateTime.TryParse(s.Trim(), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var d)
            ? new DateTimeOffset(d, TimeSpan.Zero).ToUnixTimeMilliseconds() : null;
}
