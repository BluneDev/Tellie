using Tellie.Core.Sports;
using Xunit;

namespace Tellie.Tests;

/// <summary>SportsHub's home page shows the chosen sport, not whatever is followed in another.</summary>
public class SportFilterTests
{
    private static IEnumerable<string> Keys(string sport, params string[] followed) => SportFilter.Featured(sport, followed).Select(l => l.Key);

    [Fact]
    public void Another_sport_followed_does_not_fill_this_one() =>
        Assert.Equal(new[] { "football/nfl", "football/college-football" }, Keys("American football", "soccer/eng.1"));

    [Fact]
    public void The_followed_competitions_of_the_sport_are_used() =>
        Assert.Equal(new[] { "soccer/eng.2" }, Keys("Football", "soccer/eng.2", "football/nfl"));

    [Fact]
    public void With_nothing_followed_football_shows_the_usual_two() =>
        Assert.Equal(new[] { "soccer/eng.1", "soccer/uefa.champions" }, Keys("Football"));

    [Theory]
    [InlineData(null, "football/nfl", "American football")]
    [InlineData("sco.3", null, "Football")]
    [InlineData("eng.2", "football/nfl", "Football")] // where the team was found counts for more
    [InlineData(null, null, "Football")]
    public void A_team_belongs_to_the_sport_it_plays(string? found, string? next, string sport) =>
        Assert.Equal(sport, SportFilter.SportOf(found, next));
}
