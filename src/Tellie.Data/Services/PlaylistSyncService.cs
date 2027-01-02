using Tellie.Core.Channels;
using Tellie.Core.Jellyfin;
using Tellie.Core.Models;
using Tellie.Core.Parsing;
using Tellie.Core.Security;
using Tellie.Core.Settings;
using Tellie.Core.Dispatcharr;
using Tellie.Core.Stalker;
using Tellie.Core.Xtream;
using Tellie.Core.Vod;
using Microsoft.Extensions.Logging;

namespace Tellie.Data.Services;

public sealed record SyncResult(int Channels, int Movies, int Series, int Categories);

/// <summary>Loads a playlist (Xtream or M3U) into the database, keeping every user edit.</summary>
public sealed class PlaylistSyncService
{
    private readonly HttpClient _http;
    private readonly ProviderRepository _providers;
    private readonly CatalogueRepository _cat;
    private readonly SearchRepository _search;
    private readonly EpgService _epg;
    private readonly SettingsStore _settings;
    private readonly ILogger<PlaylistSyncService>? _log;

    public PlaylistSyncService(HttpClient http, ProviderRepository providers, CatalogueRepository cat, SearchRepository search, EpgService epg, SettingsStore settings, ILogger<PlaylistSyncService>? log = null)
    { _http = http; _providers = providers; _cat = cat; _search = search; _epg = epg; _settings = settings; _log = log; }

    private readonly HashSet<long> _filled = new();

    /// <summary>Takes one kind of content (channels, films or series) out of a playlist, as when it is switched off for it.</summary>
    public async Task DropKindAsync(long providerId, Kind kind)
    {
        await _cat.ClearKindAsync(providerId, kind);
        await _search.RebuildAsync(providerId);
    }

    /// <summary>
    /// A Stalker portal is loaded as categories and the first page of each, so it is ready in seconds. Opening a category calls this to fetch the rest of it
    /// (once a session). False when there was nothing to add or it is not a Stalker category; throws if the portal did not answer (and may then be tried again).
    /// </summary>
    public async Task<bool> FillCategoryAsync(Category category, IProgress<string>? progress = null, CancellationToken ct = default)
    {
        lock (_filled) if (!_filled.Add(category.Id)) return false;
        try
        {
            var p = await _providers.GetAsync(category.ProviderId, ct);
            if (p is not { Type: ProviderType.Stalker } || (category.Kind != Kind.Movie && category.Kind != Kind.Series)) return false;
            var catalogue = new StalkerCatalogue(new StalkerClient(_http, p.Url, StalkerLogin.From(p.Username, p.Password), p.UserAgent), p.Id) { Progress = progress == null ? null : progress.Report };
            var movies = new List<Movie>(); var series = new List<Series>(); var cats = new List<Category>();
            if (category.Kind == Kind.Movie)
            {
                var v = await catalogue.CompleteVodCategoryAsync(category, ct);
                movies = v.Movies; series = v.Series; cats = v.SeriesCategories;
            }
            else if (category.RemoteId.StartsWith("vod:", StringComparison.Ordinal))
                series = (await catalogue.CompleteVodCategoryAsync(new Category { Kind = Kind.Movie, RemoteId = category.RemoteId[4..], Name = category.Name }, ct)).Series;
            else series = await catalogue.CompleteSeriesCategoryAsync(category, ct);
            if (movies.Count + series.Count == 0) return false;
            CleanTitles(p.NameStrip, movies, series);
            await _cat.AddVodAsync(p.Id, cats, movies, series, ct);
            return true;
        }
        catch { lock (_filled) _filled.Remove(category.Id); throw; }
    }

    private sealed class Run
    {
        public readonly CancellationTokenSource Cts;
        public readonly TaskCompletionSource Done = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Run(CancellationToken outer) => Cts = CancellationTokenSource.CreateLinkedTokenSource(outer);
    }
    private readonly object _runsLock = new();
    private readonly Dictionary<long, List<Run>> _runs = new();

    /// <summary>Loads a playlist. A removal can stop it part-way through with <see cref="CancelAsync"/>.</summary>
    public async Task<SyncResult> SyncAsync(long providerId, IProgress<string>? progress = null, CancellationToken ct = default)
    {
        var run = new Run(ct);
        lock (_runsLock) { if (!_runs.TryGetValue(providerId, out var list)) _runs[providerId] = list = new(); list.Add(run); }
        try { return await SyncCoreAsync(providerId, progress, run.Cts.Token); }
        finally
        {
            lock (_runsLock) { if (_runs.TryGetValue(providerId, out var list) && list.Remove(run) && list.Count == 0) _runs.Remove(providerId); }
            run.Cts.Dispose();
            run.Done.TrySetResult();
        }
    }

    /// <summary>Stops every update of this playlist now running and waits until each has let go of the database. Call before deleting it.</summary>
    public async Task CancelAsync(long providerId)
    {
        List<Run> running;
        lock (_runsLock) running = _runs.TryGetValue(providerId, out var list) ? list.ToList() : new();
        foreach (var r in running) { try { r.Cts.Cancel(); } catch (ObjectDisposedException) { /* already finished */ } }
        foreach (var r in running) await r.Done.Task;
    }

    private async Task<SyncResult> SyncCoreAsync(long providerId, IProgress<string>? progress, CancellationToken ct)
    {
        var p = await _providers.GetAsync(providerId, ct) ?? throw new InvalidOperationException("Playlist not found.");
        var s = _settings.Current;
        var data = new CatalogueData();
        var guideUrls = new List<string>();

        if (p.Type == ProviderType.Xtream)
        {
            if (string.IsNullOrEmpty(p.Username) || string.IsNullOrEmpty(p.Password)) throw new InvalidOperationException("This playlist needs its username and password.");
            var x = new XtreamClient(_http, p.Url, p.Username!, p.Password!, p.StreamFormat);
            progress?.Report("Logging in…");
            var auth = await x.AuthenticateAsync(ct);
            if (!auth.Active) throw new XtreamAuthException($"The account is {auth.Status ?? "inactive"}.");
            await _providers.SetMaxConnectionsAsync(p.Id, auth.MaxConnections > 0 ? auth.MaxConnections : null);
            if (p.Loads(Kind.Live))
            {
                progress?.Report("Loading channels…");
                data.Kinds.Add(Kind.Live);
                data.Categories.AddRange(await x.GetCategoriesAsync(Kind.Live, ct));
                data.Channels.AddRange(await x.GetLiveStreamsAsync(ct));
            }
            if (p.Loads(Kind.Movie))
            {
                progress?.Report("Loading movies…");
                data.Kinds.Add(Kind.Movie);
                data.Categories.AddRange(await x.GetCategoriesAsync(Kind.Movie, ct));
                data.Movies.AddRange(await x.GetVodStreamsAsync(ct));
            }
            if (p.Loads(Kind.Series))
            {
                progress?.Report("Loading series…");
                data.Kinds.Add(Kind.Series);
                data.Categories.AddRange(await x.GetCategoriesAsync(Kind.Series, ct));
                data.Series.AddRange(await x.GetSeriesAsync(ct));
            }
            // Stored with login tokens: the guide address is resolved with the stored login when it is fetched.
            guideUrls.Add($"{XtreamClient.NormaliseBase(p.Url)}/xmltv.php?username={UrlLogin.UserToken}&password={UrlLogin.PassToken}");
        }
        else if (p.Type is ProviderType.Jellyfin or ProviderType.Emby)
        {
            if (string.IsNullOrEmpty(p.Password) || string.IsNullOrEmpty(p.Username))
                throw new InvalidOperationException("Sign in to this server again: open Settings, Playlists, choose it, then Edit.");
            var jf = StreamLinks.MediaServerFor(_http, p);
            var session = StreamLinks.SessionFor(p);
            progress?.Report("Reading libraries…");
            var libraries = (await jf.LibrariesAsync(session, ct)).Where(l => p.Loads(l.Kind)).ToList();
            if (p.Loads(Kind.Movie)) data.Kinds.Add(Kind.Movie);
            if (p.Loads(Kind.Series)) data.Kinds.Add(Kind.Series);
            var order = new Dictionary<Kind, int>();
            foreach (var lib in libraries)
            {
                data.Categories.Add(new Category { Kind = lib.Kind, RemoteId = lib.Id, Name = lib.Name, SortOrder = order[lib.Kind] = order.GetValueOrDefault(lib.Kind) + 1 });
                if (lib.Kind == Kind.Movie)
                    await foreach (var page in jf.MoviesAsync(session, lib.Id, ct)) { data.Movies.AddRange(page); progress?.Report($"Loading movies… {data.Movies.Count:N0}"); }
                else
                    await foreach (var page in jf.SeriesAsync(session, lib.Id, ct)) { data.Series.AddRange(page); progress?.Report($"Loading series… {data.Series.Count:N0}"); }
            }
        }
        else if (p.Type == ProviderType.Stalker)
        {
            if (!StalkerAddress.IsValidMac(p.Username ?? ""))
                throw new InvalidOperationException("This portal needs the MAC address of your box: open Settings, Playlists, choose it, then Edit.");
            var catalogue = new StalkerCatalogue(new StalkerClient(_http, p.Url, StalkerLogin.From(p.Username, p.Password), p.UserAgent), p.Id) { Progress = progress == null ? null : progress.Report };
            if (p.Loads(Kind.Live))
            {
                progress?.Report("Loading channels…");
                data.Kinds.Add(Kind.Live);
                var genres = await catalogue.LiveCategoriesAsync(ct);
                data.Categories.AddRange(genres);
                data.Channels.AddRange(await catalogue.LiveChannelsAsync(genres, ct));
            }
            if (p.Loads(Kind.Movie) || p.Loads(Kind.Series))
            {
                progress?.Report("Loading movies…");
                // First pages only, several categories at once: the rest of a category comes when it is opened (FillCategoryAsync).
                data.PartialVod = true;
                var vod = await catalogue.VodAsync(ct, firstPageOnly: true);
                if (p.Loads(Kind.Movie)) { data.Kinds.Add(Kind.Movie); data.Categories.AddRange(vod.MovieCategories); data.Movies.AddRange(vod.Movies); }
                if (p.Loads(Kind.Series))
                {
                    progress?.Report("Loading series…");
                    data.Kinds.Add(Kind.Series);
                    var (cats, list) = await catalogue.SeriesModuleAsync(ct, firstPageOnly: true);
                    var all = cats.Concat(vod.SeriesCategories).ToList();
                    for (var i = 0; i < all.Count; i++) all[i].SortOrder = i;
                    data.Categories.AddRange(all);
                    data.Series.AddRange(list.Concat(vod.Series));
                }
            }
            // A portal has no guide link of its own: the person adds one under TV guide.
        }
        else
        {
            progress?.Report("Downloading playlist…");
            // Dispatcharr: the channels and guide are the server's own outputs, which need no login.
            var server = p.Type == ProviderType.Dispatcharr;
            var address = server ? DispatcharrClient.PlaylistUrl(p.Url) : p.Url;
            M3uResult r;
            if (!server && File.Exists(address))
            {
                using var reader = new StreamReader(address);
                r = await M3uParser.ParseAsync(reader, ct);
            }
            else
            {
                using var req = new HttpRequestMessage(HttpMethod.Get, address);
                if (!string.IsNullOrEmpty(p.UserAgent)) req.Headers.TryAddWithoutValidation("User-Agent", p.UserAgent);
                using var resp = await _http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);
                if (server && resp.StatusCode == System.Net.HttpStatusCode.Forbidden)
                    throw new InvalidOperationException("Dispatcharr's network access settings block this computer (Settings, Network Access, M3U/EPG).");
                resp.EnsureSuccessStatusCode();
                await using var body = await resp.Content.ReadAsStreamAsync(ct);
                using var reader = new StreamReader(body, System.Text.Encoding.UTF8, true);
                r = await M3uParser.ParseAsync(reader, ct);
            }
            if (p.Loads(Kind.Live)) { data.Kinds.Add(Kind.Live); data.Channels.AddRange(r.Channels); }
            if (p.Loads(Kind.Movie)) { data.Kinds.Add(Kind.Movie); data.Movies.AddRange(r.Movies); }
            if (p.Loads(Kind.Series)) { data.Kinds.Add(Kind.Series); data.Series.AddRange(r.Series); data.Episodes = r.Episodes; }
            data.Categories.AddRange(r.Categories.Where(c => data.Kinds.Contains(c.Kind)));
            if (server) guideUrls.Add(DispatcharrClient.GuideUrl(p.Url));
            else guideUrls.AddRange(r.EpgUrls.Select(u => _epg.Keep(p, u)));
        }

        progress?.Report("Tidying names…");
        // Before tidying: the #### that marks a separator is itself tidied away.
        if (s.HideHeaderChannels) data.Channels.RemoveAll(c => ChannelRules.IsHeaderChannel(c.Name));
        foreach (var c in data.Channels)
        {
            c.Name = ChannelRules.StripNames(c.Name, p.NameStrip, s.RemoveNameSymbols);
            if (c.Name.Length == 0) c.Name = c.RemoteId;
        }
        CleanTitles(p.NameStrip, data.Movies, data.Series);
        foreach (var group in data.Categories.GroupBy(c => c.Kind))
        {
            var list = group.ToList();
            var names = ChannelRules.CleanCategoryNames(list.Select(c => c.Name).ToList(), p.CategoryStrip, s.RemoveNameSymbols);
            for (var i = 0; i < list.Count; i++) if (names[i].Length > 0) list[i].Name = names[i];
        }

        progress?.Report("Saving…");
        await _cat.SaveCatalogueAsync(p.Id, data, ct);
        await _epg.EnsureSourcesAsync(p, guideUrls);
        await ApplyMergesAsync(p, ct);
        await _search.RebuildAsync(p.Id);
        _log?.LogInformation("Synced {Name}: {Ch} channels, {Mv} movies, {Se} series", p.Name, data.Channels.Count, data.Movies.Count, data.Series.Count);
        return new SyncResult(data.Channels.Count, data.Movies.Count, data.Series.Count, data.Categories.Count);
    }

    /// <summary>Recomputes merged duplicates according to the current settings.</summary>
    public async Task ApplyMergesAsync(Provider p, CancellationToken ct = default)
    {
        var s = _settings.Current;
        if (!s.MergeChannels || !p.MergeOn) { await _cat.SetMergesAsync(p.Id, Array.Empty<(long, long)>()); return; }
        var channels = await _cat.GetAllChannelsAsync(p.Id, ct);
        await _cat.SetMergesAsync(p.Id, ChannelRules.FindMerges(channels, s.MergeAcross, s.MergeBy == MergeBy.Resolution));
    }

    /// <summary>Fetches a movie's detail page data on demand (Xtream only; M3U has none).</summary>
    public async Task<Movie> LoadMovieDetailAsync(Movie m, CancellationToken ct = default)
    {
        if (m.Plot != null) return m;
        var p = await _providers.GetAsync(m.ProviderId, ct);
        if (p == null || p.Username == null) return m;
        try
        {
            if (p.Type == ProviderType.Xtream) await new XtreamClient(_http, p.Url, p.Username, p.Password ?? "", p.StreamFormat).GetVodInfoAsync(m, ct);
            else if (p.Type is ProviderType.Jellyfin or ProviderType.Emby) await StreamLinks.MediaServerFor(_http, p).MovieDetailAsync(StreamLinks.SessionFor(p), m, ct);
            else return m; // M3U and Stalker have no movie detail call
            await _cat.SaveMovieDetailAsync(m);
        }
        catch (Exception ex) when (ex is HttpRequestException or XtreamAuthException or JellyfinException) { _log?.LogDebug(ex, "No detail for movie"); }
        return m;
    }

    private readonly System.Collections.Concurrent.ConcurrentDictionary<(long, Kind, string), Trailer?> _trailers = new(); // for this run only

    /// <summary>
    /// The trailer the playlist itself has for a film or series: Xtream's YouTube field, or a Jellyfin or Emby server's.
    /// <paramref name="known"/> is what the film's page has already read (see <see cref="Movie.Trailer"/>).
    /// </summary>
    public async Task<Trailer?> TrailerAsync(Kind kind, long providerId, string remoteId, string? known, CancellationToken ct = default)
    {
        if (known != null) return Trailers.Web(known) is { } url ? new Trailer(url, IsFile: false) : null;
        var key = (providerId, kind, remoteId);
        if (_trailers.TryGetValue(key, out var had)) return had;
        var p = await _providers.GetAsync(providerId, ct);
        if (p?.Username == null) return null;
        try
        {
            if (p.Type is ProviderType.Jellyfin or ProviderType.Emby)
                return _trailers[key] = await StreamLinks.MediaServerFor(_http, p).TrailerAsync(StreamLinks.SessionFor(p), remoteId, ct);
            if (p.Type != ProviderType.Xtream) return null; // M3U, Stalker and Dispatcharr have none
            var xtream = new XtreamClient(_http, p.Url, p.Username, p.Password ?? "", p.StreamFormat);
            var found = kind == Kind.Movie
                ? (await xtream.GetVodInfoAsync(new Movie { RemoteId = remoteId }, ct)).Trailer
                : (await xtream.GetSeriesInfoAsync(new Series { RemoteId = remoteId }, ct)).series.Trailer;
            return _trailers[key] = Trailers.Web(found) is { } page ? new Trailer(page, IsFile: false) : null;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException or XtreamAuthException or JellyfinException)
        { _log?.LogDebug(ex, "No trailer"); return null; }
    }

    /// <summary>The playlist's words to remove from channel names come out of film and series titles too.</summary>
    private static void CleanTitles(string strip, IEnumerable<Movie> movies, IEnumerable<Series> series)
    {
        foreach (var m in movies) m.Name = ChannelRules.CleanTitle(m.Name, strip);
        foreach (var s in series) s.Name = ChannelRules.CleanTitle(s.Name, strip);
    }

    /// <summary>Fetches a series' seasons and episodes on demand and caches them.</summary>
    public async Task<List<Episode>> LoadEpisodesAsync(Series s, CancellationToken ct = default)
    {
        var strip = (await _providers.GetAsync(s.ProviderId, ct))?.NameStrip ?? "";
        List<Episode> Titled(List<Episode> list) { foreach (var e in list) e.Title = ChannelRules.CleanTitle(e.Title, strip); return list; }
        var cached = await _cat.GetEpisodesAsync(s.Id);
        if (cached.Count > 0) return Titled(cached);
        var p = await _providers.GetAsync(s.ProviderId, ct);
        if (p == null) return cached;
        (Series, List<Episode>) info;
        switch (p.Type)
        {
            case ProviderType.Xtream when p.Username != null:
                info = await new XtreamClient(_http, p.Url, p.Username, p.Password ?? "", p.StreamFormat).GetSeriesInfoAsync(s, ct);
                break;
            case ProviderType.Jellyfin or ProviderType.Emby when p.Username != null:
                info = await StreamLinks.MediaServerFor(_http, p).SeriesDetailAsync(StreamLinks.SessionFor(p), s, ct);
                break;
            case ProviderType.Stalker:
                info = await new StalkerCatalogue(new StalkerClient(_http, p.Url, StalkerLogin.From(p.Username, p.Password), p.UserAgent), p.Id).SeriesDetailAsync(s, ct);
                break;
            default: return cached;
        }
        var (series, eps) = info;
        await _cat.SaveSeriesDetailAsync(series, eps);
        return Titled(await _cat.GetEpisodesAsync(s.Id));
    }
}
