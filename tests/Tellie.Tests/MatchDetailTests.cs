using Tellie.Core.Sports;

namespace Tellie.Tests;

/// <summary>The match screen: score, scorers, cards, substitutions, stats and line-ups from a match summary.</summary>
public class MatchDetailTests
{
    // The shape of the score service's match summary, with made-up teams.
    private const string Summary = """
    {
      "header": { "competitions": [ {
        "status": { "type": { "state": "in", "shortDetail": "67'" } },
        "competitors": [
          { "homeAway": "home", "id": "1", "score": "1", "team": { "displayName": "Harbour Town" } },
          { "homeAway": "away", "id": "2", "score": "2", "team": { "displayName": "Meadow United" } }
        ] } ] },
      "keyEvents": [
        { "type": { "type": "kickoff" } },
        { "type": { "type": "penalty---scored" }, "clock": { "displayValue": "5'" }, "team": { "id": "2" }, "scoringPlay": true, "participants": [ { "athlete": { "displayName": "Ann Field" } } ] },
        { "type": { "type": "yellow-card" }, "clock": { "displayValue": "25'" }, "team": { "id": "1" }, "participants": [ { "athlete": { "displayName": "Ben Quay" } } ] },
        { "type": { "type": "goal" }, "clock": { "displayValue": "31'" }, "team": { "id": "1" }, "scoringPlay": true, "participants": [ { "athlete": { "displayName": "Cal Pier" } }, { "athlete": { "displayName": "Ben Quay" } } ] },
        { "type": { "type": "own-goal" }, "clock": { "displayValue": "44'" }, "team": { "id": "2" }, "scoringPlay": true, "participants": [ { "athlete": { "displayName": "Dee Jetty" } } ] },
        { "type": { "type": "substitution" }, "clock": { "displayValue": "57'" }, "team": { "id": "2" }, "participants": [ { "athlete": { "displayName": "Eve Barn" } }, { "athlete": { "displayName": "Ann Field" } } ] },
        { "type": { "type": "red-card" }, "clock": { "displayValue": "60'" }, "team": { "id": "1" }, "participants": [ { "athlete": { "displayName": "Ben Quay" } } ] }
      ],
      "boxscore": { "teams": [
        { "homeAway": "away", "team": { "id": "2" }, "statistics": [ { "name": "possessionPct", "label": "Possession", "displayValue": "61.2" }, { "name": "totalShots", "label": "SHOTS", "displayValue": "9" }, { "name": "crossPct", "label": "Cross %", "displayValue": "0.2" } ] },
        { "homeAway": "home", "team": { "id": "1" }, "statistics": [ { "name": "possessionPct", "label": "Possession", "displayValue": "38.8" }, { "name": "totalShots", "label": "SHOTS", "displayValue": "4" }, { "name": "crossPct", "label": "Cross %", "displayValue": "0.1" } ] }
      ] },
      "rosters": [
        { "homeAway": "home", "formation": "4-4-2", "roster": [
          { "starter": true, "jersey": "1", "athlete": { "displayName": "Gil Keel" }, "position": { "abbreviation": "G" } },
          { "starter": false, "jersey": "12", "athlete": { "displayName": "Hal Mast" }, "position": { "abbreviation": "D" } } ] },
        { "homeAway": "away", "formation": "4-3-3", "roster": [
          { "starter": true, "subbedOut": true, "jersey": "9", "athlete": { "displayName": "Ann Field" }, "position": { "abbreviation": "F" } },
          { "starter": false, "subbedIn": true, "jersey": "14", "athlete": { "displayName": "Eve Barn" }, "position": { "abbreviation": "F" } } ] }
      ]
    }
    """;

    [Fact]
    public void The_score_and_minute_come_from_the_match_itself()
    {
        var m = MatchSummary.Parse(Summary)!;
        Assert.Equal(("1", "2", "67'", GameState.In), (m.HomeScore, m.AwayScore, m.Status, m.State));
    }

    [Fact]
    public void Goals_cards_and_substitutions_are_listed_for_the_right_side()
    {
        var events = MatchSummary.Parse(Summary)!.Events;

        Assert.Equal(new[] { MatchEventKind.Penalty, MatchEventKind.Yellow, MatchEventKind.Goal, MatchEventKind.OwnGoal, MatchEventKind.Substitution, MatchEventKind.Red }, events.Select(e => e.Kind));
        Assert.Equal(new[] { false, true, true, false, false, true }, events.Select(e => e.Home));
        var goal = events[2];
        Assert.Equal(("31'", "Cal Pier", "Ben Quay"), (goal.Minute, goal.Player, goal.Other));
        var sub = events[4];
        Assert.Equal(("Eve Barn", "Ann Field"), (sub.Player, sub.Other)); // on, off
    }

    [Fact]
    public void Stats_are_paired_home_first_and_only_the_ones_people_read()
    {
        var stats = MatchSummary.Parse(Summary)!.Stats;

        Assert.Equal(new[] { new MatchStat("Possession", "38.8%", "61.2%"), new MatchStat("Shots", "4", "9") }, stats);
    }

    [Fact]
    public void Line_ups_keep_starters_apart_from_the_bench_and_mark_who_came_on_and_off()
    {
        var m = MatchSummary.Parse(Summary)!;

        Assert.Equal("4-4-2", m.HomeLineup!.Formation);
        Assert.Equal("Gil Keel", Assert.Single(m.HomeLineup.Starters).Name);
        Assert.Equal("Hal Mast", Assert.Single(m.HomeLineup.Bench).Name);
        Assert.Equal("57'", m.AwayLineup!.Starters.Single().OffAt);
        Assert.Equal("57'", m.AwayLineup.Bench.Single().OnAt);
    }

    [Fact]
    public void A_page_that_is_not_a_summary_gives_nothing() => Assert.Null(MatchSummary.Parse("<html>"));

    [Fact]
    public void A_match_not_yet_started_has_no_events_or_line_ups()
    {
        var m = MatchSummary.Parse("""{ "header": { "competitions": [ { "status": { "type": { "state": "pre", "shortDetail": "Sat 15:00" } }, "competitors": [] } ] } }""")!;

        Assert.Equal(GameState.Pre, m.State);
        Assert.Empty(m.Events);
        Assert.Empty(m.Stats);
        Assert.Null(m.HomeLineup);
    }
}

/// <summary>The match screen's lists: home on the left, away on the right.</summary>
public class MatchSectionsTests
{
    private static MatchDetail Detail(params MatchEvent[] events) => new("1", "0", "67'", GameState.In, events,
        new[] { new MatchStat("Possession", "40%", "60%") },
        new MatchLineup("4-4-2", new[] { new MatchPlayer("9", "Ann Field", "F", null, "57'") }, new[] { new MatchPlayer("14", "Eve Barn", "F", "57'", null) }),
        new MatchLineup("4-3-3", new[] { new MatchPlayer("1", "Gil Keel", "G", null, null) }, Array.Empty<MatchPlayer>()));

    [Fact]
    public void Each_side_has_its_own_column_and_goals_say_how()
    {
        var sections = MatchSections.Of(Detail(
            new MatchEvent("5'", true, MatchEventKind.Penalty, "Ann Field"),
            new MatchEvent("31'", false, MatchEventKind.Goal, "Cal Pier", "Ben Quay"),
            new MatchEvent("44'", true, MatchEventKind.OwnGoal, "Dee Jetty"),
            new MatchEvent("50'", false, MatchEventKind.Red, "Ben Quay"),
            new MatchEvent("57'", true, MatchEventKind.Substitution, "Eve Barn", "Ann Field")), scoreHidden: false);

        Assert.Equal(new[] { "Goals", "Cards", "Substitutions", "Stats", "Line-ups", "Substitutes" }, sections.Select(s => s.Title));
        Assert.Equal(new[] { new MatchRow("Ann Field (pen)", "5'", "", MatchMark.Goal), new MatchRow("", "31'", "Cal Pier (assist Ben Quay)", MatchMark.Goal), new MatchRow("Dee Jetty (own goal)", "44'", "", MatchMark.OwnGoal) }, sections[0].Rows);
        Assert.Equal(new MatchRow("", "50'", "Ben Quay", MatchMark.Red), sections[1].Rows.Single());
        Assert.Equal(new MatchRow("▲ Eve Barn  ▼ Ann Field", "57'", "", MatchMark.Substitution), sections[2].Rows.Single());
        Assert.Equal(new MatchRow("40%", "Possession", "60%"), sections[3].Rows.Single());
        Assert.Equal(new MatchRow("9  Ann Field  ▼57'", "", "1  Gil Keel"), sections[4].Rows[1]);
        Assert.Equal(new MatchRow("4-4-2", "Formation", "4-3-3"), sections[4].Rows[0]);
        Assert.Equal(new MatchRow("14  Eve Barn  ▲57'", "", ""), sections[5].Rows.Single());
    }

    [Fact]
    public void With_the_score_hidden_only_the_teams_show_and_nothing_gives_it_away()
    {
        var sections = MatchSections.Of(Detail(new MatchEvent("5'", true, MatchEventKind.Goal, "Ann Field")), scoreHidden: true);

        Assert.Equal(new[] { "Line-ups", "Substitutes" }, sections.Select(s => s.Title));
        Assert.DoesNotContain(sections.SelectMany(s => s.Rows), r => (r.Home + r.Away).IndexOfAny(new[] { '▲', '▼' }) >= 0);
    }
}
