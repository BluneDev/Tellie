namespace Tellie.Core.Sports;

/// <summary>Where a team stands: ESPN's one-line summary and its season figures.</summary>
public sealed record TeamInfo(string Summary, IReadOnlyDictionary<string, double> Stats)
{
    public static readonly TeamInfo None = new("", new Dictionary<string, double>());
    public int Stat(string name) => (int)Stats.GetValueOrDefault(name);
}

public static class TeamForm
{
    /// <summary>The last five results as W, D and L, oldest first.</summary>
    public static string Of(string team, IEnumerable<Game> games) => string.Concat(games
        .Where(g => g.State == GameState.Post && (g.Home.Name == team || g.Away.Name == team))
        .OrderByDescending(g => g.Start).Take(5).Reverse()
        .Select(g =>
        {
            var (ours, theirs) = g.Home.Name == team ? (g.Home, g.Away) : (g.Away, g.Home);
            if (!int.TryParse(ours.Score, out var us) || !int.TryParse(theirs.Score, out var them)) return "";
            return us > them ? "W" : us < them ? "L" : "D";
        }));
}

public static class TableGap
{
    /// <summary>The distance to the next thing worth having: the top, a better zone, or safety.</summary>
    public static string Describe(IReadOnlyList<StandingRow> table, string team)
    {
        var mine = table.FirstOrDefault(r => r.Team == team);
        if (mine == null || !int.TryParse(mine.Points, out var points)) return "";
        var rows = table.Where(r => r.Group == mine.Group).OrderBy(r => r.Rank).ToList();
        static int Of(StandingRow r) => int.TryParse(r.Points, out var p) ? p : 0;
        static string Count(int n) => n == 1 ? "1 point" : $"{n} points";

        if (mine.Rank == rows[0].Rank)
        {
            if (rows.Count < 2) return "";
            var clear = points - Of(rows[1]);
            return clear == 0 ? "Top, level on points" : $"{Count(clear)} clear at the top";
        }
        if (mine.Zone.Contains("releg", StringComparison.OrdinalIgnoreCase))
        {
            var safe = rows.LastOrDefault(r => !r.Zone.Contains("releg", StringComparison.OrdinalIgnoreCase));
            return safe == null ? "" : Of(safe) == points ? "Level with safety on points" : $"{Count(Of(safe) - points)} from safety";
        }
        var target = rows.LastOrDefault(r => r.Rank < mine.Rank && r.Zone.Length > 0 && r.ZoneColour != mine.ZoneColour);
        if (target != null)
        {
            var zone = target.Zone.ToLowerInvariant();
            return Of(target) == points ? $"Level on points with the {zone} places" : $"{Count(Of(target) - points)} off {zone}";
        }
        var behind = Of(rows[0]) - points;
        return behind == 0 ? "Level on points with the leaders" : $"{Count(behind)} behind the leaders";
    }
}

/// <summary>Everything still to be played in the next fortnight, in the order it is played.</summary>
public static class UpcomingGames
{
    public const int Days = 14;

    public static List<Game> Pick(IEnumerable<Game> games, DateTimeOffset now, int max = 120)
    {
        var last = now.LocalDateTime.Date.AddDays(Days);
        return games
            // A game long past its start that is still "to be played" was postponed, or never updated.
            .Where(g => g.State != GameState.Post && (g.IsLive || g.Start > now.AddHours(-3)) && g.Start.LocalDateTime.Date <= last)
            .DistinctBy(g => g.Id)
            .OrderBy(g => g.Start).Take(max).ToList();
    }
}

/// <summary>The games worth knowing about over the next few days.</summary>
public static class FeaturedGames
{
    public static List<Game> Pick(IEnumerable<Game> games, IReadOnlyDictionary<string, int> places, IReadOnlyCollection<string> teams,
        DateTimeOffset now, int days = 3, int max = 8)
    {
        var last = now.LocalDateTime.Date.AddDays(days);
        int Weight(Game g)
        {
            // High in the table counts for more; a team followed counts for most.
            int Standing(Competitor c) => places.TryGetValue(c.Name, out var p) ? Math.Max(0, 25 - p) : 0;
            var competition = g.LeagueKey switch { "soccer/uefa.champions" => 40, "soccer/eng.1" => 30, "soccer/uefa.europa" => 15, _ => 0 };
            return (teams.Contains(g.Home.Name) || teams.Contains(g.Away.Name) ? 1000 : 0) + (g.IsLive ? 200 : 0)
                + competition + Standing(g.Home) + Standing(g.Away);
        }
        return games
            .Where(g => g.State != GameState.Post && (g.IsLive || g.Start > now.AddHours(-3)) && g.Start.LocalDateTime.Date <= last)
            .DistinctBy(g => g.Id)
            .OrderByDescending(Weight).ThenBy(g => g.Start).Take(max)
            .OrderBy(g => g.Start).ToList();
    }
}
