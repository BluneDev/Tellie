using Tellie.Core.Sports;

namespace Tellie.Tests;

public class TeamHomeTests
{
    private static readonly League Champ = new("soccer/eng.2", "Championship", "Football");
    private static readonly DateTimeOffset Now = new(2026, 12, 17, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void A_reminder_names_the_home_side_first_as_SportsHub_does()
    {
        var game = Match("West Bromwich Albion", "Sheffield United", DateTimeOffset.UtcNow);
        Assert.StartsWith("West Bromwich Albion v Sheffield United (", game.ReminderTitle);
    }

    private static Game Match(string home, string away, DateTimeOffset start, GameState state = GameState.Pre, string? hs = null, string? @as = null, string league = "soccer/eng.2") =>
        new(home + away + start.Ticks, league, league, start, state, "",
            new Competitor("1", home, "", hs, null, false), new Competitor("2", away, "", @as, null, false), Array.Empty<string>(), null);

    [Fact]
    public void Reads_a_teams_fixture_list_where_scores_and_badges_are_shaped_differently()
    {
        var json = """
        {"events":[{"id":"1","date":"2026-12-12T15:00Z","competitions":[{"status":{"type":{"state":"post","shortDetail":"FT"}},"venue":{"fullName":"Bramall Lane"},
          "competitors":[{"homeAway":"home","score":{"value":3.0,"displayValue":"3"},"team":{"id":"398","displayName":"Sheffield United","logos":[{"href":"http://logo/398.png"}]}},
                         {"homeAway":"away","score":{"value":1.0,"displayValue":"1"},"team":{"id":"2","displayName":"Watford"}}]}]}]}
        """;
        var g = EspnClient.ParseScoreboard(json, Champ).Single();
        Assert.Equal((GameState.Post, "3", "1", "http://logo/398.png", "Bramall Lane"), (g.State, g.Home.Score, g.Away.Score, g.Home.Logo, g.Venue));
    }

    [Fact]
    public void Keeps_every_group_of_a_table_with_its_promotion_places()
    {
        var json = """
        {"children":[
          {"name":"East","standings":{"entries":[{"team":{"id":"9","displayName":"One"},"note":{"description":"Playoffs","color":"#81D6AC"},
             "stats":[{"name":"rank","displayValue":"1"},{"name":"points","displayValue":"40"},{"name":"pointDifferential","displayValue":"+12"},{"name":"pointsFor","displayValue":"30"},{"name":"pointsAgainst","displayValue":"18"}]}]}},
          {"name":"West","standings":{"entries":[{"team":{"displayName":"Two"},"stats":[{"name":"rank","displayValue":"1"},{"name":"points","displayValue":"38"}]}]}}]}
        """;
        var rows = EspnClient.ParseStandings(json);
        Assert.Equal(new[] { ("East", "One"), ("West", "Two") }, rows.Select(r => (r.Group, r.Team)));
        Assert.Equal(("9", "+12", "Playoffs", "#81D6AC"), (rows[0].Id, rows[0].GoalDiff, rows[0].Zone, rows[0].ZoneColour));
    }

    [Fact]
    public void Reads_where_a_team_stands()
    {
        var info = EspnClient.ParseTeam("""{"team":{"standingSummary":"8th in English League Championship","record":{"items":[{"stats":[{"name":"wins","value":8.0},{"name":"pointsFor","value":33.0}]}]}}}""");
        Assert.Equal("8th in English League Championship", info.Summary);
        Assert.Equal((8, 33), (info.Stat("wins"), info.Stat("pointsFor")));
    }

    [Fact]
    public void Form_is_the_last_five_results_oldest_first()
    {
        var results = new[]
        {
            Match("Us", "A", Now.AddDays(-60), GameState.Post, "0", "9"),
            Match("Us", "B", Now.AddDays(-30), GameState.Post, "2", "0"),
            Match("C", "Us", Now.AddDays(-20), GameState.Post, "2", "0"),
            Match("D", "Us", Now.AddDays(-15), GameState.Post, "1", "1"),
            Match("Us", "E", Now.AddDays(-10), GameState.Post, "10", "9"),
            Match("F", "Us", Now.AddDays(-3), GameState.Post, "0", "1"),
            Match("Us", "G", Now.AddDays(3)),
        };
        Assert.Equal("WLDWW", TeamForm.Of("Us", results.Reverse()));
    }

    private static StandingRow Row(int rank, int points, string zone = "") =>
        new(rank, "T" + rank, null, 0, 0, 0, 0, points.ToString()) { Zone = zone, ZoneColour = zone };

    [Theory]
    [InlineData("T1", "3 points clear at the top")]
    [InlineData("T2", "3 points behind the leaders")]
    [InlineData("T3", "2 points off promotion")]
    [InlineData("T5", "1 point off promotion playoffs")]
    [InlineData("T6", "4 points from safety")]
    public void Says_how_far_the_next_thing_worth_having_is(string team, string said)
    {
        var rows = new[] { Row(1, 50, "Promotion"), Row(2, 47, "Promotion"), Row(3, 45, "Promotion playoffs"), Row(4, 41, "Promotion playoffs"), Row(5, 40), Row(6, 36, "Relegation") };
        Assert.Equal(said, TableGap.Describe(rows, team));
    }

    [Fact]
    public void Features_the_followed_team_and_the_biggest_games_of_the_next_few_days()
    {
        var places = new Dictionary<string, int> { ["First"] = 1, ["Second"] = 2, ["Low"] = 20, ["Lower"] = 21 };
        var games = new[]
        {
            Match("Low", "Lower", Now.AddHours(2)),
            Match("First", "Second", Now.AddDays(2)),
            Match("Mine", "Lower", Now.AddDays(3)),
            Match("First", "Low", Now.AddDays(9)),                                   // too far off
            Match("Second", "First", Now.AddHours(-5), GameState.Post, "1", "0"),    // over
        };
        var two = FeaturedGames.Pick(games, places, new[] { "Mine" }, Now, max: 2);
        Assert.Equal(new[] { "First", "Mine" }, two.Select(g => g.Home.Name));      // in the order they are played
        Assert.Equal(3, FeaturedGames.Pick(games, places, Array.Empty<string>(), Now).Count);
    }

    [Fact]
    public void Upcoming_games_are_those_still_to_be_played_within_the_fortnight_soonest_first()
    {
        var games = new[]
        {
            Match("Later", "B", Now.AddDays(9)),
            Match("Soon", "B", Now.AddHours(3)),
            Match("Playing", "B", Now.AddHours(-1), GameState.In),
            Match("Played", "B", Now.AddDays(-1), GameState.Post),
            Match("NeverUpdated", "B", Now.AddDays(-2)),
            Match("TooFar", "B", Now.AddDays(20)),
            Match("Soon", "B", Now.AddHours(3)), // the same game from a second month
        };
        Assert.Equal(new[] { "Playing", "Soon", "Later" }, UpcomingGames.Pick(games, Now).Select(g => g.Home.Name));
        Assert.Equal(new[] { "Playing", "Soon" }, UpcomingGames.Pick(games, Now, max: 2).Select(g => g.Home.Name));
    }
}
