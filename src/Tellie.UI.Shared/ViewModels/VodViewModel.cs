using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Tellie.App.Infrastructure;
using Tellie.App.Services;
using Tellie.Core.Vod;
using Tellie.Core.Channels;
using Tellie.Core.Models;
using Tellie.Core.Settings;
using Tellie.Core.Tmdb;
using Tellie.Data;
using Tellie.Data.Services;

namespace Tellie.App.ViewModels;

public sealed partial class VodItem : ObservableObject
{
    public object Model { get; }
    public VodItem(object model, bool fav) { Model = model; _isFavourite = fav; }
    public long Id => Model is Movie m ? m.Id : ((Series)Model).Id;
    public long ProviderId => Model is Movie m ? m.ProviderId : ((Series)Model).ProviderId;
    public string Name => VodTitles.Shown(Model is Movie m ? m.Name : ((Series)Model).Name);
    public string? Poster => Model is Movie m ? m.Poster : ((Series)Model).Poster;
    public int? Year => Model is Movie m ? TitleYear.Resolve(m.Year, m.Name) : TitleYear.Resolve(((Series)Model).Year, ((Series)Model).Name);
    /// <summary>TMDB's score when ratings are on and it knows the title.</summary>
    public double? Tmdb { get; set; }
    public double? Rating => Model is Movie m ? m.Rating : ((Series)Model).Rating;
    public string YearText => Year?.ToString() ?? "";
    public string RatingText => Rating is > 0 ? Rating.Value.ToString("0.0") : "";
    [ObservableProperty] private bool _isFavourite;
    [ObservableProperty] private double _progress;
}

public sealed partial class EpisodeItem : ObservableObject
{
    public Episode Episode { get; }
    public EpisodeItem(Episode e) { Episode = e; }
    public long SeenAt { get; set; }      // when it was last watched
    public string Label => $"S{Episode.Season:00}E{Episode.Number:00}";
    public string Title => string.IsNullOrWhiteSpace(Episode.Title) ? Label : Episode.Title;
    public string? Plot => Episode.Plot;
    public string? Thumb => Episode.Thumb;
    public string Duration => Episode.DurationSecs is > 0 ? $"{Episode.DurationSecs / 60} min" : "";
    [ObservableProperty] private double _progress;
    [ObservableProperty] private bool _watched;
}

public sealed partial class VodViewModel : ObservableObject, IReloadable, IHistoryAware, ILeaveAware
{
    public void Left() => Filter = "";

    private const int PageSize = 150;
    private readonly Kind _kind;
    private readonly CatalogueRepository _cat;
    private readonly UserDataRepository _user;
    private readonly ProviderCache _providers;
    private readonly PlaylistSyncService _sync;
    private readonly PlaybackService _play;
    private readonly ParentalService _parental;
    private readonly SettingsStore _settings;
    private readonly StatusService _status;
    private readonly IPlayerHost _host;
    private readonly TmdbService _tmdb;
    private readonly MediaServerSync? _media;
    private readonly SyncService? _boxes;
    private string _tmdbShown = "";
    private List<VodItem> _all = new();
    private int _shown;
    private int _ticket;
    private long? _asked;    // the playlist last picked, as the lists were built
    private long? _only;     // the one the lists show; null for all
    public IReadOnlyList<PlaylistOption> PlaylistOptions { get; private set; } = Array.Empty<PlaylistOption>();

    public ObservableCollection<CategoryItem> Categories { get; } = new();
    public ObservableCollection<VodItem> Items { get; } = new();
    public ObservableCollection<EpisodeItem> Episodes { get; } = new();
    public ObservableCollection<int> Seasons { get; } = new();

    [ObservableProperty] private CategoryItem? _selectedCategory;
    [ObservableProperty] private VodItem? _selected;
    [ObservableProperty] private string _filter = "";
    [ObservableProperty] private bool _noContent;
    [ObservableProperty] private bool _loading;
    [ObservableProperty] private bool _canShowMore;
    [ObservableProperty] private string _emptyText = "";
    [ObservableProperty] private bool _detailOpen;
    [ObservableProperty] private bool _detailLoading;
    [ObservableProperty] private Movie? _movie;
    [ObservableProperty] private Series? _series;
    [ObservableProperty] private int _season;
    [ObservableProperty] private string _resumeText = "";
    /// <summary>The playlist the open title is from, when more than one is on; otherwise null.</summary>
    public string? DetailPlaylist { get; private set; }
    /// <summary>The open title's TMDB score, when ratings are on and it is known.</summary>
    public double? DetailScore { get; private set; }
    [ObservableProperty] private bool _detailFavourite;

    public string Title => _kind == Kind.Movie ? "Movies" : "Series";
    public string PlayLabel => string.IsNullOrEmpty(ResumeText) ? "Play" : ResumeText;
    partial void OnResumeTextChanged(string value) => OnPropertyChanged(nameof(PlayLabel));
    public bool IsSeries => _kind == Kind.Series;

    public VodViewModel(Kind kind, CatalogueRepository cat, UserDataRepository user, ProviderCache providers, PlaylistSyncService sync, PlaybackService play,
        ParentalService parental, SettingsStore settings, StatusService status, IPlayerHost host, TmdbService tmdb, MediaServerSync? media = null, SyncService? boxes = null)
    {
        _media = media;
        _boxes = boxes;
        if (media != null) media.Changed += () => Ui.Post(() => _ = MarkedAsync()); // a Jellyfin or Emby server had places of its own
        _tmdb = tmdb;
        _tmdbShown = TmdbChoices(settings.Current);
        _tmdb.Changed += () => Ui.Post(() => _ = AddGenresAsync());
        settings.Changed += s => { if (TmdbChoices(s) != _tmdbShown) { _tmdbShown = TmdbChoices(s); Ui.Post(() => _ = LoadCategoriesAsync()); } };
        _kind = kind; _cat = cat; _user = user; _providers = providers; _sync = sync; _play = play; _parental = parental; _settings = settings; _status = status; _host = host;
        _play.NowPlayingChanged += np => { if (np == null) Ui.Post(() => _ = RefreshProgressAsync()); };
        _asked = settings.Current.ShownPlaylistId;
        settings.Changed += s => { if (s.ShownPlaylistId != _asked) { _asked = s.ShownPlaylistId; Ui.Post(() => _ = ReloadAsync()); } };
        _ = LoadCategoriesAsync();
        _ = RefreshProgressAsync();
    }

    public async Task ShowPlaylistAsync(long? id)
    {
        _asked = id;
        _settings.Update(s => s.ShownPlaylistId = id);
        await LoadCategoriesAsync();
        await RefreshProgressAsync();
    }

    /// <summary>Continue watching, of this kind and of the playlist shown.</summary>
    private async Task<List<Progress>> ContinuingAsync()
    {
        var only = _only;
        return (await _user.GetContinueWatchingAsync(only == null ? 30 : int.MaxValue))
            .Where(p => p.Kind == _kind && (only == null || p.ProviderId == only)).Take(30).ToList();
    }

    public Task HistoryChangedAsync() => RefreshProgressAsync();
    public async Task ReloadAsync()
    {
        await LoadCategoriesAsync();
        _ = _media?.ImportResumeAsync(force: true); // the library may only just have arrived
        await RefreshProgressAsync();
    }

    /// <summary>Right-click on a category: takes it off the list.</summary>
    // ---- Resuming -------------------------------------------------------------------------------------------------

    /// <summary>What the Resume button at the top of the page says; empty when nothing is part watched.</summary>
    [ObservableProperty] private string _resumeLabel = "";
    private Progress? _resumeFrom;

    /// <summary>Reads again what is part watched, for the page and for the title that is open.</summary>
    public async Task RefreshProgressAsync()
    {
        _ = _media?.ImportResumeAsync(); // asks each server at most every five minutes; Changed brings us back here
        _ = _boxes?.ShareHistoryNowAsync(TimeSpan.FromSeconds(15));
        // The database work runs off the UI thread: done on it, switching to this page waited for it every time.
        var found = await Task.Run(async () =>
        {
            foreach (var p in await ContinuingAsync())
            {
                var name = _kind == Kind.Movie ? (await _cat.GetMovieAsync(p.ItemId))?.Name : (await _cat.GetSeriesByIdAsync(p.ItemId))?.Name;
                if (name == null) continue; // gone from the playlist
                return (p, name);
            }
            return default((Progress p, string name)?);
        });
        var label = "";
        _resumeFrom = null;
        if (found is { } f)
        {
            _resumeFrom = f.p;
            label = $"▶  Resume {f.name} · {TimeSpan.FromMilliseconds(f.p.PositionMs):h\\:mm\\:ss}";
        }
        ResumeLabel = label;

        if (!DetailOpen) return;
        if (Movie != null) ResumeText = await MovieResumeAsync(Movie);
        else if (Series != null)
        {
            var progress = await _user.GetSeriesProgressAsync(Series.ProviderId, Series.Id);
            foreach (var ei in Episodes) Apply(ei, progress.FirstOrDefault(x => x.Episode == ei.Episode.RemoteId));
            OnPropertyChanged(nameof(ResumeText)); // the page draws its buttons from the episodes: draw it again
        }
    }

    private async Task<string> MovieResumeAsync(Movie m) =>
        await _user.GetProgressAsync(m.ProviderId, Kind.Movie, m.Id) is { Completed: false, PositionMs: > 10_000 } p
            ? $"Resume from {TimeSpan.FromMilliseconds(p.PositionMs):h\\:mm\\:ss}" : "";

    private static void Apply(EpisodeItem item, Progress? p)
    {
        item.SeenAt = p?.UpdatedAt ?? 0;
        item.Watched = p?.Completed == true;
        item.Progress = p is { Completed: false, DurationMs: > 0 } ? Math.Clamp((double)p.PositionMs / p.DurationMs, 0, 1) : 0;
    }

    /// <summary>The episode to offer: the part-watched one seen last, else the first not yet watched.</summary>
    public EpisodeItem? NextEpisode =>
        Episodes.Where(e => e.Progress > 0 && !e.Watched).OrderByDescending(e => e.SeenAt).FirstOrDefault()
        ?? Episodes.FirstOrDefault(e => !e.Watched) ?? Episodes.FirstOrDefault();

    /// <summary>Carries on with the film or episode watched last.</summary>
    public async Task ResumeLastAsync()
    {
        if (_resumeFrom is not { } from) return;
        var movie = _kind == Kind.Movie ? await _cat.GetMovieAsync(from.ItemId) : null;
        var series = _kind == Kind.Series ? await _cat.GetSeriesByIdAsync(from.ItemId) : null;
        var categoryId = movie?.CategoryId ?? series?.CategoryId;
        var locked = Categories.FirstOrDefault(c => c.Category != null && c.Category.Id == categoryId);
        if (locked != null && !await CanShowAsync(locked) && !_parental.RequestUnlock($"\"{locked.Name}\" is locked.")) return;

        if (movie != null) { if (await _play.PlayMovieAsync(movie, resume: true)) _host.ShowFull(); return; }
        if (series == null) return;
        var episodes = await _cat.GetEpisodesAsync(series.Id);
        if (episodes.Count == 0)
        {
            try { episodes = await _sync.LoadEpisodesAsync(series); }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException) { _status.Error("Could not load episodes: " + ex.Message); return; }
        }
        if (episodes.FirstOrDefault(e => e.RemoteId == from.Episode) is not { } episode) { _status.Error("That episode is no longer listed."); return; }
        if (await _play.PlayEpisodeAsync(series, episodes, episode)) _host.ShowFull();
    }

    public async Task RenameCategoryAsync(CategoryItem item)
    {
        if (item.Category is { } category && await CategoryRename.AskAsync(category.Id, category.DisplayName, _cat) is { } name) item.Name = item.Prefix + name;
    }

    public Task ReorderCategoriesAsync(
IReadOnlyList<CategoryItem> order) => CategoryOrder.ApplyAsync(Categories, order, _cat);

    /// <summary>Plays the downloaded file of the film or series on show, under the same locks as streaming it.</summary>
    public async Task PlayDownloadAsync(string path, string title)
    {
        var key = Movie != null ? $"m:{Movie.Id}" : $"s:{Series?.Id}";
        if (!await _play.AllowVodAsync(Movie?.CategoryId ?? Series?.CategoryId, key, Movie?.Name ?? Series?.Name ?? title)) return;
        _play.PlayFile(path, title);
        _host.ShowFull();
    }

    public async Task ToggleCategoryLockAsync(CategoryItem item)
    {
        if (item.Category is not { } category) return;
        if (!_parental.Enabled) { _status.Info("Set a PIN in Settings first."); return; }
        if (!_parental.AllowChanges()) return;
        await _parental.SetCategoryLockAsync(category.Id, !category.ParentalLock);
        if (SelectedCategory?.Key == item.Key && !category.ParentalLock) SelectedCategory = Categories.FirstOrDefault(c => c.Key == "all"); // or it would ask straight back
        await LoadCategoriesAsync();
    }

    public async Task HideCategoryAsync(CategoryItem item)
    {
        if (item.Category is not { } category) return;
        await _cat.UpdateCategoryAsync(category.Id, hidden: true);
        Categories.Remove(item);
        _status.Info($"Hidden: {item.Name}. Settings → Channels & Categories brings it back.");
    }

    private int _categoryTicket;

    private async Task LoadCategoriesAsync()
    {
        var ticket = ++_categoryTicket;
        // SQLite answers on the thread that asks: asked off the screen's thread, so that nothing on screen waits.
        var (provs, listed) = await Task.Run(async () =>
        {
            var on = (await _providers.AllAsync()).Where(p => p.Enabled && p.Loads(_kind)).ToList();
            var categories = new Dictionary<long, IReadOnlyList<Category>>();
            foreach (var p in on) categories[p.Id] = (await _cat.GetCategoriesAsync(p.Id, _kind)).ToList();
            return (on, categories);
        });
        if (ticket != _categoryTicket) return; // a later load has taken over: two must not add to one list
        var (shown, options) = PlaylistPick.Apply(provs, p => listed[p.Id].Count > 0, _settings.Current.ShownPlaylistId);
        provs = shown;
        PlaylistOptions = options;
        _only = options.FirstOrDefault(o => o.Chosen)?.Id;
        var keep = SelectedCategory?.Key;
        Categories.Clear();
        Categories.Add(new CategoryItem { Key = "continue", Name = "Continue watching", Icon = "▶" });
        Categories.Add(new CategoryItem { Key = "fav", Name = "Favourites", Icon = "★" });
        if (_settings.Current.ShowRecentlyAdded) Categories.Add(new CategoryItem { Key = "recent", Name = "Recently added", Icon = "✦" });
        if (_settings.Current.FavouritesPerPlaylist && provs.Count > 1) foreach (var fp in provs) Categories.Add(new CategoryItem { Key = "fav:" + fp.Id, Name = "Favourites · " + fp.Name, Icon = "★" });
        Categories.Add(new CategoryItem { Key = "all", Name = _kind == Kind.Movie ? "All Movies" : "All Series", Icon = "▦" });
        var multi = provs.Count > 1;
        // A Jellyfin library is named as such only where it sits beside categories that are not Jellyfin's; on its own the name says enough.
        var kinds = provs.Select(p => p.Type).ToList();
        foreach (var p in provs)
            foreach (var c in listed[p.Id]) // already in your order
            {
                var prefix = CategoryLabels.JellyfinPrefix(p.Type, kinds);
                Categories.Add(new CategoryItem { Key = "c" + c.Id, Prefix = prefix, Name = prefix + c.DisplayName, Icon = c.ParentalLock ? "🔒" : "", Count = c.Count, Category = c, ProviderName = multi ? p.Name : null });
            }
        NoContent = provs.Count == 0 || Categories.Count <= 3;
        // At the top: what is popular this week. Then the genres, above the playlists' own categories.
        if (!NoContent && _tmdb.TrendingOn) Categories.Insert(1, new CategoryItem { Key = "trending", Name = "Trending", Icon = "↗" });
        await ListHiddenAsync();
        SelectedCategory = Categories.FirstOrDefault(c => c.Key == keep) ?? Categories.FirstOrDefault(c => c.Key == "all");
        await AddGenresAsync();
        if (keep != null && SelectedCategory?.Key != keep && Categories.FirstOrDefault(c => c.Key == keep) is { } kept) SelectedCategory = kept;
        _tmdb.Kick();
    }

    private static string TmdbChoices(AppSettings s) => $"{s.TmdbKey}|{s.TmdbRatings}|{s.TmdbGenres}|{s.TmdbTrending}";

    /// <summary>Adds the genre categories that have something in them and are not listed yet; what is on screen stays.</summary>
    private async Task AddGenresAsync()
    {
        if (!_tmdb.GenresOn || NoContent) return;
        var present = await Task.Run(async () =>
        {
            await _tmdb.LoadAsync();
            var ids = new HashSet<int>();
            foreach (var title in await EverythingAsync()) ids.UnionWith(_tmdb.Genres(_kind, title.Name, title.Year));
            return ids;
        });
        var at = Categories.ToList().FindIndex(c => c.Key == "all") + 1;
        if (at == 0) return;
        foreach (var (id, name) in _kind == Kind.Movie ? TmdbGenres.Films : TmdbGenres.Series)
        {
            if (!present.Contains(id)) continue;
            var key = "genre:" + id;
            if (Categories.Any(c => c.Key == key)) at = Categories.ToList().FindIndex(c => c.Key == key) + 1;
            else Categories.Insert(at++, new CategoryItem { Key = key, Name = name, Icon = "◆" });
        }
    }

    private sealed record Named(object Model, string Name, int? Year);

    private async Task<List<Named>> EverythingAsync() => _kind == Kind.Movie
        ? (await _cat.GetMoviesAsync(null, _only, CatalogueRepository.VodSortKey.Added, limit: int.MaxValue)).Select(m => new Named(m, m.Name, m.Year)).ToList()
        : (await _cat.GetSeriesAsync(null, _only, CatalogueRepository.VodSortKey.Added, limit: int.MaxValue)).Select(s => new Named(s, s.Name, s.Year)).ToList();

    /// <summary>The titles of Trending or of a genre, newest added first (Trending: most popular first), each once.</summary>
    private async Task<List<object>> FromTmdbAsync(string key)
    {
        await _tmdb.LoadAsync();
        var trending = key == "trending" ? await _tmdb.TrendingAsync(_kind) : null;
        return await Task.Run(async () =>
        {
            var all = await EverythingAsync();
            IEnumerable<Named> found;
            if (trending != null) found = TmdbService.Trending(trending, all, t => (t.Name, t.Year));
            else { var genre = int.Parse(key["genre:".Length..]); found = all.Where(t => _tmdb.Genres(_kind, t.Name, t.Year).Contains(genre)); }
            var once = new HashSet<string>();
            return found.Where(t => once.Add(TitleYear.Key(t.Name, t.Year))).Take(5000).Select(t => t.Model).ToList();
        });
    }

    private VodItem Item(object model, bool favourite)
    {
        var item = new VodItem(model, favourite);
        item.Tmdb = _tmdb.Score(_kind, item.Name, item.Year);
        return item;
    }

    partial void OnSelectedCategoryChanged(CategoryItem? value) { if (value != null) _ = LoadItemsAsync(value); }
    // A category lists at most 5000 titles, so a search asks the database for matches instead of filtering what is already loaded
    // (the first 5000 of "All Series" left out most titles). Favourites and Continue Watching are short and are filtered here.
    partial void OnFilterChanged(string value)
    {
        if (SelectedCategory is { Key: not ("fav" or "continue" or "recent" or "trending" or "hidden") and not ['f', 'a', 'v', ':', ..] and not ['g', 'e', 'n', 'r', 'e', ':', ..] } cat) _ = LoadItemsAsync(cat);
        else Rebuild();
    }

    public VodSort SortOrder => _settings.Current.VodSort;
    public PosterSize PosterSize => _settings.Current.PosterSize;
    public void SetPosterSize(PosterSize size) => _settings.Update(s => s.PosterSize = size);
    private CatalogueRepository.VodSortKey RepoSort => Enum.Parse<CatalogueRepository.VodSortKey>(SortOrder.ToString());

    public void SetSort(VodSort sort) => _settings.Update(s => s.VodSort = sort);

    /// <summary>Lists what is on screen again, in the order now chosen.</summary>
    public void Resort() { if (SelectedCategory is { } category) _ = LoadItemsAsync(category); }

    /// <summary>The titles of one category, favourites or continue watching, for a row or the grid.</summary>
    public async Task<List<VodItem>> QueryAsync(CategoryItem cat)
    {
        var (list, favs, progress) = await Task.Run(() => TitlesAsync(cat));
        await _tmdb.LoadAsync();
        return list.Select(m => { var id = m is Movie mm ? mm.Id : ((Series)m).Id; var item = Item(m, favs.Contains(id)); item.Progress = progress.GetValueOrDefault(id); return item; }).ToList();
    }

    private async Task<(List<object> Titles, HashSet<long> Favourites, Dictionary<long, double> Progress)> TitlesAsync(CategoryItem cat)
    {
        var favs = await _user.GetFavouriteIdsAsync(_kind);
        var list = new List<object>();
        var progress = new Dictionary<long, double>();
        switch (cat.Key)
        {
            case "continue":
                var once = new HashSet<string>(); // a film in two playlists is listed once, where it was watched last
                foreach (var pr in await ContinuingAsync())
                {
                    if (progress.ContainsKey(pr.ItemId)) continue;
                    object? m = _kind == Kind.Movie ? await _cat.GetMovieAsync(pr.ItemId) : await _cat.GetSeriesByIdAsync(pr.ItemId);
                    if (m == null) continue;
                    if (!once.Add(TitleKey(m))) continue;
                    list.Add(m);
                    progress[pr.ItemId] = pr.DurationMs > 0 ? Math.Clamp((double)pr.PositionMs / pr.DurationMs, 0, 1) : 0;
                }
                break;
            case string fk when fk.StartsWith("fav:", StringComparison.Ordinal): { var pid = long.Parse(fk[4..]); list.AddRange(_kind == Kind.Movie ? (await _user.GetFavouriteMoviesAsync(pid)).Cast<object>() : (await _user.GetFavouriteSeriesAsync(pid)).Cast<object>()); break; }
            case "recent": list.AddRange(_kind == Kind.Movie ? (await _cat.GetMoviesAsync(null, _only, CatalogueRepository.VodSortKey.Added, limit: 30)).Cast<object>() : (await _cat.GetSeriesAsync(null, _only, CatalogueRepository.VodSortKey.Added, limit: 30)).Cast<object>()); break;
            case "fav": list.AddRange(_kind == Kind.Movie ? (await _user.GetFavouriteMoviesAsync(_only)).Cast<object>() : (await _user.GetFavouriteSeriesAsync(_only)).Cast<object>()); break;
            case "all": list.AddRange(_kind == Kind.Movie ? (await _cat.GetMoviesAsync(null, _only, RepoSort)).Cast<object>() : (await _cat.GetSeriesAsync(null, _only, RepoSort)).Cast<object>()); break;
            case "trending": case string g when g.StartsWith("genre:", StringComparison.Ordinal): list.AddRange(await FromTmdbAsync(cat.Key)); break;
            case "hidden": list.AddRange(await HiddenTitlesAsync()); break;
            default: list.AddRange(_kind == Kind.Movie ? (await _cat.GetMoviesAsync(cat.Category!.Id, null, RepoSort)).Cast<object>() : (await _cat.GetSeriesAsync(cat.Category!.Id, null, RepoSort)).Cast<object>()); break;
        }
        return (list, favs.ToHashSet(), progress);
    }

    /// <summary>False when a locked category may not be listed yet (no PIN prompt).</summary>
    public async Task<bool> CanShowAsync(CategoryItem cat) => cat.Category == null || !await _parental.NeedsPinAsync(cat.Category);

    /// <summary>Categories of films in the same group as <paramref name="item"/>, for "More like this".</summary>
    public CategoryItem? CategoryOf(VodItem item)
    {
        var id = item.Model is Movie m ? m.CategoryId : ((Series)item.Model).CategoryId;
        return Categories.FirstOrDefault(c => c.Category != null && c.Category.Id == id);
    }

    /// <summary>Fills in the plot and artwork of a film the playlist only listed.</summary>
    public async Task<Movie> DetailAsync(Movie movie)
    {
        if (movie.Plot != null) return movie;
        try { return await _sync.LoadMovieDetailAsync(movie); }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException) { return movie; }
    }

    public async Task<bool> IsMovieWatchedAsync() => Movie != null && (await _user.GetProgressAsync(Movie.ProviderId, Kind.Movie, Movie.Id))?.Completed == true;

    public async Task SetMovieWatchedAsync(bool watched)
    {
        if (Movie is not { } film) return;
        _play.MarkedByHand(film.ProviderId, Kind.Movie, film.Id, "", watched);
        await _user.SaveProgressAsync(new Progress { ProviderId = film.ProviderId, Kind = Kind.Movie, ItemId = film.Id, Completed = watched, UpdatedAt = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() });
        ResumeText = "";
        await MarkedAsync();
    }

    /// <summary>A title was marked on its page, or a server sent places: Continue watching is out of date.</summary>
    public event Action? ContinueChanged;

    private async Task MarkedAsync()
    {
        await RefreshProgressAsync();
        if (SelectedCategory is { Key: "continue" } open) await LoadItemsAsync(open); // the grid of it
        ContinueChanged?.Invoke();
    }

    /// <summary>Whether the open title has a place to carry on from, and so can be taken off Continue watching.</summary>
    public bool CanRemoveFromContinue => Movie != null ? ResumeText.Length > 0 : Episodes.Any(e => e.Progress > 0);

    public async Task RemoveFromContinueAsync()
    {
        object? open = (object?)Movie ?? Series;
        if (open == null) return;
        // The same title from another playlist too, or it would take this one's place in the list.
        foreach (var p in (await _user.GetContinueWatchingAsync(int.MaxValue)).Where(p => p.Kind == _kind))
        {
            object? m = _kind == Kind.Movie ? await _cat.GetMovieAsync(p.ItemId) : await _cat.GetSeriesByIdAsync(p.ItemId);
            if (m != null && TitleKey(m) == TitleKey(open)) await _user.RemoveFromContinueWatchingAsync(p.ProviderId, _kind, p.ItemId);
        }
        ResumeText = "";
        await MarkedAsync();
    }

    public async Task<bool> ToggleFavouriteItemAsync(VodItem item) => item.IsFavourite = await _user.ToggleFavouriteAsync(item.ProviderId, _kind, item.Id);

    // ---- Titles hidden one by one ----------------------------------------------------------------------------------

    /// <summary>Whether the film or series on show is one you hid.</summary>
    public bool DetailHidden => Movie?.Hidden ?? Series?.Hidden ?? false;

    /// <summary>Hides the film or series on show, or shows it again, and goes back to the list.</summary>
    public async Task SetDetailHiddenAsync(bool hidden)
    {
        object? open = (object?)Movie ?? Series;
        if (open == null) return;
        var item = new VodItem(open, DetailFavourite);
        CloseDetailCommand.Execute(null);
        await SetHiddenAsync(item, hidden);
    }

    /// <summary>
    /// Hides a film or series from every list but Hidden, or shows it again. It is taken off the list on screen where it stands,
    /// so that your place in a long list is kept.
    /// </summary>
    public async Task SetHiddenAsync(VodItem item, bool hidden)
    {
        await _cat.SetTitleHiddenAsync(_kind, item.Id, hidden);
        if (item.Model is Movie film) film.Hidden = hidden; else ((Series)item.Model).Hidden = hidden;
        _all.RemoveAll(x => x.Id == item.Id);
        _filtered.RemoveAll(x => x.Id == item.Id);
        if (Items.FirstOrDefault(x => x.Id == item.Id) is { } shown) { Items.Remove(shown); _shown--; }
        if (CategoryOf(item) is { } category) category.Count = Math.Max(0, category.Count + (hidden ? -1 : 1));
        await ListHiddenAsync();
        await RefreshProgressAsync();
        ContinueChanged?.Invoke();
        _status.Info(hidden ? $"Hidden: {item.Name}. It is listed under Hidden." : $"Shown again: {item.Name}");
    }

    /// <summary>The Hidden category, last in the list, is there only while something is in it.</summary>
    private async Task ListHiddenAsync()
    {
        var only = _only;
        var count = await Task.Run(async () => _kind == Kind.Movie ? (await _cat.GetHiddenMoviesAsync(only)).Count : (await _cat.GetHiddenSeriesAsync(only)).Count);
        var listed = Categories.FirstOrDefault(c => c.Key == "hidden");
        if (count > 0)
        {
            if (listed == null) Categories.Add(new CategoryItem { Key = "hidden", Name = "Hidden", Icon = "⊘", Count = count });
            else listed.Count = count;
        }
        else if (listed != null)
        {
            var open = SelectedCategory?.Key == "hidden";
            Categories.Remove(listed);
            if (open) SelectedCategory = Categories.FirstOrDefault(c => c.Key == "all");
        }
    }

    private async Task<IEnumerable<object>> HiddenTitlesAsync() => _kind == Kind.Movie
        ? await _cat.GetHiddenMoviesAsync(_only)
        : await _cat.GetHiddenSeriesAsync(_only);

    /// <summary>
    /// A Stalker portal is imported as categories and the first page of each. Opening a category fetches the rest of it, in the background,
    /// and shows it when it arrives. Nothing happens for other kinds of playlist, or a category already filled this session.
    /// </summary>
    private async Task FillAsync(CategoryItem cat)
    {
        try
        {
            var added = await _sync.FillCategoryAsync(cat.Category!, new Progress<string>(m => _status.Info(m)));
            if (added && SelectedCategory?.Key == cat.Key) await LoadItemsAsync(cat);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException or Tellie.Core.Stalker.StalkerException)
        { _status.Error($"Could not load the rest of {cat.Name}: {ex.Message}"); }
    }

    private async Task LoadItemsAsync(CategoryItem cat)
    {
        var ticket = ++_ticket;
        Loading = true;
        try
        {
            if (cat.Category != null && await _parental.NeedsPinAsync(cat.Category) && !_parental.RequestUnlock($"\"{cat.Name}\" is locked."))
            { _all = new(); Rebuild(); EmptyText = "This category is locked."; return; }
            if (cat.Category != null) _ = FillAsync(cat);
            var filter = Filter;
            var (favs, list) = await Task.Run(async () =>
            {
                var favourites = await _user.GetFavouriteIdsAsync(_kind);
                var list = new List<object>();
                switch (cat.Key)
                {
                    case "continue":
                        foreach (var pr in await ContinuingAsync())
                        {
                            object? m = _kind == Kind.Movie ? await _cat.GetMovieAsync(pr.ItemId) : await _cat.GetSeriesByIdAsync(pr.ItemId);
                            if (m != null && !list.Any(x => TitleKey(x) == TitleKey(m))) list.Add(m);
                        }
                        break;
                    case string fk when fk.StartsWith("fav:", StringComparison.Ordinal): { var pid = long.Parse(fk[4..]); list.AddRange(_kind == Kind.Movie ? (await _user.GetFavouriteMoviesAsync(pid)).Cast<object>() : (await _user.GetFavouriteSeriesAsync(pid)).Cast<object>()); break; }
                    case "recent": list.AddRange(_kind == Kind.Movie ? (await _cat.GetMoviesAsync(null, _only, CatalogueRepository.VodSortKey.Added, limit: 30)).Cast<object>() : (await _cat.GetSeriesAsync(null, _only, CatalogueRepository.VodSortKey.Added, limit: 30)).Cast<object>()); break;
                    case "fav": list.AddRange(_kind == Kind.Movie ? (await _user.GetFavouriteMoviesAsync(_only)).Cast<object>() : (await _user.GetFavouriteSeriesAsync(_only)).Cast<object>()); break;
                    case "all": list.AddRange(_kind == Kind.Movie ? (await _cat.GetMoviesAsync(null, _only, RepoSort, name: filter)).Cast<object>() : (await _cat.GetSeriesAsync(null, _only, RepoSort, name: filter)).Cast<object>()); break;
                    case "trending": case string g when g.StartsWith("genre:", StringComparison.Ordinal): list.AddRange(await FromTmdbAsync(cat.Key)); break;
                    case "hidden": list.AddRange(await HiddenTitlesAsync()); break;
                    default: list.AddRange(_kind == Kind.Movie ? (await _cat.GetMoviesAsync(cat.Category!.Id, null, RepoSort, name: filter)).Cast<object>() : (await _cat.GetSeriesAsync(cat.Category!.Id, null, RepoSort, name: filter)).Cast<object>()); break;
                }
                return (favourites, list);
            });
            if (ticket != _ticket) return;
            await _tmdb.LoadAsync();
            _all = list.Select(m => Item(m, favs.Contains(m is Movie mm ? mm.Id : ((Series)m).Id))).ToList();
            EmptyText = _all.Count == 0 ? cat.Key switch { "continue" => "Nothing to continue yet.", "recent" => "Nothing added yet.", "fav" => "No favourites yet.", "hidden" => "Nothing is hidden.", _ => "Nothing here." } : "";
            Rebuild();
            if (cat.Key == "continue") _ = FillProgressAsync(_all);
        }
        finally { if (ticket == _ticket) Loading = false; }
    }

    private async Task FillProgressAsync(List<VodItem> items)
    {
        var cont = (await _user.GetContinueWatchingAsync()).Where(p => p.Kind == _kind).ToList();
        foreach (var it in items)
        {
            var p = cont.FirstOrDefault(c => c.ItemId == it.Id);
            if (p is { DurationMs: > 0 }) it.Progress = Math.Clamp((double)p.PositionMs / p.DurationMs, 0, 1);
        }
    }

    private void Rebuild()
    {
        var f = Filter.Trim();
        var src = f.Length == 0 ? _all : _all.Where(i => i.Name.Contains(f, StringComparison.CurrentCultureIgnoreCase)).ToList();
        _filtered = src;
        _shown = Math.Min(PageSize, src.Count);
        Items.Clear();
        foreach (var i in src.Take(_shown)) Items.Add(i);
        CanShowMore = src.Count > _shown;
    }
    private List<VodItem> _filtered = new();

    [RelayCommand]
    private void ShowMore()
    {
        var next = Math.Min(_filtered.Count, _shown + PageSize);
        foreach (var i in _filtered.Skip(_shown).Take(next - _shown)) Items.Add(i);
        _shown = next; CanShowMore = _filtered.Count > _shown;
    }

    private static string TitleKey(object m) => m is Movie film ? TitleYear.Key(film.Name, film.Year) : TitleYear.Key(((Series)m).Name, ((Series)m).Year);

    /// <summary>Who to show under the open film; null until that is known.</summary>
    public IReadOnlyList<CastMember>? People { get; private set; }

    private void SetPeople(IReadOnlyList<CastMember>? people) { People = people; OnPropertyChanged(nameof(People)); }

    /// <summary>TMDB is given a few seconds, apart from the rest of the page; then the provider's names have to do.</summary>
    private async Task LoadPeopleAsync(VodItem item, Movie movie)
    {
        IReadOnlyList<CastMember> found = [];
        if (_tmdb.CastOn && await _tmdb.MayBeSentAsync(Kind.Movie, movie.Id))
        {
            using var soon = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            found = await _tmdb.CastAsync(item.Name, movie.Year ?? item.Year, soon.Token);
        }
        if (ReferenceEquals(Selected, item) && DetailOpen) SetPeople(CastList.Show(found, movie.Cast)); // not for a page since left
    }

    /// <summary>The open title's trailer; null when there is none, or that is not known yet.</summary>
    public Trailer? Trailer { get; private set; }

    private void SetTrailer(Trailer? trailer) { Trailer = trailer; OnPropertyChanged(nameof(Trailer)); }

    /// <summary>The playlist's own trailer (provider or media server) first; else TMDB's, with the user's key.</summary>
    private async Task LoadTrailerAsync(VodItem item, long rowId, string remoteId, string? known)
    {
        using var soon = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var found = await _sync.TrailerAsync(_kind, item.ProviderId, remoteId, known, soon.Token);
        if (found == null && _tmdb.HasKey && await _tmdb.MayBeSentAsync(_kind, rowId) && await _tmdb.TrailerAsync(_kind, item.Name, item.Year, soon.Token) is { } url)
            found = new Trailer(url, IsFile: false);
        if (ReferenceEquals(Selected, item) && DetailOpen) SetTrailer(found); // not for a page since left
    }

    [RelayCommand]
    private async Task PlayTrailer()
    {
        if (Trailer is not { } trailer || Selected is not { } item) return;
        var title = Movie?.Name ?? Series?.Name ?? item.Name;
        if (!await _play.AllowVodAsync(Movie?.CategoryId ?? Series?.CategoryId, $"{(IsSeries ? "s" : "m")}:{item.Id}", title)) return;
        if (trailer.IsFile) { if (await _play.PlayTrailerAsync(trailer.Address, item.ProviderId, title)) _host.ShowFull(); return; }
        _play.QuietForTrailer();
        if (!WebPage.Open(trailer.Address)) _status.Error("Could not open the trailer. Is there a web browser on this computer?");
    }

    [RelayCommand]
    public async Task Open(VodItem? item)
    {
        if (item == null) return;
        Selected = item; DetailOpen = true; DetailLoading = true; Movie = null; Series = null; Episodes.Clear(); Seasons.Clear(); ResumeText = "";
        _ = _boxes?.ShareHistoryNowAsync(TimeSpan.FromSeconds(15)); // what was watched on another box; the page redraws when it lands
        DetailFavourite = item.IsFavourite;
        DetailScore = item.Tmdb;
        SetPeople(null);
        SetTrailer(null);
        try
        {
            if (_tmdb.RatingsOn && DetailScore == null)
            {
                using var soon = new CancellationTokenSource(TimeSpan.FromSeconds(3));
                await _tmdb.LookUpAsync(_kind, item.Name, item.Year, soon.Token);
                DetailScore = item.Tmdb = _tmdb.Score(_kind, item.Name, item.Year);
            }
            var on = (await _providers.AllAsync()).Where(p => p.Enabled).ToList();
            DetailPlaylist = on.Count > 1 ? on.FirstOrDefault(p => p.Id == item.ProviderId)?.Name : null;
            if (item.Model is Movie m)
            {
                Movie = m;
                if (m.Plot == null) { try { Movie = await _sync.LoadMovieDetailAsync(m); } catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException) { _status.Error("Could not load details: " + ex.Message); } }
                ResumeText = await MovieResumeAsync(m);
                _ = LoadPeopleAsync(item, Movie ?? m);
                _ = LoadTrailerAsync(item, m.Id, m.RemoteId, (Movie ?? m).Trailer);
            }
            else if (item.Model is Series s)
            {
                Series = s;
                List<Episode> eps = await _cat.GetEpisodesAsync(s.Id);
                if (eps.Count == 0)
                {
                    try { eps = await _sync.LoadEpisodesAsync(s); } catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException) { _status.Error("Could not load episodes: " + ex.Message); }
                }
                var prog = await _user.GetSeriesProgressAsync(s.ProviderId, s.Id);
                foreach (var e in eps.OrderBy(e => e.Season).ThenBy(e => e.Number))
                {
                    var ei = new EpisodeItem(e);
                    Apply(ei, prog.FirstOrDefault(x => x.Episode == e.RemoteId));
                    Episodes.Add(ei);
                }
                foreach (var n in eps.Select(e => e.Season).Distinct().OrderBy(n => n)) Seasons.Add(n);
                // Open on the season of the most recently watched episode, else the first.
                var last = prog.Where(p => p.Completed || p.PositionMs > 0).OrderByDescending(p => p.UpdatedAt).FirstOrDefault();
                var lastEp = last == null ? null : eps.FirstOrDefault(e => e.RemoteId == last.Episode);
                Season = lastEp?.Season ?? Seasons.FirstOrDefault();
                if (lastEp != null) ResumeText = $"Continue with S{lastEp.Season:00}E{lastEp.Number:00}";
                _ = LoadTrailerAsync(item, s.Id, s.RemoteId, s.Trailer);
            }
        }
        finally { DetailLoading = false; }
    }

    [RelayCommand] private void CloseDetail() => DetailOpen = false;

    /// <summary>Opens an item from elsewhere (a search result).</summary>
    public async Task OpenByIdAsync(long id)
    {
        object? model = _kind == Kind.Movie ? await _cat.GetMovieAsync(id) : await _cat.GetSeriesByIdAsync(id);
        if (model == null) return;
        var favs = await _user.GetFavouriteIdsAsync(_kind);
        await Open(new VodItem(model, favs.Contains(id)));
    }

    public IEnumerable<EpisodeItem> SeasonEpisodes => Episodes.Where(e => e.Episode.Season == Season);
    partial void OnSeasonChanged(int value) => OnPropertyChanged(nameof(SeasonEpisodes));

    [RelayCommand]
    private async Task PlayMovie()
    {
        if (Movie != null && await _play.PlayMovieAsync(Movie, resume: true)) _host.ShowFull();
    }

    [RelayCommand]
    private async Task PlayMovieFromStart()
    {
        if (Movie != null && await _play.PlayMovieAsync(Movie, resume: false)) _host.ShowFull();
    }

    [RelayCommand]
    private async Task PlayEpisode(EpisodeItem? e)
    {
        if (e == null || Series == null) return;
        if (await _play.PlayEpisodeAsync(Series, Episodes.Select(x => x.Episode).ToList(), e.Episode)) _host.ShowFull();
    }

    [RelayCommand]
    private async Task ContinueSeries()
    {
        if (Series == null || Episodes.Count == 0) return;
        var pick = NextEpisode ?? Episodes[0];
        await PlayEpisode(pick);
    }

    [RelayCommand]
    private async Task ToggleFavourite()
    {
        if (Selected == null) return;
        Selected.IsFavourite = DetailFavourite = await _user.ToggleFavouriteAsync(Selected.ProviderId, _kind, Selected.Id);
    }

    [RelayCommand]
    private async Task MarkWatched(EpisodeItem? e)
    {
        if (e == null || Series == null) return;
        var p = new Progress { ProviderId = Series.ProviderId, Kind = Kind.Series, ItemId = Series.Id, Episode = e.Episode.RemoteId, UpdatedAt = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() };
        if (e.Watched) { p.Completed = false; p.PositionMs = 0; } else { p.Completed = true; }
        _play.MarkedByHand(p.ProviderId, Kind.Series, p.ItemId, p.Episode, p.Completed);
        await _user.SaveProgressAsync(p);
        e.Watched = p.Completed; e.Progress = 0;
        await MarkedAsync();
    }
}
