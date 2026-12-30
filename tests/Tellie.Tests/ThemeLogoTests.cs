using Tellie.App.Infrastructure;
using Tellie.Core.Settings;
using Xunit;

namespace Tellie.Tests;

public class ThemeLogoTests
{
    private static string Repo()
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (folder != null && !File.Exists(Path.Combine(folder.FullName, "Tellie.sln"))) folder = folder.Parent;
        return folder!.FullName;
    }

    [Fact]
    public void Every_theme_has_its_own_logo_on_every_platform()
    {
        var names = ThemeCatalogue.All.Select(t => ThemeLogo.For(t.Id).Name).ToList();
        Assert.Equal(15, names.Distinct().Count());
        foreach (var name in names)
        {
            Assert.True(File.Exists(Path.Combine(Repo(), "src", "Tellie.App", "Resources", "logos", name + ".png")), name + " for Windows and Linux");
            var res = Path.Combine(Repo(), "android", "app", "src", "main", "res");
            Assert.True(File.Exists(Path.Combine(res, "drawable-xhdpi", "logo_" + name + ".png")), name + " for Android");
            Assert.True(File.Exists(Path.Combine(res, "drawable-nodpi", "opening_logo_" + name + ".png")), name + " for the Android opening");
        }
    }

    [Theory]
    [InlineData(ThemeId.Purple, "purple")]
    [InlineData(ThemeId.CelestialGlass, "blue")]
    [InlineData(ThemeId.TvFriend, "sunburst")]
    [InlineData(ThemeId.Teletext, "terminal")]
    public void The_logo_is_called_after_its_theme(ThemeId theme, string name) => Assert.Equal(name, ThemeLogo.For(theme).Name);
}
