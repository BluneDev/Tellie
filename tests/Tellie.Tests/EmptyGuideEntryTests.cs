using Tellie.Core.Epg;
using Tellie.Core.Models;
using Xunit;

namespace Tellie.Tests;

/// <summary>
/// A provider's own guide can list a channel and send nothing for it ("TNTSport1.uk"), while another guide has the programmes under
/// its own spelling ("TNT Sports 1 HD"). The channel's id matches the empty entry; that must not stop the name being tried.
/// </summary>
public class EmptyGuideEntryTests
{
    private static EpgChannel Guide(long source, string id, string name, bool empty) =>
        new() { SourceId = source, XmltvId = id, DisplayName = name, NormalisedName = NameNormaliser.Normalise(name), NoProgrammes = empty };

    private static readonly EpgChannel[] Both =
    {
        Guide(4, "TNTSport1.uk", "UK: TNT SPORTS 1 SD", empty: true),   // the playlist's own guide: the channel is listed, nothing in it
        Guide(5, "TNT.Sports.1.HD.uk", "TNT Sports 1 HD", empty: false), // the UK guide
    };

    private static EpgLink? Link(Channel channel, params EpgChannel[] guide) =>
        EpgMatcher.Match(new[] { channel }, new long[] { 4, 5 }, guide).SingleOrDefault();

    [Fact]
    public void A_channel_whose_id_names_an_empty_entry_takes_the_guide_that_has_its_programmes()
    {
        var link = Link(new Channel { Id = 1, Name = "TNT SPORT 1", TvgId = "TNTSport1.uk" }, Both);
        Assert.Equal((5L, "TNT.Sports.1.HD.uk"), (link!.SourceId, link.XmltvId));
    }

    [Fact]
    public void An_id_that_names_an_entry_with_programmes_still_wins()
    {
        var withProgrammes = new[] { Guide(4, "TNTSport1.uk", "UK: TNT SPORTS 1 SD", empty: false), Both[1] };
        var link = Link(new Channel { Id = 1, Name = "TNT SPORT 1", TvgId = "TNTSport1.uk" }, withProgrammes);
        Assert.Equal((4L, "TNTSport1.uk"), (link!.SourceId, link.XmltvId));
    }

    [Fact]
    public void An_empty_entry_is_kept_when_nothing_better_exists()
    {
        var link = Link(new Channel { Id = 1, Name = "TNT SPORT 1", TvgId = "TNTSport1.uk" }, Both[0]);
        Assert.Equal("TNTSport1.uk", link!.XmltvId);
    }

    [Theory]
    [InlineData("TNT SPORT 1")]
    [InlineData("TNT SPORTS 1")]
    [InlineData("TNT Sport 1 SD")]
    public void Sport_and_sports_are_the_same_word_in_a_channel_name(string name) =>
        Assert.Equal("TNT.Sports.1.HD.uk", Link(new Channel { Id = 1, Name = name }, Both[1])!.XmltvId);

    [Fact]
    public void Sport_and_sports_do_not_join_other_channels()
    {
        Assert.Null(Link(new Channel { Id = 1, Name = "TNT SPORT 2" }, Both[1]));
        Assert.Null(Link(new Channel { Id = 1, Name = "Eurosport 1" }, Both[1]));
    }
}
