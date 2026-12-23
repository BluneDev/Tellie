using Tellie.Core.Vod;
using Xunit;

namespace Tellie.Tests;

public class CastListTests
{
    [Fact]
    public void The_names_come_apart_and_repeats_go() =>
        Assert.Equal(new[] { "Ann Shore", "Bo Lee", "Cy Marsh" }, CastList.Names(" Ann Shore, Bo Lee ,Cy Marsh / Bo Lee, , "));

    [Theory]
    [InlineData(null)]
    [InlineData("  ")]
    [InlineData("N/A")]
    public void Nothing_to_show_is_an_empty_list(string? cast) => Assert.Empty(CastList.Names(cast));

    [Fact]
    public void Twelve_at_most() => Assert.Equal(12, CastList.Names(string.Join(",", Enumerable.Range(1, 30).Select(i => "Name " + i))).Count);

    [Theory]
    [InlineData("Ann Shore", "AS")]
    [InlineData("cy de la marsh", "CM")]
    [InlineData("Madonna", "M")]
    [InlineData("Bo (voice) Lee", "BL")]
    public void Initials_stand_in_for_a_picture(string name, string initials) => Assert.Equal(initials, CastList.Initials(name));
}
