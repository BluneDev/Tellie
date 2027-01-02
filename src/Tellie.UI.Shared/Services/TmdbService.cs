using System.Collections.Concurrent;
using Tellie.App.Infrastructure;
using Tellie.Core.Models;
using Tellie.Core.Security;
using Tellie.Core.Settings;
using Tellie.Core.Tmdb;
using Tellie.Core.Vod;
using Tellie.Data;

namespace Tellie.App.Services;

/// <summary>
/// TMDB scores, genre categories and Trending, all off until the user puts in their own key. Titles are looked up a few a second in the
/// background and remembered by title, so a playlist is only asked about once.
/// </summary>
public sealed class TmdbService
{
    private const long Stale = 30L * 24 * 3600 * 1000;
    private static readonly TimeSpan Gap = TimeSpan.FromMilliseconds(250);
    private readonly HttpClient _http;
    private readonly TmdbRepository _repo;
    private readonly SettingsStore _settings;
    private readonly ICredentialProtector _protector;
    private readonly StatusService _status;
    private readonly ConcurrentDictionary<(Kind, string, int), TmdbRow> _known = new();
    private readonly Dictionary<Kind, (DateTime At, List<TmdbEntry> List)> _trending = new();
    private readonly ConcurrentDictionary<int, IReadOnlyList<CastMember>> _cast = new(); // for this run only
    private readonly ConcurrentDictionary<(Kind, int), string?> _videos = new(); // likewise
    private readonly object _gate = new();
    private Task? _loading;
    private bool _working, _again;
    private string? _badKey;

    public TmdbService(HttpClient http, TmdbRepository repo, SettingsStore settings, ICredentialProtector protector, StatusService status)
    { _http = http; _repo = repo; _settings = settings; _protector = protector; _status = status; }

    /// <summary>More is known than before. Raised from a background thread.</summary>
    public event Action? Changed;

    public string? Key
    {
        get
        {
            var kept = _settings.Current.TmdbKey;
            if (string.IsNullOrEmpty(kept)) return null;
            try { return _protector.Unprotect(kept); }
            catch (Exception ex) when (ex is System.Security.Cryptography.CryptographicException or FormatException) { return null; }
        }
    }

    public void SetKey(string? key)
    {
        key = key?.Trim();
        _badKey = null;
        lock (_gate) _trending.Clear();
        _cast.Clear();
        _videos.Clear();
        _settings.Update(s => s.TmdbKey = string.IsNullOrEmpty(key) ? null : _protector.Protect(key));
        Kick();
    }

    public bool HasKey => Key != null;
    public bool RatingsOn => _settings.Current.TmdbRatings && HasKey;
    public bool GenresOn => _settings.Current.TmdbGenres && HasKey;
    public bool TrendingOn => _settings.Current.TmdbTrending && HasKey;

    public bool CastOn => _settings.Current.TmdbCast && HasKey;

    public Task<bool> MayBeSentAsync(Kind kind, long id) => _repo.MayBeSentAsync(kind, id);

    /// <summary>Who TMDB says is in a film; empty when it is off, not the same film for certain, or cannot be had.</summary>
    public async Task<IReadOnlyList<CastMember>> CastAsync(string name, int? year, CancellationToken ct = default) =>
        !CastOn ? [] : await AboutAsync<IReadOnlyList<CastMember>>(Kind.Movie, name, year, [], async (client, id) =>
            _cast.TryGetValue(id, out var had) ? had : _cast[id] = await client.CreditsAsync(id, ct), ct);

    /// <summary>TMDB's trailer for a film or series, as a YouTube address; null with no key, or without a certain match.</summary>
    public Task<string?> TrailerAsync(Kind kind, string name, int? year, CancellationToken ct = default) =>
        AboutAsync<string?>(kind, name, year, null, async (client, id) =>
            _videos.TryGetValue((kind, id), out var had) ? had : _videos[(kind, id)] = await client.TrailerAsync(kind == Kind.Series, id, ct), ct);

    /// <summary>Finds a title on TMDB and asks something about it; <paramref name="nothing"/> when any of that cannot be done.</summary>
    private async Task<T> AboutAsync<T>(Kind kind, string name, int? year, T nothing, Func<TmdbClient, int, Task<T>> ask, CancellationToken ct)
    {
        if (Key is not { } key || key == _badKey || AdultFilter.IsAdultTitle(name)) return nothing;
        try
        {
            await LoadAsync();
            var (query, id) = Identify(kind, name, year);
            if (id.Item2.Length == 0) return nothing;
            var client = new TmdbClient(_http, key);
            if (!Fresh(id)) await FetchAsync(client, query, id, ct);
            return _known.TryGetValue(id, out var row) && row.TmdbId > 0 ? await ask(client, row.TmdbId) : nothing;
        }
        catch (TmdbException ex) when (ex.BadKey) { Refused(key, ex); return nothing; }
        catch (Exception ex) when (ex is TmdbException or HttpRequestException or OperationCanceledException) { return nothing; }
    }

    /// <summary>Reads what was looked up before. Cheap after the first time.</summary>
    public Task LoadAsync()
    {
        lock (_gate)
            return _loading ??= Task.Run(async () => { foreach (var r in await _repo.AllAsync()) _known[(r.Kind, r.Title, r.Year)] = r; });
    }

    private static (string Query, (Kind, string, int) Id) Identify(Kind kind, string name, int? year)
    {
        var (title, y) = TmdbTitle.Clean(name, year);
        return (title, (kind, TmdbTitle.Key(title), y ?? 0));
    }

    private TmdbRow? Known(Kind kind, string name, int? year) => _known.GetValueOrDefault(Identify(kind, name, year).Id);

    /// <summary>The TMDB score out of ten, or null when ratings are off or none is known.</summary>
    public double? Score(Kind kind, string name, int? year) => RatingsOn && Known(kind, name, year) is { TmdbId: > 0, Rating: > 0 } r ? r.Rating : null;

    public IReadOnlyList<int> Genres(Kind kind, string name, int? year) => Known(kind, name, year)?.Genres ?? [];

    /// <summary>Looks one title up now, for its own page, if it is not known already.</summary>
    public async Task LookUpAsync(Kind kind, string name, int? year, CancellationToken ct = default)
    {
        if (Key is not { } key || key == _badKey || !(RatingsOn || GenresOn)) return;
        await LoadAsync();
        var (query, id) = Identify(kind, name, year);
        if (id.Item2.Length == 0 || Fresh(id)) return;
        try { await FetchAsync(new TmdbClient(_http, key), query, id, ct); }
        catch (TmdbException ex) when (ex.BadKey) { Refused(key, ex); }
        catch (Exception ex) when (ex is TmdbException or HttpRequestException or TaskCanceledException) { }
    }

    private bool Fresh((Kind, string, int) id) => _known.TryGetValue(id, out var r) && DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - r.CheckedAt < Stale;

    private async Task FetchAsync(TmdbClient client, string query, (Kind Kind, string Title, int Year) id, CancellationToken ct)
    {
        var best = TmdbClient.Best(await client.SearchAsync(id.Kind == Kind.Series, query, ct), query, id.Year > 0 ? id.Year : null);
        // A score nobody has voted for is no score.
        var row = new TmdbRow(id.Kind, id.Title, id.Year, best?.Id ?? 0, best is { Votes: > 0 } ? best.Rating : 0, best?.Genres ?? [], DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
        await _repo.SaveAsync(row);
        _known[(id.Kind, id.Title, id.Year)] = row;
    }

    private void Refused(string key, TmdbException ex) { _badKey = key; _status.Error(ex.Message + " Check it under Settings."); }

    /// <summary>Starts looking up what is not known yet, unless that is already going on.</summary>
    public void Kick()
    {
        lock (_gate)
        {
            if (_working) { _again = true; return; }
            if (!(RatingsOn || GenresOn) || Key == _badKey) return;
            _working = true;
        }
        _ = Task.Run(async () =>
        {
            while (true)
            {
                try { await WorkAsync(); }
                catch (Exception ex) when (ex is Microsoft.Data.Sqlite.SqliteException or ObjectDisposedException) { }
                lock (_gate) { if (!_again) { _working = false; return; } _again = false; }
            }
        });
    }

    private async Task WorkAsync()
    {
        if (Key is not { } key || key == _badKey) return;
        await LoadAsync();
        var client = new TmdbClient(_http, key);
        var films = await _repo.NamesAsync(Kind.Movie);
        var series = await _repo.NamesAsync(Kind.Series);
        // A film and a series in turn, so that neither page waits for the whole of the other.
        var pending = new List<(string Query, (Kind, string, int) Id)>();
        var seen = new HashSet<(Kind, string, int)>();
        for (var i = 0; i < Math.Max(films.Count, series.Count); i++)
            foreach (var (kind, list) in new[] { (Kind.Movie, films), (Kind.Series, series) })
                if (i < list.Count && Identify(kind, list[i].Name, list[i].Year) is var (query, id) && id.Item2.Length > 0 && seen.Add(id) && !Fresh(id))
                    pending.Add((query, id));

        var saved = 0; var failures = 0;
        foreach (var (query, id) in pending)
        {
            if (!(RatingsOn || GenresOn) || Key != key) break;
            try { await FetchAsync(client, query, id, CancellationToken.None); failures = 0; if (++saved % 25 == 0) Changed?.Invoke(); }
            catch (TmdbException ex) when (ex.BadKey) { Refused(key, ex); break; }
            catch (Exception ex) when (ex is TmdbException or HttpRequestException or TaskCanceledException)
            {
                if (++failures > 5) break; // offline, or TMDB is: the next page load starts again
                await Task.Delay(TimeSpan.FromSeconds(5));
            }
            await Task.Delay(Gap);
        }
        if (saved > 0) Changed?.Invoke();
    }

    /// <summary>This week's most popular on TMDB, most popular first; empty when it cannot be had.</summary>
    public async Task<List<TmdbEntry>> TrendingAsync(Kind kind, CancellationToken ct = default)
    {
        if (Key is not { } key || key == _badKey) return [];
        lock (_gate) if (_trending.TryGetValue(kind, out var had) && DateTime.UtcNow - had.At < TimeSpan.FromHours(6)) return had.List;
        try
        {
            var list = await new TmdbClient(_http, key).TrendingAsync(kind == Kind.Series, ct);
            lock (_gate) _trending[kind] = (DateTime.UtcNow, list);
            return list;
        }
        catch (TmdbException ex) when (ex.BadKey) { Refused(key, ex); return []; }
        catch (Exception ex) when (ex is TmdbException or HttpRequestException or TaskCanceledException) { return []; }
    }

    /// <summary>The ones of <paramref name="titles"/> that are trending, in TMDB's order, each once.</summary>
    public static List<T> Trending<T>(IReadOnlyList<TmdbEntry> trending, IEnumerable<T> titles, Func<T, (string Name, int? Year)> of)
    {
        var rank = new Dictionary<string, List<(int Rank, int? Year)>>();
        for (var i = 0; i < trending.Count; i++)
            foreach (var key in new[] { TmdbTitle.Key(trending[i].Title), TmdbTitle.Key(trending[i].OriginalTitle) }.Distinct().Where(k => k.Length > 0))
            {
                if (!rank.TryGetValue(key, out var list)) rank[key] = list = new();
                list.Add((i, trending[i].Year));
            }
        var found = new SortedDictionary<int, T>();
        foreach (var t in titles)
        {
            var (name, year) = of(t);
            var (title, y) = TmdbTitle.Clean(name, year);
            if (!rank.TryGetValue(TmdbTitle.Key(title), out var list)) continue;
            foreach (var (i, other) in list)
                if (y is null || other is null || Math.Abs(y.Value - other.Value) <= 1) { found.TryAdd(i, t); break; }
        }
        return found.Values.ToList();
    }
}
