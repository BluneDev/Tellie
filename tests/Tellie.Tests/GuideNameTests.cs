using Tellie.Core.Epg;
using Tellie.Core.Models;
using Xunit;

namespace Tellie.Tests;

/// <summary>Names as a public UK playlist writes them, against names as the open-source UK guide writes them.</summary>
public class GuideNameTests
{
    private static List<EpgLink> Match(string channel, params string[] guide) => EpgMatcher.Match(
        new[] { new Channel { Id = 1, Name = channel } }, new long[] { 1 },
        guide.Select(n => new EpgChannel { SourceId = 1, XmltvId = n, DisplayName = n, NormalisedName = NameNormaliser.Normalise(n) }).ToList());

    [Theory]
    [InlineData("BBC One London HD (720p)", "BBC One Lon HD")]
    [InlineData("BBC One South (720p) [Geo-blocked]", "BBC One Sth HD")]
    [InlineData("BBC One North West HD [Geo-blocked]", "BBC One N West HD")]
    [InlineData("BBC One Northern Ireland (720p)", "BBC One NI HD")]
    [InlineData("BBC One East Midlands (720p)", "BBC One E Mid HD")]
    [InlineData("BBC One North East & Cumbria HD", "BBC One NE and C HD")]
    [InlineData("BBC One West Midlands (720p)", "BBC One WM HD")]
    [InlineData("BBC Two Wales (720p)", "BBC Two Wal HD")]
    [InlineData("BBC Scotland (720p)", "BBCScotlandHD")]
    [InlineData("BBC News UK HD (1080p)", "BBC NEWS HD")]
    [InlineData("Sky Sports F1 (720p)", "SkySp F1 HD")]
    [InlineData("Sky Sports Football", "SkySp Fball HD")]
    [InlineData("Nickelodeon (United Kingdom) (1080p)", "NickelodeonHD")]
    [InlineData("Cartoon Network (United Kingdom) (1080p)", "Cartoon Netwrk")]
    public void Matches_abbreviated_guide_names(string channel, string guide) => Assert.Equal(guide, Assert.Single(Match(channel, guide)).XmltvId);

    [Fact]
    public void A_bbc_channel_without_a_region_takes_london() =>
        Assert.Equal("BBC One Lon HD", Assert.Single(Match("BBC One (720p)", "BBC One Sth HD", "BBC One Lon HD")).XmltvId);

    [Theory]
    [InlineData("BBC One Wales", "BBC One Lon HD")]
    [InlineData("Sky Sports F1", "SkySp Golf HD")]
    [InlineData("BBC Two (720p)", "BBC One Lon HD")]
    public void Does_not_guess_a_different_channel(string channel, string guide) => Assert.Empty(Match(channel, guide));

    [Fact]
    public void An_exact_name_wins_over_a_looser_one() =>
        Assert.Equal("TBN UK", Assert.Single(Match("TBN UK (1080p)", "TBN", "TBN UK")).XmltvId);
}
