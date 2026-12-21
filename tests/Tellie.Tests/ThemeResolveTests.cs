using Tellie.App.Infrastructure;
using Tellie.Core.Settings;

namespace Tellie.Tests;

public class ThemeResolveTests
{
    [Fact]
    public void Ocean_with_the_default_accent_uses_the_themes_own_colours()
    {
        var r = ThemeResolver.Resolve(new AppSettings { Theme = ThemeId.CelestialPlus, ThemeColour = ThemeColour.Default });
        Assert.Equal("#08121A", r.Bg);
        Assert.Equal("#22D3EE", r.Accent);
        Assert.True(r.Dark);
    }

    [Fact]
    public void A_chosen_accent_colour_replaces_the_themes_accent()
    {
        var r = ThemeResolver.Resolve(new AppSettings { Theme = ThemeId.CelestialPlus, ThemeColour = ThemeColour.Purple });
        Assert.Equal("#8B5CF6", r.Accent);
    }

    [Fact]
    public void A_custom_accent_takes_the_first_colour_of_the_list()
    {
        var r = ThemeResolver.Resolve(new AppSettings { Theme = ThemeId.CelestialPlus, ThemeColour = ThemeColour.Custom, CustomColours = "#112233, #445566" });
        Assert.Equal("#112233", r.Accent);
    }

    [Fact]
    public void A_light_theme_made_dark_gets_the_shared_dark_colours()
    {
        var r = ThemeResolver.Resolve(new AppSettings { Theme = ThemeId.TvFriend, ThemeDark = true });
        Assert.True(r.Dark);
        Assert.Equal("#2E1503", r.Bg); // Sunburst stays burnt orange
    }
}
