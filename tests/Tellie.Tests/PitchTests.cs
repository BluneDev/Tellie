using Tellie.Core.Sports;

namespace Tellie.Tests;

/// <summary>The line-ups drawn on a pitch: home in the left half attacking right, away in the right half attacking left.</summary>
public class PitchTests
{
    private static MatchPlayer P(string name, string position, int place = 0, string? off = null) => new(place.ToString(), name, position, null, off, place, name);

    // A 4-2-3-1 given out of order, as the service gives it.
    private static readonly MatchLineup Home = new("4-2-3-1", new[]
    {
        P("Striker", "F", 9), P("Keeper", "G", 1), P("Right back", "RB", 2), P("Left back", "LB", 3), P("Holder right", "CM-R", 8),
        P("Holder left", "CM-L", 4), P("Centre right", "CD-R", 5), P("Centre left", "CD-L", 6), P("Right wing", "AM-R", 7), P("Ten", "AM", 10), P("Left wing", "AM-L", 11),
    }, Array.Empty<MatchPlayer>());

    private static MatchDetail Detail(MatchLineup? home, MatchLineup? away, params MatchEvent[] events) =>
        new("1", "0", "67'", GameState.In, events, Array.Empty<MatchStat>(), home, away);

    private static PitchSpot At(IReadOnlyList<PitchSpot> spots, string name, bool home = true) => spots.Single(s => s.Name == name && s.Home == home);

    [Fact]
    public void The_home_keeper_is_on_the_left_and_the_formation_runs_towards_the_middle()
    {
        var spots = Pitch.Of(Detail(Home, null), scoreHidden: false);

        Assert.Equal(11, spots.Count);
        var columns = spots.GroupBy(s => s.X).OrderBy(g => g.Key).ToList();
        Assert.Equal(new[] { 1, 4, 2, 3, 1 }, columns.Select(c => c.Count()));
        Assert.Equal("Keeper", columns[0].Single().Name);
        Assert.Equal("Striker", columns[^1].Single().Name);
        Assert.All(spots, s => Assert.InRange(s.X, 0, 0.5));
        Assert.Equal(0.5, At(spots, "Keeper").Y);
    }

    [Fact]
    public void Attacking_to_the_right_a_teams_left_is_at_the_top()
    {
        var spots = Pitch.Of(Detail(Home, null), scoreHidden: false);

        var backs = spots.Where(s => s.X == At(spots, "Left back").X).OrderBy(s => s.Y).Select(s => s.Name);
        Assert.Equal(new[] { "Left back", "Centre left", "Centre right", "Right back" }, backs);
    }

    [Fact]
    public void The_away_team_is_the_mirror_image_on_the_right()
    {
        var spots = Pitch.Of(Detail(Home, Home), scoreHidden: false);

        var home = At(spots, "Left back");
        var away = At(spots, "Left back", home: false);
        Assert.Equal(1 - home.X, away.X, 6);
        Assert.Equal(1 - home.Y, away.Y, 6);
    }

    [Fact]
    public void A_player_carries_their_goals_cards_and_going_off()
    {
        var home = new MatchLineup("1", new[] { P("Keeper", "G", 1), P("Ann Field", "F", 9, off: "57'") }, Array.Empty<MatchPlayer>());
        var spots = Pitch.Of(Detail(home, null,
            new MatchEvent("5'", true, MatchEventKind.Penalty, "Ann Field"),
            new MatchEvent("9'", true, MatchEventKind.Goal, "Ann Field"),
            new MatchEvent("20'", true, MatchEventKind.Yellow, "Ann Field"),
            new MatchEvent("40'", false, MatchEventKind.Red, "Keeper"),          // the other side's player of the same name
            new MatchEvent("44'", false, MatchEventKind.OwnGoal, "Keeper")),     // an own goal counts for the other side
            scoreHidden: false);

        var ann = At(spots, "Ann Field");
        Assert.Equal((2, true, false, true), (ann.Goals, ann.Yellow, ann.Red, ann.Off));
        var keeper = At(spots, "Keeper");
        Assert.Equal((0, 1, false), (keeper.Goals, keeper.OwnGoals, keeper.Red));
    }

    [Fact]
    public void With_the_score_hidden_the_players_carry_nothing()
    {
        var home = new MatchLineup("1", new[] { P("Keeper", "G", 1), P("Ann Field", "F", 9, off: "57'") }, Array.Empty<MatchPlayer>());
        var spots = Pitch.Of(Detail(home, null, new MatchEvent("5'", true, MatchEventKind.Goal, "Ann Field")), scoreHidden: true);

        var ann = At(spots, "Ann Field");
        Assert.Equal((0, false, false, false), (ann.Goals, ann.Yellow, ann.Red, ann.Off));
    }

    [Fact]
    public void Without_a_usable_formation_everyone_still_has_a_place()
    {
        var odd = Home with { Formation = "" };

        var spots = Pitch.Of(Detail(odd, null), scoreHidden: false);

        Assert.Equal(11, spots.Count);
        Assert.Equal(11, spots.Select(s => (s.X, s.Y)).Distinct().Count());
    }

    [Fact]
    public void Kit_colours_come_from_the_match_and_the_away_side_changes_if_they_would_clash()
    {
        const string summary = """
        { "header": { "competitions": [ { "status": { "type": { "state": "in" } }, "competitors": [
            { "homeAway": "home", "id": "1", "team": { "color": "ffffff", "alternateColor": "000000" } },
            { "homeAway": "away", "id": "2", "team": { "color": "fafafa", "alternateColor": "112233" } } ] } ] },
          "rosters": [ { "homeAway": "home", "roster": [
            { "starter": true, "jersey": "7", "formationPlace": "7", "athlete": { "displayName": "Ann Field", "shortName": "A. Field" }, "position": { "abbreviation": "M" } } ] } ] }
        """;

        var m = MatchSummary.Parse(summary)!;

        Assert.Equal(("ffffff", "112233"), (m.HomeColour, m.AwayColour));
        var player = m.HomeLineup!.Starters.Single();
        Assert.Equal((7, "Field"), (player.Place, player.ShortName));
    }
}
