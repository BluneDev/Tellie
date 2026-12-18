using Tellie.Core.Settings;

namespace Tellie.Tests;

public class ScreenPaletteTests
{
    public static TheoryData<ThemeId> Themes()
    {
        var data = new TheoryData<ThemeId>();
        foreach (var id in ScreenPalettes.Colours) data.Add(id);
        return data;
    }

    [Fact]
    public void Lists_purple_first_the_default_then_blue_green_red_black_white_and_slate()
    {
        Assert.Equal(
            new[] { ThemeId.Purple, ThemeId.CelestialGlass, ThemeId.Green, ThemeId.Red, ThemeId.Black, ThemeId.White, ThemeId.Slate },
            ScreenPalettes.Colours);
        Assert.Null(ScreenPalettes.For(ThemeId.Teletext));
    }

    [Theory]
    [MemberData(nameof(Themes))]
    public void Text_is_readable_everywhere_it_is_drawn(ThemeId id)
    {
        var p = ScreenPalettes.For(id)!;
        foreach (var back in new[] { p.Top, p.Middle, p.Bottom, p.Page })
        {
            Readable(4.5, p.Text, back, $"text on {back}");
            Readable(4.5, p.Text, Contrast.Over(p.Cell, back), $"text on a guide cell over {back}");
            Readable(3, Contrast.Faded(p.Text, 0x9E), back, $"muted text on {back}");
        }
        Readable(4.5, p.Text, p.Card, "text on a card");
        Readable(4.5, p.Text, Contrast.Over(p.Panel, p.Page), "text on the side panel");
        Readable(4.5, p.OnFocus, p.Focus, "text on the highlight");
        Readable(3, p.Accent, p.Card, "accent on a card");
        Readable(3, p.Accent, Contrast.Over(p.Cell, p.Middle), "accent on a guide cell");
    }

    [Theory]
    [InlineData("#000000", "#FFFFFF", 21)]
    [InlineData("#FFFFFF", "#FFFFFF", 1)]
    [InlineData("#767676", "#FFFFFF", 4.54)]
    public void Contrast_follows_the_web_definition(string a, string b, double expected) =>
        Assert.Equal(expected, Contrast.Ratio(a, b), 2);

    [Fact]
    public void A_see_through_colour_is_mixed_with_what_is_behind_it() =>
        Assert.Equal("#808080", Contrast.Over("#80FFFFFF", "#000000"));

    private static void Readable(double least, string fore, string back, string what)
    {
        var got = Contrast.Ratio(fore, back);
        Assert.True(got >= least, $"{what}: {got:0.00} is under {least}");
    }
}
