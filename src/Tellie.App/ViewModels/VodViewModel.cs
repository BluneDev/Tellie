using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Tellie.App.Infrastructure;
using Tellie.App.Services;
using Tellie.Core.Models;
using Tellie.Core.Settings;
using Tellie.Data;
using Tellie.Data.Services;

namespace Tellie.App.ViewModels;

public sealed partial class VodItem : ObservableObject
{
    public object Model { get; }
    public VodItem(object model, bool fav) { Model = model; _isFavourite = fav; }
    public long Id => Model is Movie m ? m.Id : ((Series)Model).Id;
    public long ProviderId => Model is Movie m ? m.ProviderId : ((Series)Model).ProviderId;
    public string Name => Model is Movie m ? m.Name : ((Series)Model).Name;
    public string? Poster => Model is Movie m ? m.Poster : ((Series)Model).Poster;
    public int? Year => Model is Movie m ? m.Year : ((Series)Model).Year;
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
    public string Label => $"S{Episode.Season:00}E{Episode.Number:00}";
    public string Title => string.IsNullOrWhiteSpace(Episode.Title) ? Label : Episode.Title;
    public string? Plot => Episode.Plot;
    public string? Thumb => Episode.Thumb;
    public string Duration => Episode.DurationSecs is > 0 ? $"{Episode.DurationSecs / 60} min" : "";
    [ObservableProperty] private double _progress;
    [ObservableProperty] private bool _watched;
}

public sealed partial class VodViewModel : ObservableObject, IReloadable
{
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
    private List<VodItem> _all = new();
    private int _shown;
    private int _ticket;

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
    [ObservableProperty] private bool _detailFavourite;

    public string Title => _kind == Kind.Movie ? "Movies" : "Series";
    public string PlayLabel => string.IsNullOrEmpty(ResumeText) ? "Play" : ResumeText;
    partial void OnResumeTextChanged(string value) => OnPropertyChanged(nameof(PlayLabel));
    public bool IsSeries => _kind == Kind.Series;

    public VodViewModel(Kind kind, CatalogueRepository cat, UserDataRepository user, ProviderCache providers, PlaylistSyncService sync, PlaybackService play,
        ParentalService parental, SettingsStore settings, StatusService status, IPlayerHost host)
    {
        _kind = kind; _cat = cat; _user = user; _providers = providers; _sync = sync; _play = play; _parental = parental; _settings = settings; _status = status; _host = host;
        _ = LoadCategoriesAsync();
    }

    public async Task ReloadAsync() => await LoadCategoriesAsync();

    /// <summary>Right-click on a category: takes it off the list.</summary>
    public async Task HideCategoryAsync(CategoryItem item)
    {
        if (item.Category is not { } category) return;
        await _cat.UpdateCategoryAsync(category.Id, hidden: true);
        Categories.Remove(item);
        _status.Info($"Hidden: {item.Name}. Settings → Channels & Categories brings it back.");
    }

    private async Task LoadCategoriesAsync()
    {
        var provs = (await _providers.AllAsync()).Where(p => p.Enabled && p.Loads(_kind)).ToList();
        var keep = SelectedCategory?.Key;
        Categories.Clear();
        Categories.Add(new CategoryItem { Key = "continue", Name = "Continue watching", Icon = "▶" });
        Categories.Add(new CategoryItem { Key = "fav", Name = "Favourites", Icon = "★" });
        Categories.Add(new CategoryItem { Key = "all", Name = _kind == Kind.Movie ? "All movies" : "All series", Icon = "▦" });
        var multi = provs.Count > 1;
        foreach (var p in provs)
            foreach (var c in (await _cat.GetCategoriesAsync(p.Id, _kind)).OrderByDescending(c => c.Pinned).ThenBy(c => c.SortOrder))
                Categories.Add(new CategoryItem { Key = "c" + c.Id, Name = c.Name, Icon = c.ParentalLock ? "🔒" : "", Count = c.Count, Category = c, ProviderName = multi ? p.Name : null });
        NoContent = provs.Count == 0 || Categories.Count <= 3;
        SelectedCategory = Categories.FirstOrDefault(c => c.Key == keep) ?? Categories.FirstOrDefault(c => c.Key == "all");
    }

    partial void OnSelectedCategoryChanged(CategoryItem? value) { if (value != null) _ = LoadItemsAsync(value); }
    partial void OnFilterChanged(string value) => Rebuild();

    public VodSort SortOrder => _settings.Current.VodSort;
    private CatalogueRepository.VodSortKey RepoSort => Enum.Parse<CatalogueRepository.VodSortKey>(SortOrder.ToString());

    public void SetSort(VodSort sort) => _settings.Update(s => s.VodSort = sort);

    /// <summary>Lists what is on screen again, in the order now chosen.</summary>
    public void Resort() { if (SelectedCategory is { } category) _ = LoadItemsAsync(category); }

    /// <summary>The titles of one category, favourites or continue watching, for a row or the grid.</summary>
    public async Task<List<VodItem>> QueryAsync(CategoryItem cat)
    {
        var favs = await _user.GetFavouriteIdsAsync(_kind);
        var list = new List<object>();
        var progress = new Dictionary<long, double>();
        switch (cat.Key)
        {
            case "continue":
                foreach (var pr in (await _user.GetContinueWatchingAsync()).Where(p => p.Kind == _kind))
                {
                    if (progress.ContainsKey(pr.ItemId)) continue;
                    object? m = _kind == Kind.Movie ? await _cat.GetMovieAsync(pr.ItemId) : await _cat.GetSeriesByIdAsync(pr.ItemId);
                    if (m == null) continue;
                    list.Add(m);
                    progress[pr.ItemId] = pr.DurationMs > 0 ? Math.Clamp((double)pr.PositionMs / pr.DurationMs, 0, 1) : 0;
                }
                break;
            case "fav": list.AddRange(_kind == Kind.Movie ? (await _user.GetFavouriteMoviesAsync()).Cast<object>() : (await _user.GetFavouriteSeriesAsync()).Cast<object>()); break;
            case "all": list.AddRange(_kind == Kind.Movie ? (await _cat.GetMoviesAsync(null, null, RepoSort)).Cast<object>() : (await _cat.GetSeriesAsync(null, null, RepoSort)).Cast<object>()); break;
            default: list.AddRange(_kind == Kind.Movie ? (await _cat.GetMoviesAsync(cat.Category!.Id, null, RepoSort)).Cast<object>() : (await _cat.GetSeriesAsync(cat.Category!.Id, null, RepoSort)).Cast<object>()); break;
        }
        return list.Select(m => { var id = m is Movie mm ? mm.Id : ((Series)m).Id; return new VodItem(m, favs.Contains(id)) { Progress = progress.GetValueOrDefault(id) }; }).ToList();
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
        if (Movie == null) return;
        await _user.SaveProgressAsync(new Progress { ProviderId = Movie.ProviderId, Kind = Kind.Movie, ItemId = Movie.Id, Completed = watched, UpdatedAt = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() });
        ResumeText = "";
    }

    public async Task<bool> ToggleFavouriteItemAsync(VodItem item) => item.IsFavourite = await _user.ToggleFavouriteAsync(item.ProviderId, _kind, item.Id);

    private async Task LoadItemsAsync(CategoryItem cat)
    {
        var ticket = ++_ticket;
        Loading = true;
        try
        {
            if (cat.Category != null && await _parental.NeedsPinAsync(cat.Category) && !_parental.RequestUnlock($"\"{cat.Name}\" is locked."))
            { _all = new(); Rebuild(); EmptyText = "This category is locked."; return; }
            var favs = await _user.GetFavouriteIdsAsync(_kind);
            var list = new List<object>();
            switch (cat.Key)
            {
                case "continue":
                    foreach (var pr in (await _user.GetContinueWatchingAsync()).Where(p => p.Kind == _kind))
                    {
                        object? m = _kind == Kind.Movie ? await _cat.GetMovieAsync(pr.ItemId) : await _cat.GetSeriesByIdAsync(pr.ItemId);
                        if (m != null && !list.Any(x => ReferenceEquals(x, m))) list.Add(m);
                    }
                    break;
                case "fav": list.AddRange(_kind == Kind.Movie ? (await _user.GetFavouriteMoviesAsync()).Cast<object>() : (await _user.GetFavouriteSeriesAsync()).Cast<object>()); break;
                case "all": list.AddRange(_kind == Kind.Movie ? (await _cat.GetMoviesAsync(null, null, RepoSort)).Cast<object>() : (await _cat.GetSeriesAsync(null, null, RepoSort)).Cast<object>()); break;
                default: list.AddRange(_kind == Kind.Movie ? (await _cat.GetMoviesAsync(cat.Category!.Id, null, RepoSort)).Cast<object>() : (await _cat.GetSeriesAsync(cat.Category!.Id, null, RepoSort)).Cast<object>()); break;
            }
            if (ticket != _ticket) return;
            _all = list.Select(m => new VodItem(m, favs.Contains(m is Movie mm ? mm.Id : ((Series)m).Id))).ToList();
            EmptyText = _all.Count == 0 ? cat.Key switch { "continue" => "Nothing to continue yet.", "fav" => "No favourites yet.", _ => "Nothing here." } : "";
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

    [RelayCommand]
    public async Task Open(VodItem? item)
    {
        if (item == null) return;
        Selected = item; DetailOpen = true; DetailLoading = true; Movie = null; Series = null; Episodes.Clear(); Seasons.Clear(); ResumeText = "";
        DetailFavourite = item.IsFavourite;
        try
        {
            if (item.Model is Movie m)
            {
                Movie = m;
                if (m.Plot == null) { try { Movie = await _sync.LoadMovieDetailAsync(m); } catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException) { _status.Error("Could not load details: " + ex.Message); } }
                var p = await _user.GetProgressAsync(m.ProviderId, Kind.Movie, m.Id);
                ResumeText = p is { Completed: false, PositionMs: > 10_000 } ? $"Resume from {TimeSpan.FromMilliseconds(p.PositionMs):h\\:mm\\:ss}" : "";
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
                    var pr = prog.FirstOrDefault(x => x.Episode == e.RemoteId);
                    if (pr != null) { ei.Watched = pr.Completed; if (pr.DurationMs > 0 && !pr.Completed) ei.Progress = Math.Clamp((double)pr.PositionMs / pr.DurationMs, 0, 1); }
                    Episodes.Add(ei);
                }
                foreach (var n in eps.Select(e => e.Season).Distinct().OrderBy(n => n)) Seasons.Add(n);
                // Open on the season of the most recently watched episode, else the first.
                var last = prog.OrderByDescending(p => p.UpdatedAt).FirstOrDefault();
                var lastEp = last == null ? null : eps.FirstOrDefault(e => e.RemoteId == last.Episode);
                Season = lastEp?.Season ?? Seasons.FirstOrDefault();
                if (lastEp != null) ResumeText = $"Continue with S{lastEp.Season:00}E{lastEp.Number:00}";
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
        var pick = Episodes.FirstOrDefault(e => e.Progress > 0 && !e.Watched) ?? Episodes.FirstOrDefault(e => !e.Watched) ?? Episodes[0];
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
        await _user.SaveProgressAsync(p);
        e.Watched = p.Completed; e.Progress = 0;
    }
}
