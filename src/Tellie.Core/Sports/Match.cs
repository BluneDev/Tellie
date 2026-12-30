using System.Text.Json;

namespace Tellie.Core.Sports;

public enum MatchEventKind { Goal, Penalty, OwnGoal, Yellow, Red, Substitution, Score }

/// <summary>Something that happened in a match. For a goal <c>Other</c> is who set it up; for a substitution it is who went off.</summary>
public sealed record MatchEvent(string Minute, bool Home, MatchEventKind Kind, string Player, string? Other = null);

public sealed record MatchStat(string Label, string Home, string Away);

public sealed record MatchPlayer(string Number, string Name, string Position, string? OnAt, string? OffAt, int Place = 0, string ShortName = "");

public sealed record MatchLineup(string Formation, IReadOnlyList<MatchPlayer> Starters, IReadOnlyList<MatchPlayer> Bench);

public sealed record MatchDetail(
    string HomeScore, string AwayScore, string Status, GameState State, IReadOnlyList<MatchEvent> Events,
    IReadOnlyList<MatchStat> Stats, MatchLineup? HomeLineup, MatchLineup? AwayLineup, string HomeColour = "", string AwayColour = "");

/// <summary>Reads the score service's match summary. Parts it does not send are left empty.</summary>
public static class MatchSummary
{
    // Football sends some thirty figures; these are the ones shown, in this order.
    private static readonly (string Name, string Label)[] Football =
    {
        ("possessionPct", "Possession"), ("totalShots", "Shots"), ("shotsOnTarget", "Shots on target"), ("wonCorners", "Corners"),
        ("foulsCommitted", "Fouls"), ("offsides", "Offsides"), ("yellowCards", "Yellow cards"), ("redCards", "Red cards"), ("saves", "Saves"),
    };

    public static MatchDetail? Parse(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            var match = root.GetProperty("header").GetProperty("competitions")[0];
            var status = Get(match, "status", "type");
            var state = Text(status, "state") switch { "in" => GameState.In, "post" => GameState.Post, _ => GameState.Pre };
            var sides = Items(match, "competitors").ToList();
            var home = sides.FirstOrDefault(c => Text(c, "homeAway") == "home");
            var away = sides.FirstOrDefault(c => Text(c, "homeAway") == "away");
            var homeId = Text(home, "id") ?? "";
            var events = Events(root, homeId);
            var (homeColour, awayColour) = Kits(home, away);
            return new MatchDetail(Text(home, "score") ?? "", Text(away, "score") ?? "", Text(status, "shortDetail") ?? "", state,
                events, Stats(root, homeId), Lineup(root, "home", events), Lineup(root, "away", events), homeColour, awayColour);
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException or IndexOutOfRangeException) { return null; }
    }

    /// <summary>Home plays in its own colour; away in its second one, unless that would look like the home side's.</summary>
    private static (string Home, string Away) Kits(JsonElement home, JsonElement away)
    {
        var first = Text(Get(home, "team"), "color") ?? "";
        var second = Text(Get(away, "team"), "alternateColor");
        return (first, second != null && !Clash(second, first) ? second : Text(Get(away, "team"), "color") ?? "");
    }

    private static bool Clash(string a, string b)
    {
        if (!int.TryParse(a, System.Globalization.NumberStyles.HexNumber, null, out var x) || !int.TryParse(b, System.Globalization.NumberStyles.HexNumber, null, out var y)) return false;
        int Apart(int shift) => ((x >> shift) & 255) - ((y >> shift) & 255);
        return Apart(16) * Apart(16) + Apart(8) * Apart(8) + Apart(0) * Apart(0) < 60 * 60;
    }

    private static List<MatchEvent> Events(JsonElement root, string homeId)
    {
        var list = new List<MatchEvent>();
        foreach (var e in Items(root, "keyEvents"))
        {
            var type = Text(Get(e, "type"), "type") ?? "";
            var who = Items(e, "participants").Select(p => Text(Get(p, "athlete"), "displayName") ?? "").Where(n => n.Length > 0).ToList();
            var shootout = e.TryGetProperty("shootout", out var so) && so.ValueKind == JsonValueKind.True;
            var scoring = e.TryGetProperty("scoringPlay", out var sp) && sp.ValueKind == JsonValueKind.True;
            MatchEventKind? kind =
                shootout ? null
                : scoring ? type.Contains("own") ? MatchEventKind.OwnGoal : type.Contains("penalty") ? MatchEventKind.Penalty : MatchEventKind.Goal
                : type == "substitution" ? MatchEventKind.Substitution
                : type.Contains("red-card") ? MatchEventKind.Red
                : type == "yellow-card" ? MatchEventKind.Yellow
                : null;
            if (kind == null || who.Count == 0) continue;
            list.Add(new MatchEvent(Text(Get(e, "clock"), "displayValue") ?? "", Text(Get(e, "team"), "id") == homeId, kind.Value, who[0], who.Count > 1 ? who[1] : null));
        }
        // Sports without key events (American football, ice hockey) list their scores in words.
        if (list.Count == 0)
            foreach (var p in Items(root, "scoringPlays"))
                if (Text(p, "text") is { Length: > 0 } text)
                {
                    var period = Text(Get(p, "period"), "number");
                    var clock = Text(Get(p, "clock"), "displayValue");
                    list.Add(new MatchEvent(period == null ? clock ?? "" : $"P{period} {clock}".Trim(), Text(Get(p, "team"), "id") == homeId, MatchEventKind.Score, text));
                }
        return list;
    }

    private static List<MatchStat> Stats(JsonElement root, string homeId)
    {
        var teams = Items(Get(root, "boxscore"), "teams").ToList();
        if (teams.Count < 2) return new();
        var first = teams.FindIndex(t => Text(Get(t, "team"), "id") == homeId);
        if (first < 0) return new();
        var home = Figures(teams[first]);
        var away = Figures(teams[1 - first]);
        var football = Football.Any(f => f.Name == "possessionPct" && home.Any(h => h.Name == f.Name));
        var wanted = football ? Football.ToList() : home.Select(h => (h.Name, h.Label)).Take(12).ToList();
        var list = new List<MatchStat>();
        foreach (var (name, label) in wanted)
        {
            var h = home.FirstOrDefault(x => x.Name == name).Value;
            var a = away.FirstOrDefault(x => x.Name == name).Value;
            if (h == null || a == null) continue;
            var unit = name == "possessionPct" ? "%" : "";
            list.Add(new MatchStat(label, h + unit, a + unit));
        }
        return list;
    }

    private static List<(string Name, string Label, string Value)> Figures(JsonElement team) =>
        Items(team, "statistics")
            .Select(s => (Name: Text(s, "name") ?? "", Label: Text(s, "label") ?? Text(s, "name") ?? "", Value: Text(s, "displayValue") ?? ""))
            .Where(s => s.Name.Length > 0 && s.Value.Length > 0).ToList();

    private static MatchLineup? Lineup(JsonElement root, string side, List<MatchEvent> events)
    {
        var team = Items(root, "rosters").FirstOrDefault(r => Text(r, "homeAway") == side);
        var players = new List<(bool Starter, MatchPlayer Player)>();
        foreach (var p in Items(team, "roster"))
        {
            if (Text(Get(p, "athlete"), "displayName") is not { Length: > 0 } name) continue;
            var changes = events.Where(e => e.Kind == MatchEventKind.Substitution && e.Home == (side == "home")).ToList();
            var on = changes.FirstOrDefault(e => e.Player == name)?.Minute;
            var off = changes.FirstOrDefault(e => e.Other == name)?.Minute;
            var starter = p.TryGetProperty("starter", out var s) && s.ValueKind == JsonValueKind.True;
            int.TryParse(Text(p, "formationPlace"), out var place);
            var shortName = Text(Get(p, "athlete"), "shortName") ?? name;
            var initial = shortName.IndexOf(". ", StringComparison.Ordinal); // "M. Rashford": the surname is enough on the pitch
            players.Add((starter, new MatchPlayer(Text(p, "jersey") ?? "", name, Text(Get(p, "position"), "abbreviation") ?? "", on, off, place, initial < 0 ? shortName : shortName[(initial + 2)..])));
        }
        return players.All(p => !p.Starter) ? null
            : new MatchLineup(Text(team, "formation") ?? "", players.Where(p => p.Starter).Select(p => p.Player).ToList(), players.Where(p => !p.Starter).Select(p => p.Player).ToList());
    }

    private static JsonElement Get(JsonElement e, params string[] path)
    {
        foreach (var name in path)
        {
            if (e.ValueKind != JsonValueKind.Object || !e.TryGetProperty(name, out e)) return default;
        }
        return e;
    }

    private static IEnumerable<JsonElement> Items(JsonElement e, string name) =>
        Get(e, name) is { ValueKind: JsonValueKind.Array } list ? list.EnumerateArray().ToArray() : Array.Empty<JsonElement>();

    private static string? Text(JsonElement e, string name) =>
        Get(e, name) is var v && v.ValueKind == JsonValueKind.String ? v.GetString() : v.ValueKind == JsonValueKind.Number ? v.GetRawText() : null;
}

/// <summary>A line of the match screen: the home side, what sits between, the away side.</summary>
public enum MatchMark { None, Goal, OwnGoal, Yellow, Red, Substitution }

public sealed record MatchRow(string Home, string Middle, string Away, MatchMark Mark = MatchMark.None);

public sealed record MatchSection(string Title, IReadOnlyList<MatchRow> Rows);

/// <summary>A match laid out as the screens draw it.</summary>
public static class MatchSections
{
    /// <summary>With the score hidden only the line-ups are given, without who came off: that and the goals would give it away.</summary>
    public static IReadOnlyList<MatchSection> Of(MatchDetail m, bool scoreHidden)
    {
        var sections = new List<MatchSection>();
        void Add(string title, IEnumerable<MatchRow> rows)
        {
            var list = rows.ToList();
            if (list.Count > 0) sections.Add(new MatchSection(title, list));
        }
        MatchRow Event(MatchEvent e, string text, MatchMark mark) => new(e.Home ? text : "", e.Minute, e.Home ? "" : text, mark);
        if (!scoreHidden)
        {
            Add("Goals", m.Events.Where(e => e.Kind is MatchEventKind.Goal or MatchEventKind.Penalty or MatchEventKind.OwnGoal or MatchEventKind.Score)
                .Select(e => Event(e, e.Kind switch
                {
                    MatchEventKind.Penalty => e.Player + " (pen)",
                    MatchEventKind.OwnGoal => e.Player + " (own goal)",
                    MatchEventKind.Goal when e.Other != null => $"{e.Player} (assist {e.Other})",
                    _ => e.Player,
                }, e.Kind switch { MatchEventKind.Score => MatchMark.None, MatchEventKind.OwnGoal => MatchMark.OwnGoal, _ => MatchMark.Goal })));
            Add("Cards", m.Events.Where(e => e.Kind is MatchEventKind.Yellow or MatchEventKind.Red)
                .Select(e => Event(e, e.Player, e.Kind == MatchEventKind.Red ? MatchMark.Red : MatchMark.Yellow)));
            Add("Substitutions", m.Events.Where(e => e.Kind == MatchEventKind.Substitution)
                .Select(e => Event(e, e.Other == null ? "▲ " + e.Player : $"▲ {e.Player}  ▼ {e.Other}", MatchMark.Substitution)));
            Add("Stats", m.Stats.Select(s => new MatchRow(s.Home, s.Label, s.Away)));
        }

        string Player(MatchPlayer? p) => p == null ? "" :
            $"{p.Number}  {p.Name}" + (scoreHidden ? "" : (p.OnAt == null ? "" : "  ▲" + p.OnAt) + (p.OffAt == null ? "" : "  ▼" + p.OffAt));
        IEnumerable<MatchRow> Pair(IReadOnlyList<MatchPlayer> home, IReadOnlyList<MatchPlayer> away) =>
            Enumerable.Range(0, Math.Max(home.Count, away.Count)).Select(i => new MatchRow(Player(home.ElementAtOrDefault(i)), "", Player(away.ElementAtOrDefault(i))));
        var h = m.HomeLineup;
        var a = m.AwayLineup;
        if (h != null || a != null)
        {
            var lineUp = Pair(h?.Starters ?? Array.Empty<MatchPlayer>(), a?.Starters ?? Array.Empty<MatchPlayer>()).ToList();
            if (h?.Formation.Length > 0 || a?.Formation.Length > 0) lineUp.Insert(0, new MatchRow(h?.Formation ?? "", "Formation", a?.Formation ?? ""));
            Add("Line-ups", lineUp);
            Add("Substitutes", Pair(h?.Bench ?? Array.Empty<MatchPlayer>(), a?.Bench ?? Array.Empty<MatchPlayer>()));
        }
        return sections;
    }
}
