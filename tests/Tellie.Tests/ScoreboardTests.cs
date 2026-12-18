using Tellie.Core.Models;
using Tellie.Core.Sports;

namespace Tellie.Tests;

public class ScoreboardTests
{
    private static Competitor Team(string id, string name, string abbrev, string? score = null) => new(id, name, abbrev, score, null, false);

    private static Game Game(string id, GameState state, Competitor home, Competitor away, string status = "", string league = "soccer/eng.2") =>
        new(id, league, "Championship", new DateTimeOffset(2026, 12, 18, 19, 30, 0, TimeSpan.Zero), state, status, home, away, Array.Empty<string>(), null);

    private static readonly Competitor Wba = Team("1", "West Bromwich Albion", "WBA", "1");
    private static readonly Competitor Shu = Team("2", "Sheffield United", "SHU", "0");

    [Fact]
    public void A_line_shows_the_time_before_kick_off_and_the_score_after()
    {
        var pre = Scoreboard.Line(Game("g", GameState.Pre, Team("1", "West Bromwich Albion", "WBA"), Team("2", "Sheffield United", "SHU")));
        Assert.Equal($"{new DateTimeOffset(2026, 12, 18, 19, 30, 0, TimeSpan.Zero).ToLocalTime():HH:mm}  WBA v SHU", pre.Text);
        Assert.False(pre.Live);

        var live = Scoreboard.Line(Game("g", GameState.In, Wba, Shu, "63'"));
        Assert.Equal("WBA 1-0 SHU  63'", live.Text);
        Assert.True(live.Live);

        var done = Scoreboard.Line(Game("g", GameState.Post, Wba, Shu, ""));
        Assert.Equal("WBA 1-0 SHU  FT", done.Text);
        Assert.True(done.Final);
    }

    [Fact]
    public void The_game_on_a_channel_is_found_from_its_programme_description()
    {
        var games = new[] { Game("a", GameState.In, Team("9", "Leeds United", "LEE"), Team("8", "Hull City", "HUL")), Game("b", GameState.In, Wba, Shu) };
        var found = Scoreboard.GameOn(games, "Live EFL", "West Brom play host to Sheffield United at the Hawthorns.");
        Assert.Equal("b", found?.Id);
        Assert.Null(Scoreboard.GameOn(games, "Sports Centre", "All the day's news."));
        Assert.Null(Scoreboard.GameOn(games, null, null));
    }

    [Fact]
    public void Lines_put_the_game_watched_first_then_live_ones_and_stop_at_the_limit()
    {
        var watched = Game("w", GameState.Pre, Wba, Shu);
        var games = new[]
        {
            Game("1", GameState.Pre, Team("3", "Hull City", "HUL"), Team("4", "Leeds United", "LEE")),
            Game("2", GameState.In, Team("5", "Cardiff City", "CAR"), Team("6", "Swansea City", "SWA"), "10'"),
            watched,
        };
        var lines = Scoreboard.Lines(games, watched, 2);
        Assert.Equal(2, lines.Count);
        Assert.True(lines[0].Watching);
        Assert.True(lines[1].Live);
    }

    private static List<StandingRow> League(int clubs) =>
        Enumerable.Range(1, clubs).Select(i => new StandingRow(i, $"Club {i}", null, 20, 10, 5, 5, (40 - i).ToString()) { Id = i.ToString() }).ToList();

    [Fact]
    public void A_long_table_is_cut_around_the_clubs_playing()
    {
        var rows = League(24);
        // With no game: the top of the table.
        Assert.Equal(new[] { 1, 2, 3, 4, 5 }, Scoreboard.Table(rows, null, 5).Select(r => r.Rank));

        // Clubs 14 and 16 playing: both are inside the window, and both are marked.
        var game = Game("g", GameState.In, Team("14", "Club 14", "C14"), Team("16", "Club 16", "C16"));
        var window = Scoreboard.Table(rows, game, 6);
        Assert.Equal(6, window.Count);
        Assert.Equal(new[] { 14, 16 }, window.Where(r => r.Highlight).Select(r => r.Rank));

        // Near the foot, the window stops at the last club instead of running off the end.
        var low = Game("g", GameState.In, Team("23", "Club 23", "C23"), Team("24", "Club 24", "C24"));
        var foot = Scoreboard.Table(rows, low, 6);
        Assert.Equal(24, foot[^1].Rank);
        Assert.Equal(6, foot.Count);
    }

    [Fact]
    public void A_table_in_groups_shows_the_group_of_the_game()
    {
        var rows = new List<StandingRow>
        {
            new(1, "A1", null, 5, 3, 1, 1, "10") { Id = "1", Group = "Group A" }, new(2, "A2", null, 5, 3, 0, 2, "9") { Id = "2", Group = "Group A" },
            new(1, "B1", null, 5, 4, 1, 0, "13") { Id = "3", Group = "Group B" }, new(2, "B2", null, 5, 2, 2, 1, "8") { Id = "4", Group = "Group B" },
        };
        var game = Game("g", GameState.In, Team("3", "B1", "B1"), Team("4", "B2", "B2"));
        Assert.Equal(new[] { "B1", "B2" }, Scoreboard.Table(rows, game, 10).Select(r => r.Team));
        Assert.Empty(Scoreboard.Table(new List<StandingRow>(), game, 10));
    }
}

public class ScoreboardSizeTests
{
    [Theory]
    [InlineData(100, 1.0)]
    [InlineData(150, 1.5)]
    [InlineData(40, 0.7)]
    [InlineData(300, 1.5)]
    public void The_panel_size_is_kept_to_a_usable_range(int percent, double expected) =>
        Assert.Equal(expected, new Tellie.Core.Settings.AppSettings { ScoreboardSizePercent = percent }.ScoreboardScale, 3);
}

public class LiveTableTests
{
    private static Competitor Side(string id, string name, string score) => new(id, name, name[..3].ToUpperInvariant(), score, null, false);

    private static Game Live(Competitor home, Competitor away, GameState state = GameState.In) =>
        new("g", "soccer/eng.1", "League", DateTimeOffset.UtcNow, state, "63'", home, away, Array.Empty<string>(), null);

    private static List<StandingRow> Table() => new()
    {
        new(1, "Alpha", null, 10, 8, 1, 1, "25") { Id = "1", GoalDiff = "+12", ZoneColour = "green", Zone = "Promotion" },
        new(2, "Bravo", null, 10, 7, 2, 1, "23") { Id = "2", GoalDiff = "+9" },
        new(3, "Charlie", null, 10, 6, 3, 1, "21") { Id = "3", GoalDiff = "+5" },
        new(4, "Delta", null, 10, 1, 1, 8, "4") { Id = "4", GoalDiff = "-14", ZoneColour = "red", Zone = "Relegation" },
    };

    [Fact]
    public void A_goal_in_a_game_in_progress_moves_the_table()
    {
        // Charlie are 1-0 up on Bravo: 21+3 = 24 above Bravo's 23, but still below Alpha's 25.
        var table = Scoreboard.LiveTable(Table(), new[] { Live(Side("3", "Charlie", "1"), Side("2", "Bravo", "0")) });
        Assert.Equal(new[] { "Alpha", "Charlie", "Bravo", "Delta" }, table.Select(r => r.Team));
        Assert.Equal(new[] { 1, 2, 3, 4 }, table.Select(r => r.Rank));
        var charlie = table.Single(r => r.Team == "Charlie");
        Assert.Equal((11, 7, "24", "+6"), (charlie.Played, charlie.Won, charlie.Points, charlie.GoalDiff));
        var bravo = table.Single(r => r.Team == "Bravo");
        Assert.Equal((11, 2, "23", "+8"), (bravo.Played, bravo.Lost, bravo.Points, bravo.GoalDiff));
    }

    [Fact]
    public void A_draw_gives_a_point_each_and_places_keep_their_meaning()
    {
        var table = Scoreboard.LiveTable(Table(), new[] { Live(Side("1", "Alpha", "2"), Side("4", "Delta", "2")) });
        Assert.Equal("26", table[0].Points);
        Assert.Equal("5", table.Single(r => r.Team == "Delta").Points);
        // Promotion belongs to first place and relegation to last, whoever holds them.
        Assert.Equal("Promotion", table[0].Zone);
        Assert.Equal("Relegation", table[^1].Zone);
    }

    [Fact]
    public void Games_not_in_progress_or_not_in_the_table_change_nothing()
    {
        var before = Table();
        Assert.Equal(before.Select(r => (r.Team, r.Points)), Scoreboard.LiveTable(before, new[] { Live(Side("3", "Charlie", "1"), Side("2", "Bravo", "0"), GameState.Post) }).Select(r => (r.Team, r.Points)));
        Assert.Equal(before.Select(r => (r.Team, r.Points)), Scoreboard.LiveTable(before, new[] { Live(Side("90", "Zulu", "3"), Side("91", "Yankee", "0")) }).Select(r => (r.Team, r.Points)));
        Assert.Empty(Scoreboard.LiveTable(new List<StandingRow>(), new[] { Live(Side("3", "Charlie", "1"), Side("2", "Bravo", "0")) }));
    }

    [Fact]
    public void Level_clubs_are_ordered_by_goal_difference_then_by_where_they_were()
    {
        // Bravo 23 (+9) and Charlie 21 (+5): Charlie win 5-0 and Bravo draw 0-0 puts them on 24 and 24; Charlie's difference is +10, Bravo's +9.
        var table = Scoreboard.LiveTable(Table(), new[] { Live(Side("3", "Charlie", "5"), Side("4", "Delta", "0")), Live(Side("2", "Bravo", "0"), Side("1", "Alpha", "0")) });
        Assert.Equal("Charlie", table[1].Team);
    }
}

public class JellyfinCategoryLabelTests
{
    [Fact]
    public void Jellyfin_is_named_only_beside_categories_that_are_not_Jellyfin()
    {
        Assert.Equal("", Tellie.Core.Channels.CategoryLabels.JellyfinPrefix(ProviderType.Jellyfin, new[] { ProviderType.Jellyfin }));
        Assert.Equal("", Tellie.Core.Channels.CategoryLabels.JellyfinPrefix(ProviderType.Jellyfin, new[] { ProviderType.Jellyfin, ProviderType.Jellyfin }));
        Assert.Equal("Jellyfin: ", Tellie.Core.Channels.CategoryLabels.JellyfinPrefix(ProviderType.Jellyfin, new[] { ProviderType.Jellyfin, ProviderType.Xtream }));
        Assert.Equal("", Tellie.Core.Channels.CategoryLabels.JellyfinPrefix(ProviderType.Xtream, new[] { ProviderType.Jellyfin, ProviderType.Xtream }));
    }
}
