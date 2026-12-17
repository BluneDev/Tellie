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

public sealed class DayChoice { public int Offset { get; init; } public string Label { get; init; } = ""; }

/// <summary>SportsHub: which competitions and teams are followed, the games on a day, and the channels showing them.</summary>
public sealed partial class SportsViewModel : ObservableObject
{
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
    public IReadOnlyList<string> Sports { get; } = EspnClient.Leagues.Select(l => l.Sport).Distinct().ToList();
    [ObservableProperty] private string _sport = "";
    [ObservableProperty] private DayChoice _day;
    [ObservableProperty] private bool _onlyFavourites;

    /// <summary>A setting that changes what is shown was altered.</summary>
    public event Action? Changed;

    public SportsViewModel(EspnClient espn, ChannelIndex index, CatalogueRepository cat, EpgRepository epg, UserDataRepository user, PlaybackService play, SettingsStore settings, StatusService status, IPlayerHost host)
    {
        _espn = espn; _index = index; _cat = cat; _epg = epg; _user = user; _play = play; _settings = settings; _status = status; _host = host;
        foreach (var d in new[] { 0, 1, 2, 3, 4, -1 })
            Days.Add(new DayChoice { Offset = d, Label = d == 0 ? "Today" : d == 1 ? "Tomorrow" : d == -1 ? "Yesterday" : DateTime.Today.AddDays(d).ToString("ddd d/M") });
        _day = Days[0];
        var first = EspnClient.Leagues.FirstOrDefault(IsFavouriteLeague);
        _sport = first?.Sport ?? EspnClient.Leagues[0].Sport;
        settings.Changed += _ => Ui.Post(() => Changed?.Invoke());
    }

    public bool SpoilerFree { get => _settings.Current.SpoilerFree; set => _settings.Update(s => s.SpoilerFree = value); }
    public bool SportsReminders { get => _settings.Current.SportsReminders; set => _settings.Update(s => s.SportsReminders = value); }
    public IReadOnlyList<string> Teams => _settings.Current.SportsTeams.ToList();

    public bool IsFavouriteLeague(League l) => _settings.Current.SportsLeagues.Contains(l.Key);
    public bool IsFavouriteTeam(string team) => _settings.Current.SportsTeams.Contains(team);

    /// <summary>The competitions of the chosen sport, followed ones first.</summary>
    public List<League> Leagues => EspnClient.Leagues.Where(l => l.Sport == Sport).OrderBy(l => IsFavouriteLeague(l) ? 0 : 1).ToList();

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
    public async Task<List<(string Team, GameItem? Game)>> NextGamesAsync()
    {
        var next = await _espn.GetNextGamesAsync(Teams, _settings.Current.SportsLeagues, DateTimeOffset.Now);
        var channels = await ShownChannelsAsync();
        var result = new List<(string, GameItem?)>();
        foreach (var (team, game) in next)
        {
            if (game == null) { result.Add((team, null)); continue; }
            result.Add((team, Item(game, channels, await GuideChannelsAsync(game, channels), IsFavouriteTeam(game.Home.Name), IsFavouriteTeam(game.Away.Name))));
        }
        return result;
    }

    /// <summary>The channels in the categories that are switched on.</summary>
    private async Task<List<Channel>> ShownChannelsAsync()
    {
        var off = (await _cat.GetCategoriesAsync(null, Kind.Live, includeHidden: true)).Where(c => c.Hidden).Select(c => c.Id).ToHashSet();
        return (await _index.AllAsync()).Where(c => !c.Hidden && c.MergedInto == null && !(c.CategoryId is long id && off.Contains(id))).ToList();
    }

    /// <summary>Club channels and guide entries are trusted; the broadcaster's name is used only when there is neither.</summary>
    private GameItem Item(Game game, IReadOnlyList<Channel> channels, IEnumerable<Channel> fromGuide, bool homeFav, bool awayFav)
    {
        var on = SportsChannelMatcher.ByClubName(game, channels).Concat(fromGuide).DistinctBy(c => c.Id).ToList();
        var guessed = on.Count == 0;
        if (guessed) on = SportsChannelMatcher.ByBroadcast(game, channels).ToList();
        return new GameItem(game, SpoilerFree, on, homeFav, awayFav, guessed && on.Count > 0);
    }

    /// <summary>Channels whose guide has a programme naming both teams around kick-off. The guide only reaches a few days ahead.</summary>
    private async Task<IEnumerable<Channel>> GuideChannelsAsync(Game game, IReadOnlyList<Channel> channels)
    {
        // Without the three-letter codes: "SHE" is also inside plenty of ordinary words.
        var names = game with { Home = game.Home with { Abbrev = "" }, Away = game.Away with { Abbrev = "" } };
        var programmes = await _epg.SearchProgrammesAsync(game.Home.Name, game.Start.AddMinutes(-15), game.Start.AddMinutes(90), 200);
        var ids = programmes.Where(p => SportsChannelMatcher.ProgrammeMatches(names, p.Title)).Select(p => p.ChannelId).ToHashSet();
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

    [RelayCommand]
    private async Task Remind(GameItem? g)
    {
        if (g == null || !g.CanRemind) return;
        await _user.AddReminderAsync(new Reminder { ChannelId = 0, ProgrammeStart = g.Game.Start.ToUnixTimeMilliseconds(), Title = $"{g.Away} v {g.Home} ({g.League})" });
        _status.Info($"I will remind you before {g.Away} v {g.Home}");
    }

    [RelayCommand]
    private void ToggleFavouriteLeague(League? league)
    {
        if (league == null) return;
        _settings.Update(s => { if (!s.SportsLeagues.Remove(league.Key)) s.SportsLeagues.Add(league.Key); });
    }

    [RelayCommand]
    private void ToggleTeam(string? team)
    {
        if (string.IsNullOrEmpty(team)) return;
        _settings.Update(s => { if (!s.SportsTeams.Remove(team)) s.SportsTeams.Add(team); });
    }
}
