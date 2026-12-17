using System.Net;
using Tellie.Core.Sports;

namespace Tellie.Tests;

public class NextGameTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 17, 12, 0, 0, TimeSpan.Zero);

    private static Game Match(string home, string away, DateTimeOffset start, GameState state = GameState.Pre) =>
        new(home + start.Ticks, "soccer/eng.2", "Championship", start, state, "",
            new Competitor("1", home, "", null, null, false), new Competitor("2", away, "", null, null, false), Array.Empty<string>(), null);

    [Fact]
    public void The_next_game_is_the_soonest_one_still_to_be_played_or_being_played()
    {
        var games = new[]
        {
            Match("Sheffield United", "Old", Now.AddDays(-3), GameState.Post),
            Match("Later", "Sheffield United", Now.AddDays(9)),
            Match("Sheffield United", "Soon", Now.AddDays(2)),
            Match("Someone", "Else", Now.AddDays(1)),
        };
        Assert.Equal("Soon", NextGames.For("Sheffield United", games, Now)!.Away.Name);
        var live = games.Append(Match("On", "Sheffield United", Now.AddHours(-1), GameState.In));
        Assert.Equal("On", NextGames.For("Sheffield United", live, Now)!.Home.Name);
        Assert.Null(NextGames.For("Nobody", games, Now));
    }

    [Theory]
    [InlineData(0, "Today")]
    [InlineData(1, "Tomorrow")]
    [InlineData(9, "In 9 days")]
    public void Says_how_long_there_is_to_wait(int days, string said) => Assert.Equal(said, NextGames.Countdown(Now.AddDays(days), Now));

    [Fact]
    public void Finds_the_club_channels_of_the_two_teams_in_a_football_match()
    {
        var channels = new[] { "CHAMP: WEST BROMWICH ALBION", "L1: SHEFFIELD WEDNESDAY", "BBC RADIO SHEFFIELD", "CHAMP: SHEFFIELD UNITED",
            "PSF03 16:00 Sheffield United vs Strasbourg", "EFL 04 20:00 West Bromwich Albion v Sheffield United" }
            .Select((n, i) => new Tellie.Core.Models.Channel { Id = i + 1, Name = n }).ToList();
        var game = Match("West Bromwich Albion", "Sheffield United", Now.AddDays(1));
        // An event channel for another fixture does not count, though one for this fixture does.
        Assert.Equal(new long[] { 1, 4, 6 }, SportsChannelMatcher.ByClubName(game, channels).Select(c => c.Id));
        // A country would match half the list, so only football clubs are looked for this way.
        Assert.Empty(SportsChannelMatcher.ByClubName(game with { LeagueKey = "cricket/8676" }, channels));
    }

    private sealed class Months : HttpMessageHandler
    {
        public List<string> Asked { get; } = new();
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var url = request.RequestUri!.ToString();
            lock (Asked) Asked.Add(url);
            var json = url.Contains("eng.2") && url.Contains("dates=202701")
                ? """{"events":[{"id":"9","date":"2027-01-01T17:30Z","status":{"type":{"state":"pre"}},"competitions":[{"competitors":[{"homeAway":"home","team":{"displayName":"Sheffield United"}},{"homeAway":"away","team":{"displayName":"Derby County"}}]}]}]}"""
                : "{}";
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json) });
        }
    }

    [Fact]
    public async Task Looks_month_by_month_until_each_followed_team_has_a_game()
    {
        var handler = new Months();
        var next = await new EspnClient(new HttpClient(handler)).GetNextGamesAsync(new[] { "Sheffield United" }, new[] { "soccer/eng.2" }, Now);
        Assert.Equal("Derby County", next["Sheffield United"]!.Away.Name);
        Assert.Contains(handler.Asked, u => u.Contains("dates=202612"));
        Assert.DoesNotContain(handler.Asked, u => u.Contains("dates=202702"));   // found, so no further
        Assert.DoesNotContain(handler.Asked, u => u.Contains("basketball"));     // nor in other sports
    }
}
