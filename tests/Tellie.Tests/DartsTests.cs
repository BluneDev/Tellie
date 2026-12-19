using System.Net;
using Tellie.Core.Sports;

namespace Tellie.Tests;

public class DartsTests
{
    private static readonly League Worlds = EspnClient.Leagues.Single(l => l.Key == "darts/pdc-world-championship");

    /// <summary>The shape of the scores service's answer, cut down: a day with finished and upcoming matches, and another tournament's.</summary>
    private const string Answer = """
    {"eventGroups":[{"displayLabel":"Saturday 19th December 2026","secondaryGroups":[{"displayLabel":"World Darts Championship - Round of 128","events":[
      {"id":"E2","startDateTime":"2026-12-19T12:30:00.000+00:00","status":"PreEvent",
       "tournament":{"urn":"urn:bbc:sportsdata:darts:tournament:pdc-world-championship"},"round":{"fullName":"Round of 128"},
       "venue":{"name":"Alexandra Palace"},
       "home":{"id":"P1","fullName":"Richard Veenstra","shortName":"Richard Veenstra","score":"-"},
       "away":{"id":"P2","fullName":"Some Player","shortName":"Some Player","score":"-"}},
      {"id":"E1","startDateTime":"2026-12-19T12:45:00.000+00:00","status":"PostEvent",
       "tournament":{"urn":"urn:bbc:sportsdata:darts:tournament:pdc-world-championship"},"round":{"fullName":"Round of 128"},
       "home":{"id":"P3","fullName":"Brendan Dolan","shortName":"Brendan Dolan","score":"2"},
       "away":{"id":"P4","fullName":"Ryuta Arihara","shortName":"Ryuta Arihara","score":"3"}},
      {"id":"E3","startDateTime":"2026-12-19T13:00:00.000+00:00","status":"PostEvent",
       "tournament":{"urn":"urn:bbc:sportsdata:darts:tournament:world-masters"},"round":{"fullName":"Final"},
       "home":{"id":"P5","fullName":"Other","shortName":"Other","score":"1"},
       "away":{"id":"P6","fullName":"Event","shortName":"Event","score":"0"}}
    ]}]}]}
    """;

    private sealed class Scores(string body) : HttpMessageHandler
    {
        public List<Uri> Asked { get; } = new();
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Asked.Add(request.RequestUri!);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body) });
        }
    }

    [Fact]
    public void The_world_championship_is_listed_as_a_darts_competition()
    {
        Assert.Equal("Darts", Worlds.Sport);
        Assert.True(EspnClient.IsDarts(Worlds));
        Assert.False(EspnClient.IsDarts(EspnClient.Leagues[0]));
    }

    [Fact]
    public void Matches_become_games_with_scores_only_once_played_and_other_tournaments_are_left_out()
    {
        var games = EspnClient.ParseDarts(Answer, Worlds);
        Assert.Equal(new[] { "E2", "E1" }, games.Select(g => g.Id));

        var played = games[1];
        Assert.Equal(GameState.Post, played.State);
        Assert.Equal(("Brendan Dolan", "2", false), (played.Home.Name, played.Home.Score, played.Home.Winner));
        Assert.Equal(("Ryuta Arihara", "3", true), (played.Away.Name, played.Away.Score, played.Away.Winner));
        Assert.Equal("Full time", played.StatusText);

        var coming = games[0];
        Assert.Equal(GameState.Pre, coming.State);
        Assert.Null(coming.Home.Score);
        Assert.Equal("Round of 128", coming.StatusText);
        Assert.Equal("Alexandra Palace", coming.Venue);
        Assert.Equal(new DateTimeOffset(2026, 12, 19, 12, 30, 0, TimeSpan.Zero), coming.Start);
    }

    [Fact]
    public void A_broken_answer_gives_no_games_instead_of_an_error()
    {
        Assert.Empty(EspnClient.ParseDarts("<html>nope", Worlds));
        Assert.Empty(EspnClient.ParseDarts("{}", Worlds));
    }

    [Fact]
    public async Task A_day_and_a_month_are_asked_for_from_the_scores_service_not_ESPN()
    {
        var scores = new Scores(Answer);
        var espn = new EspnClient(new HttpClient(scores));
        var day = await espn.GetGamesAsync(Worlds, new DateOnly(2026, 12, 19));
        var month = await espn.GetMonthAsync(Worlds, new DateOnly(2026, 12, 19));
        Assert.Equal(2, day.Count);
        Assert.Equal(2, month.Count);
        Assert.All(scores.Asked, u => Assert.Equal("web-cdn.api.bbci.co.uk", u.Host));
        Assert.Contains("selectedStartDate=2026-12-19&selectedEndDate=2026-12-19", scores.Asked[0].Query);
        Assert.Contains("selectedStartDate=2026-12-01&selectedEndDate=2026-12-31", scores.Asked[1].Query);
    }

    [Fact]
    public async Task Darts_has_no_table()
    {
        var scores = new Scores(Answer);
        Assert.Empty(await new EspnClient(new HttpClient(scores)).GetStandingsAsync(Worlds));
        Assert.Empty(scores.Asked);
    }
}
