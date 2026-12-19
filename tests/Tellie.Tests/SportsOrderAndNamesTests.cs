using Tellie.Core.Models;
using Tellie.Core.Sports;
using Xunit;

namespace Tellie.Tests;

public class SportsOrderAndNamesTests
{
    private static Game Soccer(string home, string away) =>
        new("g1", "soccer/eng.1", "Premier League", DateTimeOffset.UtcNow, GameState.In, "17'",
            new Competitor("1", home, "", null, null, false), new Competitor("2", away, "", null, null, false), Array.Empty<string>(), null);

    private static List<Channel> Channels(params string[] names) => names.Select((n, i) => new Channel { Id = i + 1, Name = n }).ToList();

    // ---- club names -----------------------------------------------------------------------------------------------------

    [Fact]
    public void A_channel_says_Bournemouth_where_the_score_service_says_AFC_Bournemouth()
    {
        var channels = Channels("US (Peacock 007) Bournemouth v. Coventry City (2026-12-19 09:50:05)", "AU (STAN 46) Tottenham Hotspur v Bournemouth");
        var found = SportsChannelMatcher.ByClubName(Soccer("AFC Bournemouth", "Coventry City"), channels);
        Assert.Equal(new long[] { 1 }, found.Select(c => c.Id));
    }

    [Fact]
    public void A_club_channel_with_fc_left_off_still_matches()
    {
        var found = SportsChannelMatcher.ByClubName(Soccer("AFC Bournemouth", "Coventry City"), Channels("EPL BOURNEMOUTH", "EPL BRENTFORD"));
        Assert.Equal(new long[] { 1 }, found.Select(c => c.Id));
    }

    [Fact]
    public void Man_City_and_Man_United_are_not_mixed_up()
    {
        var game = Soccer("Manchester City", "Hull City");
        Assert.Empty(SportsChannelMatcher.ByClubName(game, Channels("Manchester United v Hull City 20:00")));
    }

    [Fact]
    public void Fixture_channels_finds_only_a_channel_naming_both_sides()
    {
        var channels = Channels("EPL AFC BOURNEMOUTH", "US (Peacock 007) Bournemouth v. Coventry City (2026-12-19 09:50:05)", "Bournemouth v Spurs 12:30");
        Assert.Equal(new long[] { 2 }, SportsChannelMatcher.ByFixtureName(Soccer("AFC Bournemouth", "Coventry City"), channels).Select(c => c.Id));
        Assert.Empty(SportsChannelMatcher.ByFixtureName(Soccer("AFC Bournemouth", "Coventry City") with { LeagueKey = "cricket/1" }, channels));
    }

    // ---- league order ---------------------------------------------------------------------------------------------------

    private static readonly League A = new("a", "A", "Football"), B = new("b", "B", "Football"), C = new("c", "C", "Football"), D = new("d", "D", "Football");

    [Fact]
    public void With_no_saved_order_followed_leagues_come_first_in_the_usual_order()
    {
        var shown = LeagueOrder.Apply(new[] { A, B, C, D }, Array.Empty<string>(), l => l == C || l == B);
        Assert.Equal(new[] { "b", "c", "a", "d" }, shown.Select(l => l.Key));
    }

    [Fact]
    public void A_saved_order_wins_and_leagues_it_does_not_name_follow()
    {
        var shown = LeagueOrder.Apply(new[] { A, B, C, D }, new[] { "d", "a" }, l => l == C);
        Assert.Equal(new[] { "d", "a", "c", "b" }, shown.Select(l => l.Key));
    }

    [Theory]
    [InlineData("c", 0, "c,a,b,d")]
    [InlineData("a", 2, "b,c,a,d")]
    [InlineData("a", 99, "b,c,d,a")]
    [InlineData("d", -5, "d,a,b,c")]
    public void Moving_a_league_puts_it_at_that_place(string key, int to, string expected)
    {
        var moved = LeagueOrder.Move(Array.Empty<string>(), new[] { "a", "b", "c", "d" }, key, to);
        Assert.Equal(expected.Split(','), moved);
    }

    [Fact]
    public void Moving_keeps_the_places_of_leagues_in_other_sports()
    {
        var moved = LeagueOrder.Move(new[] { "x", "a", "y", "b" }, new[] { "a", "b" }, "b", 0);
        Assert.Equal(new[] { "b", "a", "x", "y" }, moved);
    }

    [Fact]
    public void A_key_that_is_not_shown_changes_nothing()
    {
        var shown = new[] { "a", "b" };
        Assert.Equal(shown, LeagueOrder.Move(Array.Empty<string>(), shown, "zzz", 0));
    }
}
