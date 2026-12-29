using Tellie.Core.Channels;

namespace Tellie.Tests;

/// <summary>Settings: hide tags such as "TOP -" or "UK:" at the start of film and series titles.</summary>
public class VodTitlesTests
{
    [Theory]
    [InlineData("TOP - The Long Night", "The Long Night")]
    [InlineData("NF | Harbour Lights", "Harbour Lights")]
    [InlineData("[EN] Quiet Water", "Quiet Water")]
    [InlineData("|UK| Quiet Water", "Quiet Water")]
    [InlineData("UK: Quiet Water", "Quiet Water")]
    [InlineData("TOP - NF - Quiet Water", "Quiet Water")]
    [InlineData("TRON: Legacy", "TRON: Legacy")]     // a longer word before a colon is the title
    [InlineData("CSI: Miami", "CSI: Miami")]
    [InlineData("Se7en", "Se7en")]
    [InlineData("UK: ", "UK: ")]                     // nothing would be left
    public void Tags_at_the_start_are_taken_off(string name, string expected) => Assert.Equal(expected, VodTitles.Strip(name));
}
