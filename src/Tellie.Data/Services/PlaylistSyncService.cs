using Tellie.Core.Channels;
using Tellie.Core.Models;
using Tellie.Core.Parsing;
using Tellie.Core.Security;
using Tellie.Core.Settings;
using Tellie.Core.Xtream;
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

    public async Task<SyncResult> SyncAsync(long providerId, IProgress<string>? progress = null, CancellationToken ct = default)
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
        else
        {
            progress?.Report("Downloading playlist…");
            M3uResult r;
            if (File.Exists(p.Url))
            {
                using var reader = new StreamReader(p.Url);
                r = await M3uParser.ParseAsync(reader, ct);
            }
            else
            {
                using var req = new HttpRequestMessage(HttpMethod.Get, p.Url);
                if (!string.IsNullOrEmpty(p.UserAgent)) req.Headers.TryAddWithoutValidation("User-Agent", p.UserAgent);
                using var resp = await _http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);
                resp.EnsureSuccessStatusCode();
                await using var body = await resp.Content.ReadAsStreamAsync(ct);
                using var reader = new StreamReader(body, System.Text.Encoding.UTF8, true);
                r = await M3uParser.ParseAsync(reader, ct);
            }
            if (p.Loads(Kind.Live)) { data.Kinds.Add(Kind.Live); data.Channels.AddRange(r.Channels); }
            if (p.Loads(Kind.Movie)) { data.Kinds.Add(Kind.Movie); data.Movies.AddRange(r.Movies); }
            if (p.Loads(Kind.Series)) { data.Kinds.Add(Kind.Series); data.Series.AddRange(r.Series); }
            data.Categories.AddRange(r.Categories.Where(c => data.Kinds.Contains(c.Kind)));
            guideUrls.AddRange(r.EpgUrls.Select(UrlLogin.Strip));
        }

        progress?.Report("Tidying names…");
        // Before tidying: the #### that marks a separator is itself tidied away.
        if (s.HideHeaderChannels) data.Channels.RemoveAll(c => ChannelRules.IsHeaderChannel(c.Name));
        foreach (var c in data.Channels)
        {
            c.Name = ChannelRules.StripNames(c.Name, p.NameStrip, s.RemoveNameSymbols);
            if (c.Name.Length == 0) c.Name = c.RemoteId;
        }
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
        if (p is not { Type: ProviderType.Xtream } || p.Username == null) return m;
        try
        {
            var x = new XtreamClient(_http, p.Url, p.Username, p.Password ?? "", p.StreamFormat);
            await x.GetVodInfoAsync(m, ct);
            await _cat.SaveMovieDetailAsync(m);
        }
        catch (Exception ex) when (ex is HttpRequestException or XtreamAuthException) { _log?.LogDebug(ex, "No detail for movie"); }
        return m;
    }

    /// <summary>Fetches a series' seasons and episodes on demand and caches them.</summary>
    public async Task<List<Episode>> LoadEpisodesAsync(Series s, CancellationToken ct = default)
    {
        var cached = await _cat.GetEpisodesAsync(s.Id);
        if (cached.Count > 0) return cached;
        var p = await _providers.GetAsync(s.ProviderId, ct);
        if (p is not { Type: ProviderType.Xtream } || p.Username == null) return cached;
        var x = new XtreamClient(_http, p.Url, p.Username, p.Password ?? "", p.StreamFormat);
        var (series, eps) = await x.GetSeriesInfoAsync(s, ct);
        await _cat.SaveSeriesDetailAsync(series, eps);
        return await _cat.GetEpisodesAsync(s.Id);
    }
}
