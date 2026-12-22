using Tellie.Core.Channels;

namespace Tellie.Tests;

public sealed class NameCaseTests
{
    [Theory]
    [InlineData("BBC ONE HD", "BBC One HD")]
    [InlineData("SKY NEWS (720p)", "Sky News (720p)")]
    [InlineData("UK: SKY SPORTS F1", "UK: Sky Sports F1")]
    [InlineData("FR | CANAL+ SPORT", "FR | Canal+ Sport")]
    [InlineData("ITV4 +1", "ITV4 +1")]
    [InlineData("MEN'S HEALTH TV", "Men's Health TV")]
    [InlineData("A&E", "A&E")]
    [InlineData("TNT SPORTS 2 UHD", "TNT Sports 2 UHD")]
    [InlineData("THE HISTORY CHANNEL", "The History Channel")]
    [InlineData("Sky Sports MAIN EVENT", "Sky Sports MAIN EVENT")] // the playlist already chose its capitals
    [InlineData("", "")]
    public void Capitalises_only_names_written_all_in_capitals(string name, string expected) => Assert.Equal(expected, NameCase.Capitalise(name));
}
