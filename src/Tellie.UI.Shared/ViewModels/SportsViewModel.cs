using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Tellie.App.Infrastructure;
using Tellie.App.Services;
using Tellie.Core.Models;
using Tellie.Core.Settings;
using Tellie.Core.Sports;
using Tellie.Data;

namespace Tellie.App.ViewModels;

public sealed partial class GameItem : ObservableObject
{
    public Game Game { get; }
    private readonly bool _spoilerFree;
    public GameItem(Game g, bool spoilerFree, IReadOnlyList<Channel> channels, bool homeFav, bool awayFav, bool guessed = false)
    { Game = g; _spoilerFree = spoilerFree; Channels = channels; ChannelsAreGuesses = guessed; HomeFavourite = homeFav; AwayFavourite = awayFav; _scoreHidden = spoilerFree && g.State != GameState.Pre; }
    public IReadOnlyList<Channel> Channels { get; }
    /// <summary>Matched only on the broadcaster's name, which is the American one.</summary>
    public bool ChannelsAreGuesses { get; }
    public bool HomeFavourite { get; }
    public bool AwayFavourite { get; }
    public string Home => Game.Home.Name;
    public string Away => Game.Away.Name;
    public string? HomeLogo => Game.Home.Logo;
    public string? AwayLogo => Game.Away.Logo;
    public string League => Game.LeagueName;
    public bool IsLive => Game.IsLive;
    public string When => Game.State switch
    {
        GameState.Pre => Game.Start.LocalDateTime.ToString("ddd d MMM HH:mm"),
        GameState.In => Game.StatusText,
        _ => "Full time",
    };
    public string Venue => Game.Venue ?? "";
    public string Broadcasts => Game.Broadcasts.Count == 0 ? "" : "On " + string.Join(", ", Game.Broadcasts);
    public bool HasChannels => Channels.Count > 0;
    public string ChannelsText => Channels.Count == 0 ? "" : string.Join(" · ", Channels.Take(3).Select(c => c.DisplayName)) + (Channels.Count > 3 ? $" +{Channels.Count - 3}" : "");
    [ObservableProperty] private bool _scoreHidden;
    public string HomeScore => ScoreHidden ? "–" : Game.Home.Score ?? "";
    public string AwayScore => ScoreHidden ? "–" : Game.Away.Score ?? "";
    public bool CanRemind => Game.State == GameState.Pre && Game.Start > DateTimeOffset.UtcNow;
    partial void OnScoreHiddenChanged(bool value) { OnPropertyChanged(nameof(HomeScore)); OnPropertyChanged(nameof(AwayScore)); }
}

/// <summary>Everything the home page shows about one followed team.</summary>
public sealed record TeamPage(string Team, League? League, IReadOnlyList<StandingRow> Table, StandingRow? Row, TeamInfo Info,
    IReadOnlyList<GameItem> Upcoming, IReadOnlyList<GameItem> Results, string Form);

public sealed class DayChoice { public int Offset { get; init; } public string Label { get; init; } = ""; }

/// <summary>SportsHub: which competitions and teams are followed, the games on a day, and the channels showing them.</summary>
public sealed partial class SportsViewModel : ObservableObject, ILeaveAware
{
    /// <summary>Another page was chosen: the screen forgets what was typed in Find a team.</summary>
    public event Action? LeftPage;
    public void Left() => LeftPage?.Invoke();

    private readonly EspnClient _espn;
    private readonly ChannelIndex _index;
    private readonly EpgRepository _epg;
    private readonly CatalogueRepository _cat;
    private readonly UserDataRepository _user;
    private readonly PlaybackService _play;
    private readonly SettingsStore _settings;
    private readonly StatusService _status;
    private readonly IPlayerHost _host;

    public List<DayChoice> Days { get; } = new();
    public IReadOnlyList<string> Sports { get; } = EspnClient.Leagues.Select(l => l.Sport).Distinct().OrderBy(s => s, StringComparer.CurrentCultureIgnoreCase).ToList(); // A to Z
    [ObservableProperty] private string _sport = "";
    [ObservableProperty] private DayChoice _day;
    [ObservableProperty] private bool _onlyFavourites;

    /// <summary>A setting that changes what is shown was altered.</summary>
    public event Action? Changed;

    public SportsViewModel(EspnClient espn, ChannelIndex index, CatalogueRepository cat, EpgRepository epg, UserDataRepository user, PlaybackService play, SettingsStore settings, StatusService status, IPlayerHost host)
    {
        _espn = espn; _index = index; _cat = cat; _epg = epg; _user = user; _play = play; _settings = settings; _status = status; _host = host;
        foreach (var d in new[] { -1, 0, 1, 2, 3, 4, 5 })
            Days.Add(new DayChoice { Offset = d, Label = d == 0 ? "Today" : d == 1 ? "Tomorrow" : d == -1 ? "Yesterday" : DateTime.Today.AddDays(d).ToString("ddd d/M") });
        _day = Days.First(d => d.Offset == 0);
        var first = EspnClient.Leagues.FirstOrDefault(IsFavouriteLeague);
        _sport = first?.Sport ?? EspnClient.Leagues[0].Sport;
        // Only a change to what this page shows redraws it: any other setting (a window moved, a channel remembered) would blank it for nothing.
        _seen = Signature();
        settings.Changed += _ => Ui.Post(() => { var now = Signature(); if (now == _seen) return; _seen = now; Changed?.Invoke(); });
    }

    private string _seen = "";

    /// <summary>The settings the SportsHub pages are drawn from, as one line to compare.</summary>
    private string Signature()
    {
        var s = _settings.Current;
        return string.Join("|", s.SpoilerFree, s.SportsReminders, s.SportsReminderMinutes, string.Join(",", s.SportsLeagueOrder), string.Join(",", s.SportsLeagues),
            string.Join(",", s.SportsTeams), string.Join(",", s.SportsTeamRefs.OrderBy(k => k.Key).Select(k => k.Key + "=" + k.Value)));
    }

    public bool SpoilerFree { get => _settings.Current.SpoilerFree; set => _settings.Update(s => s.SpoilerFree = value); }
    public bool SportsReminders { get => _settings.Current.SportsReminders; set => _settings.Update(s => s.SportsReminders = value); }
    public int SportsReminderMinutes { get => _settings.Current.SportsReminderMinutes; set => _settings.Update(s => s.SportsReminderMinutes = value); }
    public IReadOnlyList<string> Teams => _settings.Current.SportsTeams.ToList();

    public bool IsFavouriteLeague(League l) => _settings.Current.SportsLeagues.Contains(l.Key);
    public bool IsFavouriteTeam(string team) => _settings.Current.SportsTeams.Contains(team);

    /// <summary>The competitions of the chosen sport, followed ones first.</summary>
    public List<League> Leagues => LeagueOrder.Apply(EspnClient.Leagues.Where(l => l.Sport == Sport), _settings.Current.SportsLeagueOrder, IsFavouriteLeague);

    /// <summary>The person has dragged competitions into an order of their own.</summary>
    public bool HasLeagueOrder => _settings.Current.SportsLeagueOrder.Count > 0;

    /// <summary>Puts a competition at a new place in the list it is shown in. Every list of competitions follows the order saved here.</summary>
    public void MoveLeague(IReadOnlyList<League> shown, League league, int toIndex) =>
        _settings.Update(s => s.SportsLeagueOrder = LeagueOrder.Move(s.SportsLeagueOrder, shown.Select(l => l.Key).ToList(), league.Key, toIndex));

    /// <summary>What the games screen lists: the followed competitions of this sport, or all of it when none is followed.</summary>
    public List<League> GameLeagues
    {
        get
        {
            var all = Leagues;
            var followed = all.Where(IsFavouriteLeague).ToList();
            return followed.Count > 0 ? followed : all.Take(6).ToList();
        }
    }

    /// <summary>Developer aid for screenshots: read games.json and standings.json from here instead of the score service.</summary>
    public string? SampleFolder { get; set; }

    public string? ScoresProblem => SampleFolder == null ? _espn.Problem : null;

    /// <summary>Until disposed, what was received last time is used, so a page can be drawn before the service answers.</summary>
    public IDisposable? ServeSaved()
    {
        if (SampleFolder != null) return null;
        _quick.Value = true;
        return new Saved(_espn.ServeSaved(), _quick);
    }

    // While drawing from saved copies the channels are not looked up: searching a large guide takes seconds.
    private readonly AsyncLocal<bool> _quick = new();

    private sealed class Saved(IDisposable scores, AsyncLocal<bool> quick) : IDisposable
    {
        public void Dispose() { quick.Value = false; scores.Dispose(); }
    }

    public string SportOf(string team, GameItem? next) => SportFilter.SportOf(HomeSlug(team), next?.Game.LeagueKey);

    public async Task<List<GameItem>> GamesForAsync(League league)
    {
        var games = SampleFolder != null
            ? EspnClient.ParseScoreboard(await File.ReadAllTextAsync(Path.Combine(SampleFolder, "games.json")), league)
            : await _espn.GetGamesAsync(league, DateOnly.FromDateTime(DateTime.Today.AddDays(Day.Offset)));
        var channels = await ShownChannelsAsync();
        var items = new List<GameItem>();
        foreach (var g in games.OrderBy(g => g.IsLive ? 0 : 1).ThenBy(g => g.Start))
        {
            var home = IsFavouriteTeam(g.Home.Name); var away = IsFavouriteTeam(g.Away.Name);
            if (OnlyFavourites && !home && !away) continue;
            items.Add(Item(g, channels, Array.Empty<Channel>(), home, away));
        }
        return items;
    }

    public async Task<List<StandingRow>> StandingsForAsync(League league)
    {
        if (SampleFolder != null) return EspnClient.ParseStandings(await File.ReadAllTextAsync(Path.Combine(SampleFolder, "standings.json")));
        return league.Key == "racing/f1" ? await _espn.GetF1DriversAsync() : await _espn.GetStandingsAsync(league);
    }

    /// <summary>Every followed team with its next game, and the channels the guide or the broadcaster points to.</summary>
    public async Task<List<(string Team, GameItem? Game)>> NextGamesAsync(IReadOnlyList<string>? teams = null)
    {
        var asked = teams ?? Teams;
        var homes = asked.Select(HomeSlug).OfType<string>().ToList();
        var next = await _espn.GetNextGamesAsync(asked, _settings.Current.SportsLeagues, DateTimeOffset.Now, homeLeagues: homes);
        var channels = await ShownChannelsAsync();
        var result = new List<(string, GameItem?)>();
        foreach (var (team, game) in next)
        {
            if (game == null) { result.Add((team, null)); continue; }
            result.Add((team, Item(game, channels, await GuideChannelsAsync(game, channels), IsFavouriteTeam(game.Home.Name), IsFavouriteTeam(game.Away.Name))));
        }
        return result;
    }

    /// <summary>Competitions with a table worth showing; cups, tours and fight nights have none.</summary>
    public static bool HasTable(League l) => l.Key is not ("rugby-league/super-league" or "soccer/eng.fa" or "soccer/eng.league_cup" or "soccer/bra.copa_do_brazil" or "tennis/atp" or "tennis/wta" or "mma/ufc" or "golf/pga");

    private static readonly string[] DomesticFootball =
        { "soccer/eng.1", "soccer/eng.2", "soccer/eng.3", "soccer/eng.4", "soccer/eng.5", "soccer/sco.1", "soccer/sco.2", "soccer/esp.1", "soccer/ger.1", "soccer/ita.1", "soccer/fra.1", "soccer/usa.1", "soccer/bra.1", "soccer/bra.2" };

    /// <summary>The league a team plays in week to week, found by looking for it in the tables.</summary>
    private async Task<(League? League, List<StandingRow> Table)> HomeLeagueAsync(string team, string? nextLeague, League? from)
    {
        var followed = _settings.Current.SportsLeagues;
        var domestic = DomesticFootball.OrderByDescending(followed.Contains);
        var others = EspnClient.Leagues.Where(l => l.Sport != "Football").Select(l => l.Key).OrderByDescending(followed.Contains);
        // A game in another sport says where to look first.
        var keys = (nextLeague != null && !nextLeague.StartsWith("soccer/") ? new[] { nextLeague } : Array.Empty<string>())
            .Concat(domestic).Concat(others).Concat(from == null ? Array.Empty<string>() : new[] { from.Key });
        // A team found by searching says where it plays, so look there first.
        if (HomeSlug(team) is { } home) keys = keys.Prepend(EspnClient.LeagueFor(home).Key);
        foreach (var league in keys.Distinct().Select(EspnClient.LeagueFor).Where(HasTable))
        {
            var table = await StandingsForAsync(league);
            if (table.Any(r => r.Team == team)) return (league, table);
        }
        return (null, new());
    }

    /// <param name="from">The table the team was picked from, for one that plays in no league listed here.</param>
    public async Task<TeamPage> TeamPageAsync(string team, GameItem? next, League? from = null)
    {
        var (league, table) = await HomeLeagueAsync(team, next?.Game.LeagueKey, from);
        var row = table.FirstOrDefault(r => r.Team == team);
        if (league == null || row == null || row.Id.Length == 0)
            return new TeamPage(team, league, table, row, TeamInfo.None, Array.Empty<GameItem>(), Array.Empty<GameItem>(), "");

        var info = _espn.GetTeamAsync(league, row.Id);
        var played = _espn.GetScheduleAsync(league, row.Id, upcoming: false);
        var ahead = _espn.GetScheduleAsync(league, row.Id, upcoming: true);
        await Task.WhenAll(info, played, ahead);

        var channels = await ShownChannelsAsync();
        GameItem Plain(Game g) => Item(g, channels, Array.Empty<Channel>(), IsFavouriteTeam(g.Home.Name), IsFavouriteTeam(g.Away.Name));
        var upcoming = ahead.Result.Where(g => g.State == GameState.Pre && g.Id != next?.Game.Id && g.Start > (next?.Game.Start ?? DateTimeOffset.Now))
            .OrderBy(g => g.Start).Take(4).Select(Plain).ToList();
        var results = played.Result.Where(g => g.State == GameState.Post).OrderByDescending(g => g.Start).Take(5).Select(Plain).ToList();
        return new TeamPage(team, league, table, row, info.Result, upcoming, results, TeamForm.Of(team, played.Result));
    }

    /// <summary>The games worth a look today and over the next three days, in the chosen sport.</summary>
    public async Task<List<GameItem>> FeaturedAsync()
    {
        var leagues = SportFilter.Featured(Sport, _settings.Current.SportsLeagues);
        var today = DateOnly.FromDateTime(DateTime.Today);
        var months = new[] { today, today.AddDays(3) }.Select(d => new DateOnly(d.Year, d.Month, 1)).Distinct().ToList();
        var games = Task.WhenAll(leagues.SelectMany(l => months.Select(m => _espn.GetMonthAsync(l, m))));
        var tables = Task.WhenAll(leagues.Where(HasTable).Select(StandingsForAsync));
        await Task.WhenAll(games, tables);

        var places = new Dictionary<string, int>();
        foreach (var r in tables.Result.SelectMany(t => t)) places.TryAdd(r.Team, r.Rank);
        var picked = FeaturedGames.Pick(games.Result.SelectMany(g => g), places, Teams, DateTimeOffset.Now);

        var channels = await ShownChannelsAsync();
        var items = new List<GameItem>();
        foreach (var g in picked)
            items.Add(Item(g, channels, await GuideChannelsAsync(g, channels), IsFavouriteTeam(g.Home.Name), IsFavouriteTeam(g.Away.Name)));
        return items;
    }

    public List<League> FollowedLeagues => LeagueOrder.Apply(EspnClient.Leagues, _settings.Current.SportsLeagueOrder, IsFavouriteLeague).Where(IsFavouriteLeague).ToList();

    /// <summary>The fixtures of these competitions over the next fortnight.</summary>
    public async Task<List<GameItem>> UpcomingAsync(IReadOnlyList<League> leagues)
    {
        var today = DateOnly.FromDateTime(DateTime.Today);
        var months = new[] { today, today.AddDays(UpcomingGames.Days) }.Select(d => new DateOnly(d.Year, d.Month, 1)).Distinct().ToList();
        var games = await Task.WhenAll(leagues.SelectMany(l => months.Select(m => _espn.GetMonthAsync(l, m))));
        var picked = UpcomingGames.Pick(games.SelectMany(g => g), DateTimeOffset.Now)
            .Where(g => !OnlyFavourites || IsFavouriteTeam(g.Home.Name) || IsFavouriteTeam(g.Away.Name)).ToList();

        var channels = await ShownChannelsAsync();
        // The guide only reaches a few days ahead, and searching it is slow, so only the nearest games ask it.
        var near = picked.Where(g => g.Start < DateTimeOffset.Now.AddDays(2)).Take(20).ToList();
        var gate = new SemaphoreSlim(3);
        var looked = await Task.WhenAll(near.Select(async g =>
        {
            await gate.WaitAsync();
            try { return (g.Id, Found: await GuideChannelsAsync(g, channels)); } finally { gate.Release(); }
        }));
        var guide = looked.ToDictionary(x => x.Id, x => x.Found);
        return await Task.Run(() => picked
            .Select(g => Item(g, channels, guide.GetValueOrDefault(g.Id) ?? Array.Empty<Channel>(), IsFavouriteTeam(g.Home.Name), IsFavouriteTeam(g.Away.Name)))
            .ToList());
    }

    /// <summary>The channels in the categories that are switched on.</summary>
    private async Task<List<Channel>> ShownChannelsAsync()
    {
        if (_quick.Value) return new();
        var categories = await _cat.GetCategoriesAsync(null, Kind.Live, includeHidden: true);
        var off = categories.Where(c => c.Hidden).Select(c => c.Id).ToHashSet();
        var names = categories.ToDictionary(c => c.Id, c => c.Name);
        var all = (await _index.AllAsync()).Where(c => !c.Hidden && c.MergedInto == null
            && SportsChannelMatcher.Watchable(c.Name, c.CategoryId is long at && names.TryGetValue(at, out var category) ? category : null)).ToList();
        bool IsOff(Channel c) => c.CategoryId is long id && off.Contains(id);
        // Event channels in categories that are switched off ("US Peacock PPV") are the last resort for a game nothing else carries.
        _off = all.Where(c => IsOff(c) && SportsChannelMatcher.IsFixtureName(c.Name)).ToList();
        return all.Where(c => !IsOff(c)).ToList();
    }

    private List<Channel> _off = new();

    /// <summary>Club channels and guide entries are trusted; then a channel made for this fixture, even from a category that is off; the broadcaster's name last.</summary>
    private GameItem Item(Game game, IReadOnlyList<Channel> channels, IEnumerable<Channel> fromGuide, bool homeFav, bool awayFav)
    {
        var on = SportsChannelMatcher.ByClubName(game, channels).Concat(fromGuide).DistinctBy(c => c.Id).ToList();
        var guessed = on.Count == 0;
        if (guessed) on = SportsChannelMatcher.ByFixtureName(game, _off).ToList();
        if (on.Count == 0 && guessed) on = SportsChannelMatcher.ByBroadcast(game, channels).ToList();
        if (SportsChannelMatcher.IsOver(game, DateTimeOffset.Now)) on.Clear();
        return new GameItem(game, SpoilerFree, SportsChannelMatcher.BestFew(on), homeFav, awayFav, guessed && on.Count > 0);
    }

    /// <summary>Channels whose guide has a programme naming both teams around kick-off. The guide only reaches a few days ahead.</summary>
    private async Task<IEnumerable<Channel>> GuideChannelsAsync(Game game, IReadOnlyList<Channel> channels)
    {
        if (channels.Count == 0) return Array.Empty<Channel>(); // nothing to point to, so no need to search
        // Searching the guide is the slow part of a page of fixtures; the answer for a game does not change within minutes.
        var key = game.Id + "|" + game.Start.ToUnixTimeSeconds();
        if (_guideSeen.TryGetValue(key, out var seen) && DateTime.UtcNow - seen.At < TimeSpan.FromMinutes(10)) return seen.Found;
        var found = (await SearchGuideAsync(game, channels)).ToList();
        _guideSeen[key] = (DateTime.UtcNow, found);
        return found;
    }

    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, (DateTime At, List<Channel> Found)> _guideSeen = new();

    private async Task<IEnumerable<Channel>> SearchGuideAsync(Game game, IReadOnlyList<Channel> channels)
    {
        // Without the three-letter codes: "SHE" is also inside plenty of ordinary words.
        var names = game with { Home = game.Home with { Abbrev = "" }, Away = game.Away with { Abbrev = "" } };
        // Off the screen's thread: the guide is large and SQLite does its reading where it is called.
        // Title and description both: a channel's entry may be only "Live EFL", with the teams in the description.
        var keys = SportsChannelMatcher.SearchKeys(game);
        var programmes = await Task.Run(() => _epg.SearchProgrammesContainingAllAsync(keys, game.Start.AddMinutes(-15), game.Start.AddMinutes(90), 300));
        var ids = programmes.Where(p => SportsChannelMatcher.ProgrammeMatches(names, p.Title, p.Desc)).Select(p => p.ChannelId).ToHashSet();
        return channels.Where(c => ids.Contains(c.Id));
    }

    [RelayCommand]
    private async Task WatchChannel(Channel? c)
    {
        if (c != null && await _play.PlayChannelAsync(c)) _host.ShowFull();
    }

    [RelayCommand]
    private async Task Watch(GameItem? g)
    {
        if (g == null) return;
        if (g.Channels.Count == 0) { _status.Info("None of your channels shows this game. Check the broadcaster in the TV guide."); return; }
        await WatchChannel(g.Channels.FirstOrDefault(c => !c.IsDrm) ?? g.Channels[0]);
    }

    /// <summary>True when what is playing is one of this game's channels.</summary>
    public bool IsPlaying(GameItem g) => _play.Current?.Channel is { } now && g.Channels.Any(c => c.Id == now.Id);

    public void ShowPlayer() => _host.ShowFull();

    /// <summary>A game that has started has a match screen; the score service has none for darts.</summary>
    public bool HasMatch(GameItem g) => g.Game.State != GameState.Pre && !EspnClient.IsBbc(g.Game.LeagueKey);

    public Task<MatchDetail?> MatchAsync(GameItem g) => _espn.GetMatchAsync(g.Game);

    [RelayCommand]
    private async Task Remind(GameItem? g)
    {
        if (g == null || !g.CanRemind) return;
        await _user.AddReminderAsync(new Reminder { ChannelId = 0, ProgrammeStart = g.Game.Start.ToUnixTimeMilliseconds(), Title = g.Game.ReminderTitle });
        _status.Info($"I will remind you before {g.Home} v {g.Away}");
    }

    [RelayCommand]
    private void ToggleFavouriteLeague(League? league)
    {
        if (league == null) return;
        _settings.Update(s => { if (!s.SportsLeagues.Remove(league.Key)) s.SportsLeagues.Add(league.Key); });
    }

    private string? HomeSlug(string team) => _settings.Current.SportsTeamRefs.GetValueOrDefault(team)?.League;

    public Task<List<TeamHit>> SearchTeamsAsync(string query) => _espn.SearchTeamsAsync(query);

    /// <summary>Follows or drops a team found by searching, remembering where it plays.</summary>
    public void ToggleFound(TeamHit hit) => _settings.Update(s =>
    {
        if (s.SportsTeams.Remove(hit.Name)) { s.SportsTeamRefs.Remove(hit.Name); return; }
        s.SportsTeams.Add(hit.Name);
        s.SportsTeamRefs[hit.Name] = new TeamRef(hit.Id, hit.League);
    });

    [RelayCommand]
    private void ToggleTeam(string? team)
    {
        if (string.IsNullOrEmpty(team)) return;
        _settings.Update(s => { if (s.SportsTeams.Remove(team)) s.SportsTeamRefs.Remove(team); else s.SportsTeams.Add(team); });
    }
}
