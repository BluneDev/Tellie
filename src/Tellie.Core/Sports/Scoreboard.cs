namespace Tellie.Core.Sports;

/// <summary>One game as a short line for the corner of the picture, such as "WBA 1-0 SHU  63'".</summary>
public sealed record ScoreLine(string Text, bool Live, bool Final, bool Watching);

/// <summary>One row of the little league table. <c>Highlight</c> marks the clubs of the game being watched.</summary>
public sealed record TableLine(int Rank, string Team, int Played, string GoalDiff, string Points, bool Highlight, string ZoneColour);

/// <summary>What the player shows beside the picture: the scores and table of the league being watched. All of it is pure, so it can be tested.</summary>
public static class Scoreboard
{
    /// <summary>The name shown to people, for the button, its tip and the settings.</summary>
    public const string Name = "Scoreboard";

    private static string Short(Competitor c) => c.Abbrev.Length is >= 2 and <= 5 ? c.Abbrev : c.Name;

    /// <summary>"15:00  WBA v SHU" before kick-off; "WBA 1-0 SHU  63'" during and after.</summary>
    public static ScoreLine Line(Game g, bool watching = false)
    {
        var home = Short(g.Home); var away = Short(g.Away);
        if (g.State == GameState.Pre) return new ScoreLine($"{g.Start.ToLocalTime():HH:mm}  {home} v {away}", false, false, watching);
        var score = g.Home.Score != null && g.Away.Score != null ? $"{g.Home.Score}-{g.Away.Score}" : "v";
        var status = string.IsNullOrWhiteSpace(g.StatusText) ? (g.State == GameState.Post ? "FT" : "") : g.StatusText.Trim();
        return new ScoreLine($"{home} {score} {away}" + (status.Length > 0 ? "  " + status : ""), g.State == GameState.In, g.State == GameState.Post, watching);
    }

    /// <summary>
    /// The game a channel is showing: the one whose two teams the programme's title or description names.
    /// Null when none does (a studio show, or a game from a competition that was not looked at).
    /// </summary>
    public static Game? GameOn(IEnumerable<Game> games, string? title, string? description)
    {
        if (string.IsNullOrWhiteSpace(title) && string.IsNullOrWhiteSpace(description)) return null;
        return games.FirstOrDefault(g => SportsChannelMatcher.ProgrammeMatches(g, title ?? "", description));
    }

    /// <summary>Games for the panel: the one being watched first, then live ones, then the rest in the order given.</summary>
    public static List<ScoreLine> Lines(IEnumerable<Game> games, Game? watching, int max)
    {
        bool Same(Game g) => watching != null && g.Id == watching.Id && g.LeagueKey == watching.LeagueKey;
        return games.OrderBy(g => Same(g) ? 0 : g.IsLive ? 1 : 2).Take(Math.Max(0, max)).Select(g => Line(g, Same(g))).ToList();
    }

    private static bool IsClub(StandingRow r, Competitor c) => (r.Id.Length > 0 && r.Id == c.Id) || string.Equals(r.Team, c.Name, StringComparison.OrdinalIgnoreCase);

    private static bool TryNumber(string? text, out int value) => int.TryParse(text?.Trim().TrimStart('+'), out value);

    /// <summary>
    /// The table as it would stand if every game now in progress ended with the score it has: the leader gets three points, a draw one each,
    /// played, wins, draws, losses and goal difference move to match. Order is by points, then goal difference, then the order ESPN gave,
    /// since the competition's own tie-break rules are not known. A game in progress whose clubs are not in the table changes nothing.
    /// </summary>
    public static List<StandingRow> LiveTable(IReadOnlyList<StandingRow> rows, IEnumerable<Game> games)
    {
        var live = games.Where(g => g.IsLive && TryNumber(g.Home.Score, out _) && TryNumber(g.Away.Score, out _)).ToList();
        if (live.Count == 0 || rows.Count == 0) return rows.ToList();

        var result = new List<StandingRow>();
        foreach (var group in rows.GroupBy(r => r.Group))
        {
            var original = group.OrderBy(r => r.Rank).ToList();
            var projected = original.Select(r =>
            {
                var row = r;
                foreach (var g in live)
                {
                    TryNumber(g.Home.Score, out var home); TryNumber(g.Away.Score, out var away);
                    int? mine = IsClub(r, g.Home) ? home : IsClub(r, g.Away) ? away : null;
                    if (mine is not int goalsFor) continue;
                    var goalsAgainst = mine == home ? away : home;
                    if (!TryNumber(row.GoalDiff, out var diff)) diff = 0;
                    TryNumber(row.Points, out var points);
                    var won = goalsFor > goalsAgainst; var drawn = goalsFor == goalsAgainst;
                    var newDiff = diff + goalsFor - goalsAgainst;
                    row = row with
                    {
                        Played = row.Played + 1, Won = row.Won + (won ? 1 : 0), Drawn = row.Drawn + (drawn ? 1 : 0), Lost = row.Lost + (!won && !drawn ? 1 : 0),
                        Points = (points + (won ? 3 : drawn ? 1 : 0)).ToString(),
                        GoalDiff = newDiff > 0 ? "+" + newDiff : newDiff.ToString(),
                    };
                }
                return row;
            }).ToList();

            var order = projected.Select((r, i) => (Row: r, First: i))
                .OrderByDescending(x => TryNumber(x.Row.Points, out var p) ? p : 0)
                .ThenByDescending(x => TryNumber(x.Row.GoalDiff, out var d) ? d : 0)
                .ThenBy(x => x.First).Select(x => x.Row).ToList();
            // What a place is worth (promotion, relegation) belongs to the place, not to the club that held it before.
            for (var i = 0; i < order.Count; i++)
                result.Add(order[i] with { Rank = original[i].Rank, Zone = original[i].Zone, ZoneColour = original[i].ZoneColour });
        }
        return result;
    }

    /// <summary>
    /// At most <paramref name="max"/> rows of a table. When the league has more, the window is placed so both clubs of the game
    /// being watched are in it; with no game it is the top of the table. A table split into groups shows the group of the game.
    /// </summary>
    public static List<TableLine> Table(IReadOnlyList<StandingRow> rows, Game? watching, int max)
    {
        max = Math.Max(1, max);
        if (rows.Count == 0) return new();
        bool Is(StandingRow r, Competitor c) => (r.Id.Length > 0 && r.Id == c.Id) || string.Equals(r.Team, c.Name, StringComparison.OrdinalIgnoreCase);
        bool Mine(StandingRow r) => watching != null && (Is(r, watching.Home) || Is(r, watching.Away));

        var list = rows.ToList();
        if (list.Any(r => r.Group.Length > 0))
        {
            var group = list.FirstOrDefault(Mine)?.Group ?? list[0].Group;
            list = list.Where(r => r.Group == group).ToList();
        }

        var start = 0;
        var at = list.Select((r, i) => (r, i)).Where(x => Mine(x.r)).Select(x => x.i).ToList();
        if (list.Count > max && at.Count > 0)
        {
            var lo = at.Min(); var hi = at.Max();
            start = hi - lo + 1 >= max ? lo : Math.Clamp(lo - (max - (hi - lo + 1)) / 2, 0, list.Count - max);
        }
        return list.Skip(start).Take(max)
            .Select(r => new TableLine(r.Rank, r.Team, r.Played, r.GoalDiff, r.Points, Mine(r), r.ZoneColour)).ToList();
    }
}
