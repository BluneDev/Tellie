namespace Tellie.Core.Sports;

/// <summary>A starter's place on the pitch, both from 0 to 1 across the whole of it, and what they have done in the match.</summary>
public sealed record PitchSpot(double X, double Y, bool Home, string Number, string Name, int Goals, int OwnGoals, bool Yellow, bool Red, bool Off);

/// <summary>Both line-ups on one pitch: home in the left half attacking right, away in the right half attacking left.</summary>
public static class Pitch
{
    public static IReadOnlyList<PitchSpot> Of(MatchDetail m, bool scoreHidden)
    {
        var spots = new List<PitchSpot>();
        Place(m.HomeLineup, home: true);
        Place(m.AwayLineup, home: false);
        return spots;

        void Place(MatchLineup? team, bool home)
        {
            if (team == null) return;
            var lines = Lines(team);
            for (var line = 0; line < lines.Count; line++)
                for (var at = 0; at < lines[line].Count; at++)
                {
                    var p = lines[line][at];
                    var x = (line + 0.5) / lines.Count / 2;
                    var y = (at + 0.5) / lines[line].Count;
                    // An own goal is credited to the other side, so it is the event marked for them that carries this player's name.
                    var mine = scoreHidden ? Array.Empty<MatchEvent>() : m.Events.Where(e => e.Player == p.Name && e.Home == (e.Kind == MatchEventKind.OwnGoal ? !home : home)).ToArray();
                    spots.Add(new PitchSpot(home ? x : 1 - x, home ? y : 1 - y, home, p.Number, p.ShortName.Length > 0 ? p.ShortName : p.Name,
                        mine.Count(e => e.Kind is MatchEventKind.Goal or MatchEventKind.Penalty), mine.Count(e => e.Kind == MatchEventKind.OwnGoal),
                        mine.Any(e => e.Kind == MatchEventKind.Yellow), mine.Any(e => e.Kind == MatchEventKind.Red), !scoreHidden && p.OffAt != null));
                }
        }
    }

    /// <summary>The starters in formation lines, keeper first, each line ordered from the team's left to its right.
    /// They are sorted by how far up their position is, then cut into the formation's line sizes ("4-2-3-1").</summary>
    private static List<List<MatchPlayer>> Lines(MatchLineup team)
    {
        if (team.Starters.Count == 0) return new();
        var sorted = team.Starters.OrderBy(Depth).ThenBy(p => p.Place).ToList();
        var sizes = team.Formation.Split('-').Select(s => int.TryParse(s.Trim(), out var n) ? n : 0).Where(n => n > 0).ToList();
        var rest = sorted.Skip(1).ToList();
        List<List<MatchPlayer>> lines;
        if (sizes.Sum() == rest.Count)
        {
            var at = 0;
            lines = sizes.Select(n => rest.GetRange((at += n) - n, n)).ToList();
        }
        else lines = rest.GroupBy(Depth).OrderBy(g => g.Key).Select(g => g.ToList()).ToList(); // formation missing or odd: one line per depth
        return lines.Select(l => l.OrderBy(Lateral).ThenBy(p => p.Place).ToList()).Prepend(sorted.Take(1).ToList()).ToList();
    }

    // Before kick-off the service gives only "D", "M" or "F", so side and depth come from the formation place, which follows the
    // usual numbering: 2 right-back, 3 left-back, 5 and 6 right and left centre-back, 4 and 8 the deeper midfielders, 7 and 11 the
    // right and left wide players, 9 and 10 the front.
    private static bool Generic(string position) => position is "D" or "M" or "F";

    private static int Depth(MatchPlayer p)
    {
        // A generic midfielder at 7, 10 or 11 is the attacking line in a 4-2-3-1.
        if (p.Position == "M" && p.Place is 7 or 10 or 11) return 4;
        return p.Position.Split('-')[0] switch
        {
            "G" => 0,
            "CD" or "CB" or "LB" or "RB" or "SW" or "D" => 1,
            "LWB" or "RWB" or "DM" => 2,
            "AM" or "LW" or "RW" => 4,
            "CF" or "F" or "ST" => 5,
            _ => 3,
        };
    }

    /// <summary>Wide (LB, LM, RW) 2 from the middle, inside (CD-L, AM-R) 1, central 0; negative is the team's left.</summary>
    private static int Lateral(MatchPlayer p)
    {
        var position = p.Position;
        if (Generic(position)) return p.Place switch { 2 or 7 => 2, 3 or 11 => -2, 5 or 8 => 1, 4 or 6 => -1, _ => 0 };
        if (position.EndsWith("-L")) return -1;
        if (position.EndsWith("-R")) return 1;
        if (position.Length > 1 && position[0] == 'L') return -2;
        return position.Length > 1 && position[0] == 'R' ? 2 : 0;
    }
}
