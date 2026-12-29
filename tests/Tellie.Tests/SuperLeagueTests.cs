using Tellie.Core.Sports;

namespace Tellie.Tests;

/// <summary>Super League comes from the same scores data as darts, which holds every rugby league competition at once.</summary>
public class SuperLeagueTests
{
    private const string Day = """
    { "eventGroups": [ { "secondaryGroups": [ { "events": [
      { "id": "a", "startDateTime": "2026-09-04T18:00:00.000+01:00", "status": "PostEvent", "tournament": { "urn": "urn:bbc:sportsdata:rugby-league:tournament:super-league" },
        "home": { "fullName": "Harbour Hawks", "score": "30" }, "away": { "fullName": "Meadow Bulls", "score": "12" } },
      { "id": "b", "startDateTime": "2026-09-04T18:00:00.000+01:00", "status": "PostEvent", "tournament": { "urn": "urn:bbc:sportsdata:rugby-league:tournament:womens-super-league" },
        "home": { "fullName": "Other Side", "score": "4" }, "away": { "fullName": "Another", "score": "6" } }
    ] } ] } ] }
    """;

    [Fact]
    public void It_is_offered_and_only_its_own_games_are_listed()
    {
        var league = Assert.Single(EspnClient.Leagues, l => l.Name == "Super League");
        Assert.True(EspnClient.IsBbc(league));

        var game = Assert.Single(EspnClient.ParseBbc(Day, league));
        Assert.Equal(("Harbour Hawks", "30", "Meadow Bulls", "12", GameState.Post), (game.Home.Name, game.Home.Score, game.Away.Name, game.Away.Score, game.State));
        Assert.True(game.Home.Winner);
    }
}
