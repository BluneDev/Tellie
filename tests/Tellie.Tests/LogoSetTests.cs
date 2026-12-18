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

    private static readonly IReadOnlyDictionary<string, string> Families = LogoSet.Build(new[]
    {
        "countries/united-kingdom/sky-sports-icon-uk.png",
        "countries/united-kingdom/hd/sky-sports-uhd-uk.png",
        "countries/united-kingdom/sky-sports-f1-uk.png",
        "countries/united-kingdom/bbc-icon-uk.png",
        "countries/united-kingdom/sky-sports-main-event-uk.png",
    }, "united-kingdom");

    // Sky renamed its numbered channels, so the free set has none for them; providers still use the numbers.
    [Theory]
    [InlineData("SKY SPORTS 1")]
    [InlineData("NOW: SKY SPORTS 2 HD")]
    [InlineData("SKY SPORTS 1 &")]
    [InlineData("SKY SPORTS 12 4K")]
    public void A_numbered_channel_takes_its_familys_logo(string channel) =>
        Assert.Equal("countries/united-kingdom/sky-sports-icon-uk.png", LogoSet.Match(Families, channel));

    [Fact]
    public void Stray_symbols_after_a_name_are_ignored() =>
        Assert.Equal("countries/united-kingdom/sky-sports-main-event-uk.png", LogoSet.Match(Families, "SKY SPORTS MAIN EVENT &"));

    [Theory]
    [InlineData("TNT SPORT 1", "countries/united-kingdom/tnt-sports-1-uk.png")]
    [InlineData("TNT SPORT ULTIMATE", "countries/united-kingdom/tnt-sports-ultimate-uk.png")]
    public void Sport_and_sports_are_the_same(string channel, string expected) =>
        Assert.Equal(expected, LogoSet.Match(LogoSet.Build(new[]
        {
            "countries/united-kingdom/tnt-sports-1-uk.png",
            "countries/united-kingdom/tnt-sports-ultimate-uk.png",
        }, "united-kingdom"), channel));

    // One word is too little to go by: "BBC 2" is its own channel, not just more BBC.
    [Theory]
    [InlineData("BBC 2")]
    [InlineData("SKY SPORTS 90S REWIND")]
    public void Only_a_family_of_two_words_or_more_is_borrowed(string channel) => Assert.Null(LogoSet.Match(Families, channel));

    [Theory]
    [InlineData("FOX")]                // only another country has one: better the playlist's own than a wrong one
    [InlineData("SKY SPORTS RACING")]
    [InlineData("")]
    public void A_channel_without_a_certain_match_keeps_its_own(string channel) => Assert.Null(LogoSet.Match(Set, channel));
}
