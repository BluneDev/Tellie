using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Microsoft.Extensions.DependencyInjection;
using Tellie.App.Infrastructure;
using Tellie.App.Linux;
using Tellie.App.ViewModels;
using Xunit;

namespace Tellie.Linux.Tests;

/// <summary>Settings opens on square panels; a panel opens its settings and Back returns to it.</summary>
public class SettingsTilesTests
{
    private static SettingsScreen Open(int width = 960, int height = 540)
    {
        var services = LinuxServices.Build();
        var screen = new SettingsScreen(services.GetRequiredService<SettingsViewModel>(), services);
        new Window { Content = screen, Width = width, Height = height }.Show();
        Dispatcher.UIThread.RunJobs();
        return screen;
    }

    private static List<Button> Tiles(SettingsScreen screen) =>
        screen.GetVisualDescendantsOf<Button>().Where(b => b.Classes.Contains("tile") && b.IsEffectivelyVisible).ToList();

    private static bool Shows(SettingsScreen screen, string text) =>
        screen.GetVisualDescendantsOf<TextBlock>().Any(t => t.Text == text && t.IsEffectivelyVisible);

    private static Button Tile(SettingsScreen screen, string key) => Tiles(screen).Single(b => b.Tag as string == key);

    private static void Click(Button b)
    {
        b.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Dispatcher.UIThread.RunJobs();
    }

    [AvaloniaFact]
    public void It_opens_on_a_square_panel_for_every_section()
    {
        var screen = Open();

        Assert.Equal(SettingsSections.All.Select(s => s.Key), Tiles(screen).Select(b => (string)b.Tag!));
        Assert.All(Tiles(screen), t => Assert.Equal(t.Bounds.Width, t.Bounds.Height));
        Assert.Empty(screen.GetVisualDescendantsOf<Button>().Where(b => b.Classes.Contains("row") && b.IsEffectivelyVisible));
    }

    [AvaloniaFact]
    public void The_panels_sit_in_three_named_boxes_that_all_fit_without_scrolling()
    {
        var screen = Open();

        Border Box(string key) => Avalonia.VisualTree.VisualExtensions.GetVisualAncestors(Tile(screen, key)).OfType<Border>().First(b => b.Classes.Contains("group"));
        Assert.Same(Box("playlists"), Box("sync"));
        Assert.Same(Box("live"), Box("recording"));
        Assert.Same(Box("appearance"), Box("about"));
        Assert.Equal(3, Tiles(screen).Select(t => Box((string)t.Tag!)).Distinct().Count());
        foreach (var name in new[] { "Content", "Watching", "General" }) Assert.True(Shows(screen, name), name);
        var home = Avalonia.VisualTree.VisualExtensions.GetVisualAncestors(Tile(screen, "about")).OfType<ScrollViewer>().First();
        Assert.True(home.Extent.Height <= home.Viewport.Height, $"{home.Extent.Height} in {home.Viewport.Height}");
    }

    [AvaloniaFact]
    public void A_panel_opens_its_settings_and_back_returns_to_it()
    {
        var screen = Open();

        Click(Tile(screen, "live"));
        Assert.Empty(Tiles(screen));
        Assert.True(Shows(screen, "Play on Start"));

        Assert.True(screen.HandleBack());
        Dispatcher.UIThread.RunJobs();

        Assert.False(Shows(screen, "Play on Start"));
        Assert.True(Tile(screen, "live").IsFocused);
    }

    [AvaloniaTheory]
    [InlineData("guide", "Wrap Around Channel List")]
    [InlineData("guide", "Hold Back for What's Playing")]
    [InlineData("guide", "Navigation Hints")]
    [InlineData("guide", "Switch Channel For Reminders")]
    [InlineData("guide", "Send a Test Reminder")]
    [InlineData("channels", "Channel Count In Categories")]
    [InlineData("vod", "Skip Step: Films and Series")]
    [InlineData("vod", "Recently Added Row")]
    [InlineData("live", "Skip Step: Catch-Up")]
    [InlineData("live", "Skip Step: Paused Live TV")]
    [InlineData("picture", "Dolby And DTS Passthrough")]
    [InlineData("picture", "Film and Series Audio")]
    [InlineData("sports", "Remind Me")]
    public void A_setting_is_under_the_section_it_belongs_to(string section, string setting)
    {
        var screen = Open();

        foreach (var s in SettingsSections.All)
        {
            screen.Show(s.Key);
            Dispatcher.UIThread.RunJobs();
            Assert.True(Shows(screen, setting) == (s.Key == section), $"{setting} under {s.Key}");
        }
    }
}
