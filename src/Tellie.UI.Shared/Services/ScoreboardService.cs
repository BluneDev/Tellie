using Tellie.App.ViewModels;
using Tellie.Core.Models;
using Tellie.Core.Settings;
using Tellie.Core.Sports;
using Tellie.Data;

namespace Tellie.App.Services;

/// <summary>What the Scoreboard shows right now.</summary>
public sealed record ScoreboardView(string LeagueName, List<ScoreLine> Scores, List<ScoreLine> Others, List<TableLine> Table, string Note, bool TableIsLive = false);

/// <summary>
/// Gathers the Scoreboard's scores and table. The league is the one chosen in SportsHub settings, else the league of the game the
/// channel is showing (found by the programme's title and description), else the first favourite competition.
/// </summary>
public sealed class ScoreboardService
{
    private readonly EspnClient _espn;
    private readonly SettingsStore _settings;
    private readonly EpgRepository _epg;

    public ScoreboardService(EspnClient espn, SettingsStore settings, EpgRepository epg) { _espn = espn; _settings = settings; _epg = epg; }

    public async Task<ScoreboardView> LoadAsync(Channel? channel, CancellationToken ct = default)
    {
        var s = _settings.Current;
        var chosen = s.ScoreboardLeague.Length > 0 ? EspnClient.LeagueFor(s.ScoreboardLeague) : null;
        var favourites = s.SportsLeagues.Select(EspnClient.LeagueFor).DistinctBy(l => l.Key).ToList();
        // Also where the clubs you follow play: a Championship side is not in a Premier League favourites list.
        var clubs = s.SportsTeamRefs.Values.Select(r => EspnClient.LeagueFor(r.League)).Where(SportsViewModel.HasTable);
        var looking = favourites.Concat(clubs).Concat(chosen is { } c ? new[] { c } : Array.Empty<League>()).DistinctBy(l => l.Key).ToList();
        if (looking.Count == 0) return new ScoreboardView("", new(), new(), new(), "Choose favourite competitions in SportsHub settings.");

        async Task<(League League, List<Game> Games)[]> Fetch(IEnumerable<League> leagues) =>
            await Task.WhenAll(leagues.Select(async l => (League: l, Games: await _espn.GetGamesAsync(l, null, ct))));
        var fetched = (await Fetch(looking)).ToList();

        // The game on this channel, from what its guide says is on.
        Game? watching = null;
        if (channel != null)
        {
            var (now, _) = await _epg.NowNextAsync(channel.Id, DateTimeOffset.UtcNow);
            watching = Scoreboard.GameOn(fetched.SelectMany(f => f.Games), now?.Title, now?.Desc);
            // Not in those competitions: look through the other football ones, so any game the channel shows is found.
            if (watching == null && chosen == null && (now?.Title ?? now?.Desc) != null)
            {
                var more = (await Fetch(EspnClient.Leagues.Where(l => l.Sport == "Football" && looking.All(k => k.Key != l.Key)))).ToList();
                watching = Scoreboard.GameOn(more.SelectMany(f => f.Games), now?.Title, now?.Desc);
                if (watching != null) { fetched.AddRange(more.Where(m => m.League.Key == watching.LeagueKey)); looking.Add(more.First(m => m.League.Key == watching.LeagueKey).League); }
            }
        }

        var league = chosen ?? (watching != null ? looking.FirstOrDefault(l => l.Key == watching.LeagueKey) : null) ?? looking[0];
        // Only a game from the league shown is marked as the one being watched.
        if (watching != null && watching.LeagueKey != league.Key) watching = null;

        var wantTable = s.ScoreboardShow != "Scores" && SportsViewModel.HasTable(league);
        var standings = wantTable ? await _espn.GetStandingsAsync(league, ct) : new List<StandingRow>();
        var leagueGames = fetched.Where(f => f.League.Key == league.Key).SelectMany(f => f.Games).ToList();
        var tableIsLive = s.ScoreboardLiveTable && standings.Count > 0 && leagueGames.Any(g => g.IsLive);
        if (tableIsLive) standings = Scoreboard.LiveTable(standings, leagueGames);
        var table = wantTable ? Scoreboard.Table(standings, watching, s.ScoreboardRows) : new List<TableLine>();
        var scores = s.ScoreboardShow == "Table" ? new List<ScoreLine>() : Scoreboard.Lines(fetched.Where(f => f.League.Key == league.Key).SelectMany(f => f.Games), watching, 8);

        var others = new List<ScoreLine>();
        if (s.ScoreboardOtherLeagues && s.ScoreboardShow != "Table")
            others = Scoreboard.Lines(fetched.Where(f => f.League.Key != league.Key).SelectMany(f => f.Games).Where(g => g.State != GameState.Pre || g.Start < DateTimeOffset.Now.AddHours(3)), null, 6);

        var note = scores.Count == 0 && table.Count == 0 && others.Count == 0 ? "Nothing to show for this league today." : "";
        return new ScoreboardView(league.Name, scores, others, table, note, tableIsLive);
    }
}
