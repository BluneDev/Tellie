using Tellie.Core.Models;
using Tellie.Core.Settings;
using Tellie.Data;
using Tellie.App.Infrastructure;
using Tellie.App.Services;

namespace Tellie.App.ViewModels;

public sealed record HomeCard(string Title, string Detail, string? Image, double Progress, Func<Task> Open);

/// <param name="Posters">Tall pictures (films and series) rather than wide ones (channels and games).</param>
public sealed record HomeRow(string Title, bool Posters, IReadOnlyList<HomeCard> Cards);

/// <summary>The Home page: what is part watched, what is on your favourite and recent channels, and today's sport.</summary>
public sealed class HomeViewModel : IReloadable
{
    private const int PerRow = 20;
    private readonly UserDataRepository _user;
    private readonly CatalogueRepository _cat;
    private readonly EpgRepository _epg;
    private readonly PlaybackService _play;
    private readonly IPlayerHost _host;
    private readonly SportsViewModel _sports;
    private readonly SettingsStore _settings;
    private int _ticket;

    public HomeViewModel(UserDataRepository user, CatalogueRepository cat, EpgRepository epg, PlaybackService play, IPlayerHost host, SportsViewModel sports, SettingsStore settings)
    {
        _user = user; _cat = cat; _epg = epg; _play = play; _host = host; _sports = sports; _settings = settings;
        // Stopping what was on leaves a new place to carry on from.
        _play.NowPlayingChanged += np => { if (np == null && Loaded) Ui.Post(() => _ = ReloadAsync()); };
    }

    public IReadOnlyList<HomeRow> Rows { get; private set; } = Array.Empty<HomeRow>();
    public bool Loaded { get; private set; }
    public event Action? Changed;
    public event Action<Kind, long>? OpenVod;

    public async Task ReloadAsync()
    {
        var ticket = ++_ticket;
        var rows = await Task.Run(OwnRowsAsync); // off the UI thread, which draws the page meanwhile
        if (ticket != _ticket) return;
        Show(rows);
        if (!_settings.Current.SportsTab) return;
        // Sport comes from the internet, so the page does not wait for it.
        try
        {
            var games = (await _sports.FeaturedAsync())
                .Where(g => g.IsLive || g.Game.State == Core.Sports.GameState.Pre && g.Game.Start.LocalDateTime.Date == DateTime.Today)
                .Where(g => g.HasChannels).Take(PerRow)
                .Select(g => new HomeCard($"{g.Home} v {g.Away}", $"{g.When} · {g.League}", g.HomeLogo, 0, () => _sports.WatchCommand.ExecuteAsync(g))).ToList();
            if (ticket != _ticket || games.Count == 0) return;
            var with = rows.ToList();
            with.Insert(with.Count > 0 && with[0].Posters ? 1 : 0, new HomeRow("Sport today", false, games));
            Show(with);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException) { } // no connection: the page does without
    }

    private void Show(IReadOnlyList<HomeRow> rows) { Rows = rows; Loaded = true; Changed?.Invoke(); }

    private async Task<List<HomeRow>> OwnRowsAsync()
    {
        var rows = new List<HomeRow>();
        var watching = new List<HomeCard>();
        var once = new HashSet<string>();
        var seen = new HashSet<(Kind, long)>();
        foreach (var p in await _user.GetContinueWatchingAsync())
        {
            if (!seen.Add((p.Kind, p.ItemId))) continue;
            var (name, year, poster) = p.Kind == Kind.Movie
                ? await _cat.GetMovieAsync(p.ItemId) is { } m ? (m.Name, m.Year, m.Poster) : (null, null, null)
                : await _cat.GetSeriesByIdAsync(p.ItemId) is { } s ? (s.Name, s.Year, s.Poster) : (null, null, null);
            if (name == null || !once.Add(p.Kind + TitleYear.Key(name, year))) continue;
            var (kind, id) = (p.Kind, p.ItemId);
            watching.Add(new HomeCard(name, kind == Kind.Movie ? "Film" : "Series", poster, p.DurationMs > 0 ? Math.Clamp((double)p.PositionMs / p.DurationMs, 0, 1) : 0,
                () => { Ui.Post(() => OpenVod?.Invoke(kind, id)); return Task.CompletedTask; }));
        }
        if (watching.Count > 0) rows.Add(new HomeRow("Continue Watching", true, watching.Take(PerRow).ToList()));
        await AddChannelsAsync(rows, "Favourite Channels", await _user.GetFavouriteChannelsAsync());
        await AddChannelsAsync(rows, "Recently Watched", await _user.GetRecentChannelsAsync(PerRow));
        return rows;
    }

    private async Task AddChannelsAsync(List<HomeRow> rows, string title, List<Channel> channels)
    {
        channels = channels.Take(PerRow).ToList();
        if (channels.Count == 0) return;
        var now = DateTimeOffset.UtcNow;
        var guide = await _epg.GetProgrammesAsync(channels.Select(c => c.Id).ToList(), now.AddHours(-1), now.AddHours(1));
        rows.Add(new HomeRow(title, false, channels.Select(c =>
        {
            var on = guide.TryGetValue(c.Id, out var list) ? list.FirstOrDefault(p => p.IsOn(now)) : null;
            var progress = on == null ? 0 : Math.Clamp((now - on.StartTime).TotalMilliseconds / Math.Max(1, (on.StopTime - on.StartTime).TotalMilliseconds), 0, 1);
            return new HomeCard(c.DisplayName, on?.Title ?? "", ChannelLogos.For(c), progress, () => WatchAsync(c));
        }).ToList()));
    }

    private async Task WatchAsync(Channel c)
    {
        if (await _play.PlayChannelAsync(c)) _host.ShowFull();
    }
}
