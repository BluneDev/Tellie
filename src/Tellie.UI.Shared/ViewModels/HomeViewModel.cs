using Tellie.Core;
using Tellie.Core.Models;
using Tellie.Core.Settings;
using Tellie.Data;
using Tellie.App.Infrastructure;
using Tellie.App.Services;

namespace Tellie.App.ViewModels;

/// <param name="Choices">For a programme still to come: what can be done with it, offered in place of opening.</param>
public sealed record HomeCard(string Title, string Detail, string? Image, double Progress, Func<Task> Open,
    IReadOnlyList<(string Label, Func<Task> Run)>? Choices = null);

/// <param name="Posters">Tall pictures (films and series) rather than wide ones (channels and games).</param>
public sealed record HomeRow(string Title, bool Posters, IReadOnlyList<HomeCard> Cards);

/// <summary>The Home page: what is part watched, what is on and coming up on your favourite and recent channels, and today's sport.</summary>
public sealed class HomeViewModel : IReloadable, IHistoryAware
{
    private const int PerRow = 20;
    private readonly UserDataRepository _user;
    private readonly CatalogueRepository _cat;
    private readonly EpgRepository _epg;
    private readonly PlaybackService _play;
    private readonly IPlayerHost _host;
    private readonly SportsViewModel _sports;
    private readonly SettingsStore _settings;
    private readonly RecordingService _recordings;
    private readonly StatusService _status;
    private int _ticket;
    private readonly Tellie.Data.Services.MediaServerSync? _media;

    public HomeViewModel(UserDataRepository user, CatalogueRepository cat, EpgRepository epg, PlaybackService play, IPlayerHost host, SportsViewModel sports, SettingsStore settings,
        RecordingService recordings, StatusService status, Tellie.Data.Services.MediaServerSync? media = null)
    {
        _media = media;
        if (media != null) media.Changed += () => Ui.Post(() => { if (_ticket > 0) _ = ReloadAsync(); });
        _user = user; _cat = cat; _epg = epg; _play = play; _host = host; _sports = sports; _settings = settings; _recordings = recordings; _status = status;
        // Stopping what was on leaves a new place to carry on from.
        _play.NowPlayingChanged += np => { if (np == null && Loaded) Ui.Post(() => _ = ReloadAsync()); };
    }

    public IReadOnlyList<HomeRow> Rows { get; private set; } = Array.Empty<HomeRow>();
    public bool Loaded { get; private set; }
    public event Action? Changed;
    public event Action<Kind, long>? OpenVod;

    public Task HistoryChangedAsync() => Loaded ? ReloadAsync() : Task.CompletedTask;

    public async Task ReloadAsync()
    {
        var ticket = ++_ticket;
        _ = _media?.ImportResumeAsync();
        var rows = await Task.Run(OwnRowsAsync); // off the UI thread, which draws the page meanwhile
        if (ticket != _ticket) return;
        Show(rows);
        if (!_settings.Current.SportsTab || Off("sport")) return;
        // Sport comes from the internet, so the page does not wait for it.
        try
        {
            var games = (await _sports.FeaturedAsync())
                .Where(g => g.IsLive || g.Game.State == Core.Sports.GameState.Pre && g.Game.Start.LocalDateTime.Date == DateTime.Today)
                .Where(g => g.HasChannels).Take(PerRow)
                .Select(g => new HomeCard($"{g.Home} v {g.Away}", $"{g.When} · {g.League}", g.HomeLogo, 0, () => _sports.WatchCommand.ExecuteAsync(g))).ToList();
            if (ticket != _ticket || games.Count == 0) return;
            rows["sport"] = new HomeRow(HomeRows.Title("sport"), false, games);
            Show(rows);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException) { } // no connection: the page does without
    }

    private bool Off(string key) => _settings.Current.HiddenHomeRows.Contains(key);

    /// <summary>The rows that have something in them, in the order wanted.</summary>
    private void Show(IReadOnlyDictionary<string, HomeRow> rows)
    {
        Rows = HomeRows.Order(_settings.Current.HomeRowOrder).Where(k => !Off(k) && rows.ContainsKey(k)).Select(k => rows[k]).ToList();
        Loaded = true;
        Changed?.Invoke();
    }

    private async Task<Dictionary<string, HomeRow>> OwnRowsAsync()
    {
        var rows = new Dictionary<string, HomeRow>();
        void Add(string key, bool posters, IReadOnlyList<HomeCard> cards)
        {
            if (cards.Count > 0) rows[key] = new HomeRow(HomeRows.Title(key), posters, cards);
        }

        var watching = new List<HomeCard>();
        var once = new HashSet<string>();
        var seen = new HashSet<(Kind, long)>();
        foreach (var p in await _user.GetContinueWatchingAsync())
        {
            if (!seen.Add((p.Kind, p.ItemId))) continue;
            var (name, year, poster) = p.Kind == Kind.Movie
                ? await _cat.GetMovieAsync(p.ItemId) is { } m ? (Tellie.Core.Channels.VodTitles.Shown(m.Name), m.Year, m.Poster) : (null, null, null)
                : await _cat.GetSeriesByIdAsync(p.ItemId) is { } s ? (Tellie.Core.Channels.VodTitles.Shown(s.Name), s.Year, s.Poster) : (null, null, null);
            if (name == null || !once.Add(p.Kind + TitleYear.Key(name, year))) continue;
            var (kind, id) = (p.Kind, p.ItemId);
            watching.Add(new HomeCard(name, kind == Kind.Movie ? "Film" : "Series", poster, p.DurationMs > 0 ? Math.Clamp((double)p.PositionMs / p.DurationMs, 0, 1) : 0,
                () => { Ui.Post(() => OpenVod?.Invoke(kind, id)); return Task.CompletedTask; }));
        }
        Add("continue", true, watching.Take(PerRow).ToList());

        var favourites = (await _user.GetFavouriteChannelsAsync()).Take(PerRow).ToList();
        var recents = (await _user.GetRecentChannelsAsync(PerRow)).Take(PerRow).ToList();
        var theirs = favourites.Concat(recents).DistinctBy(c => c.Id).ToList();
        if (theirs.Count == 0) return rows;
        var now = DateTimeOffset.UtcNow;
        var evening = HomeRows.Evening(now, TimeZoneInfo.Local);
        var until = evening.Until > now.AddHours(1) ? evening.Until : now.AddHours(1);
        var guide = await _epg.GetProgrammesAsync(theirs.Select(c => c.Id).ToList(), now.AddHours(-1), until);

        IReadOnlyList<HomeCard> OnNow(List<Channel> channels) => channels.Select(c =>
        {
            var on = guide.TryGetValue(c.Id, out var list) ? list.FirstOrDefault(p => p.IsOn(now)) : null;
            var progress = on == null ? 0 : Math.Clamp((now - on.StartTime).TotalMilliseconds / Math.Max(1, (on.StopTime - on.StartTime).TotalMilliseconds), 0, 1);
            return new HomeCard(c.DisplayName, on?.Title ?? "", ChannelLogos.For(c), progress, () => WatchAsync(c));
        }).ToList();

        Add("favourites", false, OnNow(favourites));
        Add("recent", false, OnNow(recents));
        Add("soon", false, HomeRows.StartingIn(guide, theirs, now.AddSeconds(1), now.AddHours(1), PerRow).Select(x => Later(x.Channel, x.Programme)).ToList());
        var from = evening.From > now.AddHours(1) ? evening.From : now.AddHours(1);
        Add("tonight", false, HomeRows.StartingIn(guide, theirs, from, evening.Until, PerRow).Select(x => Later(x.Channel, x.Programme)).ToList());
        return rows;
    }

    private HomeCard Later(Channel c, Programme p)
    {
        var choices = new (string, Func<Task>)[]
        {
            ("Remind me", () => RemindAsync(c, p)),
            ("Record", () => RecordAsync(c, p)),
            ($"Watch {c.DisplayName} now", () => WatchAsync(c)),
        };
        return new HomeCard(p.Title, $"{p.StartTime.LocalDateTime:HH:mm} · {c.DisplayName}", ChannelLogos.For(c), 0, () => WatchAsync(c), choices);
    }

    private async Task RemindAsync(Channel c, Programme p)
    {
        await _user.AddReminderAsync(new Reminder { ChannelId = c.Id, ProgrammeStart = p.Start, Title = p.Title });
        _status.Info($"I will remind you when {p.Title} starts");
    }

    private async Task RecordAsync(Channel c, Programme p)
    {
        var r = await _recordings.ScheduleProgrammeAsync(c, p);
        _status.Info(await _recordings.ConflictAsync(r) ?? $"Scheduled: {p.Title} at {p.StartTime.LocalDateTime:ddd HH:mm}");
    }
    private async Task WatchAsync(Channel c)
    {
        if (await _play.PlayChannelAsync(c)) _host.ShowFull();
    }
}
