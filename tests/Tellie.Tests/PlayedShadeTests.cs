using System.Globalization;
using Tellie.Core.Settings;
using Xunit;

namespace Tellie.Tests;

/// <summary>The part of a programme already shown is a wash of one colour over the cell: it must stay in the theme's hue.</summary>
public class PlayedShadeTests
{
    private static (int R, int G, int B) Rgb(string hex)
    {
        var v = int.Parse(hex[^6..], NumberStyles.HexNumber);
        return (v >> 16, (v >> 8) & 255, v & 255);
    }

    [Fact]
    public void Blue_washes_the_played_part_in_a_lighter_blue_not_its_amber_accent()
    {
        var blue = ScreenPalettes.For(ThemeId.CelestialGlass)!;
        var (r, g, b) = Rgb(blue.Played);
        Assert.True(b > r && b > g, blue.Played);
        Assert.Equal("#E5A00D", blue.Accent); // badges and the like keep the amber
    }

    [Fact]
    public void Purple_keeps_washing_it_in_its_accent()
    {
        var purple = ScreenPalettes.For(ThemeId.Purple)!;
        Assert.Equal(purple.Accent, purple.Played);
    }
}
