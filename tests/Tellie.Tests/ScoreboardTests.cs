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
