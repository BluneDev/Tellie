using Tellie.Core.Channels;
using Xunit;

namespace Tellie.Tests;

public class LogoSetTests
{
    private static readonly IReadOnlyDictionary<string, string> Set = LogoSet.Build(new[]
    {
        "countries/united-kingdom/bbc-one-uk.png",
        "countries/united-kingdom/bbc-one-scotland-uk.png",
        "countries/united-kingdom/bbc-three-cbbc-uk.png",
        "countries/united-kingdom/hd/itv-1-hd-uk.png",
        "countries/united-kingdom/itv-1-uk.png",
        "countries/united-kingdom/hd/itv-quiz-hd-uk.png",
        "countries/united-kingdom/itv-3-uk.png",
        "countries/united-kingdom/channel-4-uk.png",
        "countries/united-kingdom/channel-4-plus-uk.png",
        "countries/united-states/fox-us.png",
        "countries/united-kingdom/readme.txt",
    }, "united-kingdom");

    [Theory]
    [InlineData("BBC ONE LONDON 4K", "countries/united-kingdom/bbc-one-uk.png")]
    [InlineData("BBC 1 HD", "countries/united-kingdom/bbc-one-uk.png")]
    [InlineData("BBC ONE SCOTLAND", "countries/united-kingdom/bbc-one-scotland-uk.png")]
    [InlineData("BBC 3 / CBBC HD", "countries/united-kingdom/bbc-three-cbbc-uk.png")]
    [InlineData("ITV 1 4K", "countries/united-kingdom/itv-1-uk.png")]
    [InlineData("UK : ITV QUIZ 4K", "countries/united-kingdom/hd/itv-quiz-hd-uk.png")]
    [InlineData("CHANNEL 4 +1", "countries/united-kingdom/channel-4-plus-uk.png")]
    [InlineData("ITV 3+1", "countries/united-kingdom/itv-3-uk.png")]
    public void A_channel_finds_its_logo_however_the_provider_names_it(string channel, string expected) =>
        Assert.Equal(expected, LogoSet.Match(Set, channel));

    [Theory]
    [InlineData("FOX")]                // only another country has one: better the playlist's own than a wrong one
    [InlineData("SKY SPORTS RACING")]
    [InlineData("")]
    public void A_channel_without_a_certain_match_keeps_its_own(string channel) => Assert.Null(LogoSet.Match(Set, channel));
}
