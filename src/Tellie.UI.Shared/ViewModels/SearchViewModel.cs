using Tellie.App.Infrastructure;
using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Tellie.App.Services;
using Tellie.Core.Models;
using Tellie.Core.Settings;
using Tellie.Data;

namespace Tellie.App.ViewModels;

public sealed partial class SearchResult : ObservableObject
{
    public string Group { get; init; } = "";
    public string Title { get; init; } = "";
    public string Detail { get; init; } = "";
    public string? Logo { get; init; }
    public string Badge { get; init; } = "";
    public object Target { get; init; } = null!;
    public Programme? Programme { get; init; }
}

public sealed partial class SearchViewModel : ObservableObject, ILeaveAware
{
    public void Left() => Query = "";

    private readonly SearchRepository _search;
    private readonly CatalogueRepository _cat;
    private readonly EpgRepository _epg;
    private readonly ChannelIndex _index;
    private readonly PlaybackService _play;
    private readonly IPlayerHost _host;
    private readonly ParentalService _parental;
    private readonly UserDataRepository _user;
    private readonly ProviderRepository _providers;
    private CancellationTokenSource? _cts;

    public ObservableCollection<SearchResult> Results { get; } = new();
    [ObservableProperty] private string _query = "";
    [ObservableProperty] private bool _includeChannels = true;
    [ObservableProperty] private bool _includeMovies = true;
    [ObservableProperty] private bool _includeSeries = true;
    [ObservableProperty] private bool _includeGuide = true;
    [ObservableProperty] private string _summary = "Type to search channels, movies, series and what is on.";
    [ObservableProperty] private bool _busy;
    /// <summary>Raised when a movie or series result is chosen; the shell then opens that page.</summary>
    public event Action<Kind, long>? OpenVod;

    public SearchViewModel(SearchRepository search, CatalogueRepository cat, EpgRepository epg, ChannelIndex index, PlaybackService play, IPlayerHost host, ParentalService parental, UserDataRepository user, ProviderRepository providers)
    { _search = search; _cat = cat; _epg = epg; _index = index; _play = play; _host = host; _parental = parental; _user = user; _providers = providers; }

    /// <summary>What a result stands for when it is favourited: the channel for a channel or a programme, the title for a film or series.</summary>
    private static (long Provider, Kind Kind, long Id)? FavouriteKey(SearchResult r) => r.Target switch
    {
        Channel c => (c.ProviderId, Kind.Live, c.Id),
        Movie m => (m.ProviderId, Kind.Movie, m.Id),
        Series s => (s.ProviderId, Kind.Series, s.Id),
        _ => null,
    };

    /// <summary>Null when the result cannot be a favourite.</summary>
    public async Task<bool?> IsFavouriteAsync(SearchResult r) =>
        FavouriteKey(r) is { } k ? await _user.IsFavouriteAsync(k.Provider, k.Kind, k.Id) : null;

    /// <summary>Adds or removes the favourite and returns the new state.</summary>
    public async Task<bool> ToggleFavouriteAsync(SearchResult r) =>
        FavouriteKey(r) is { } k && await _user.ToggleFavouriteAsync(k.Provider, k.Kind, k.Id);

    partial void OnQueryChanged(string value) => _ = RunAsync();
    partial void OnIncludeChannelsChanged(bool value) => _ = RunAsync();
    partial void OnIncludeMoviesChanged(bool value) => _ = RunAsync();
    partial void OnIncludeSeriesChanged(bool value) => _ = RunAsync();
    partial void OnIncludeGuideChanged(bool value) => _ = RunAsync();

    private async Task RunAsync()
    {
        _cts?.Cancel();
        var cts = _cts = new CancellationTokenSource();
        var q = Query.Trim();
        if (q.Length < 2) { Results.Clear(); Summary = q.Length == 0 ? "Type to search channels, movies, series and what is on." : "Keep typing…"; return; }
        try { await Task.Delay(250, cts.Token); } catch (OperationCanceledException) { return; }
        Busy = true;
        try
        {
            var kinds = new List<Kind>();
            if (IncludeChannels) kinds.Add(Kind.Live); if (IncludeMovies) kinds.Add(Kind.Movie); if (IncludeSeries) kinds.Add(Kind.Series);
            var hits = kinds.Count == 0 ? new List<SearchHit>() : await _search.SearchAsync(q, kinds, 120);
            var list = new List<SearchResult>();
            var chans = (await _index.AllAsync()).ToDictionary(c => c.Id);
            // With more than one playlist each result says which one it is from.
            var names = (await _providers.ListAsync()).ToDictionary(p => p.Id, p => p.Name);
            string From(string detail, long provider) => names.Count > 1 && names.TryGetValue(provider, out var n) ? (detail.Length > 0 ? detail + " · " : "") + n : detail;
            foreach (var h in hits)
            {
                if (cts.IsCancellationRequested) return;
                if (h.Kind == Kind.Live && chans.TryGetValue(h.ItemId, out var c))
                    list.Add(new SearchResult { Group = "Channels", Title = c.DisplayName, Detail = From(c.DisplayNumber is int num ? "Channel " + num : "", c.ProviderId), Logo = ChannelLogos.For(c), Badge = "LIVE", Target = c });
                else if (h.Kind == Kind.Movie && await _cat.GetMovieAsync(h.ItemId) is { } m)
                    list.Add(new SearchResult { Group = "Movies", Title = Tellie.Core.Channels.VodTitles.Shown(m.Name), Detail = From(TitleYear.Resolve(m.Year, m.Name)?.ToString() ?? "", m.ProviderId), Logo = m.Poster, Badge = "MOVIE", Target = m });
                else if (h.Kind == Kind.Series && await _cat.GetSeriesByIdAsync(h.ItemId) is { } s)
                    list.Add(new SearchResult { Group = "Series", Title = Tellie.Core.Channels.VodTitles.Shown(s.Name), Detail = From(TitleYear.Resolve(s.Year, s.Name)?.ToString() ?? "", s.ProviderId), Logo = s.Poster, Badge = "SERIES", Target = s });
            }
            if (IncludeGuide)
            {
                var now = DateTimeOffset.UtcNow;
                foreach (var p in await _epg.SearchProgrammesAsync(q, now.AddHours(-2), now.AddDays(7), 60))
                {
                    if (!chans.TryGetValue(p.ChannelId, out var ch) || ch.Hidden) continue;
                    var when = p.IsOn(now) ? "On now" : p.StartTime.LocalDateTime.ToString("ddd d MMM HH:mm");
                    list.Add(new SearchResult { Group = "On TV", Title = p.Title, Detail = $"{ch.DisplayName} · {when}", Logo = ChannelLogos.For(ch), Badge = p.IsOn(now) ? "NOW" : "LATER", Target = ch, Programme = p });
                }
            }
            if (cts.IsCancellationRequested) return;
            Results.Clear();
            foreach (var r in list) Results.Add(r);
            Summary = list.Count == 0 ? $"Nothing found for \"{q}\"." : $"{list.Count} result{(list.Count == 1 ? "" : "s")}";
        }
        finally { if (!cts.IsCancellationRequested) Busy = false; }
    }

    [RelayCommand]
    private async Task Open(SearchResult? r)
    {
        if (r == null) return;
        switch (r.Target)
        {
            case Channel c:
                if (r.Programme != null && r.Programme.StartTime > DateTimeOffset.UtcNow.AddMinutes(1)) { _host.Navigate("guide"); return; }
                if (await _play.PlayChannelAsync(c)) _host.ShowFull();
                break;
            case Movie m: OpenVod?.Invoke(Kind.Movie, m.Id); break;
            case Series s: OpenVod?.Invoke(Kind.Series, s.Id); break;
        }
    }
}
