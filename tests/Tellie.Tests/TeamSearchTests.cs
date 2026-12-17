using System.Net;
using Tellie.Core.Sports;
using Xunit;

namespace Tellie.Tests;

public class TeamSearchTests
{
    private const string Results = """
        {"count":5,"items":[
          {"id":"352","displayName":"Wrexham","type":"team","sport":"soccer","league":"eng.2","defaultLeagueSlug":"eng.2",
           "logos":[{"href":"https://a.example/352.png"}]},
          {"id":"131811","displayName":"Wrexham","type":"team","sport":"soccer","league":"uefa.wchampions_qual","defaultLeagueSlug":"uefa.wchampions_qual"},
          {"id":"21233","displayName":"Queens Park Rangers","type":"team","sport":"soccer","league":"eng.w.fa","defaultLeagueSlug":"eng.w.fa"},
          {"id":"13","displayName":"New York Rangers","type":"team","sport":"hockey","league":"nhl","defaultLeagueSlug":"nhl"},
          {"id":"2613","displayName":"Cove Rangers","type":"team","sport":"soccer","league":"sco.3","defaultLeagueSlug":"sco.3"}
        ]}
        """;

    [Fact]
    public void A_search_lists_mens_football_clubs_with_where_they_play()
    {
        var hits = EspnClient.ParseTeamSearch(Results);
        Assert.Equal(new[] { "Wrexham", "Cove Rangers" }, hits.Select(h => h.Name));
        Assert.Equal(new TeamHit("352", "Wrexham", "eng.2", "Championship", "https://a.example/352.png"), hits[0]);
        Assert.Equal("Scottish League One", hits[1].Competition);
        Assert.Equal("Wales", EspnClient.LeagueFor("wal.1").Name); // unnamed here: the country will do
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("{}")]
    public void A_reply_that_makes_no_sense_finds_nothing(string reply) => Assert.Empty(EspnClient.ParseTeamSearch(reply));

    private sealed class OnlyLeagueTwoScotland : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) => Task.FromResult(
            new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(request.RequestUri!.AbsolutePath.Contains("/soccer/sco.3/scoreboard") ? """
                    {"events":[{"id":"1","date":"2026-12-19T15:00Z","status":{"type":{"state":"pre"}},"competitions":[{"competitors":[
                      {"homeAway":"home","team":{"id":"2613","displayName":"Cove Rangers"}},
                      {"homeAway":"away","team":{"id":"9","displayName":"Alloa Athletic"}}]}]}]}
                    """ : "{}"),
            });
    }

    [Fact]
    public async Task A_followed_club_from_an_unlisted_league_still_has_a_next_game()
    {
        var espn = new EspnClient(new HttpClient(new OnlyLeagueTwoScotland()));
        var next = await espn.GetNextGamesAsync(new[] { "Cove Rangers" }, Array.Empty<string>(),
            new DateTimeOffset(2026, 12, 17, 12, 0, 0, TimeSpan.Zero), homeLeagues: new[] { "sco.3" });
        Assert.Equal("Alloa Athletic", next["Cove Rangers"]?.Away.Name);
    }
}
