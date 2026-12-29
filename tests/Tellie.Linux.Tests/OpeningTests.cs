using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Microsoft.Extensions.DependencyInjection;
using Tellie.App.Linux;
using Tellie.App.ViewModels;
using Tellie.Core.Settings;
using Tellie.Playback;
using Xunit;

namespace Tellie.Linux.Tests;

/// <summary>The animation shown while Tellie opens.</summary>
public class OpeningTests
{
    [AvaloniaFact]
    public async Task It_keeps_the_sound_off_until_it_has_gone()
    {
        var services = LinuxServices.Build();
        services.GetRequiredService<SettingsStore>().Update(s => s.LastLiveChannelId = null);
        var engine = services.GetRequiredService<PlayerService>();
        var window = new MainWindow(services.GetRequiredService<ShellViewModel>(), engine, services);
        window.Show();
        try
        {
            window.PlayOpening(OpeningStyle.Mosaic);
            Assert.True(engine.Held);
            Assert.NotNull(window.Opening);
            for (var i = 0; i < 300 && window.Opening != null; i++) { Dispatcher.UIThread.RunJobs(); await Task.Delay(30); }
            Assert.Null(window.Opening);
            Assert.False(engine.Held);
        }
        finally { window.Close(); }
    }

    public static TheoryData<OpeningStyle> Styles() => new(Enum.GetValues<OpeningStyle>());

    [AvaloniaTheory, MemberData(nameof(Styles))]
    public void Every_style_ends_with_the_icon_drawn_in_the_middle(OpeningStyle style)
    {
        var animation = new OpeningAnimation(style, null);
        animation.Freeze(Tellie.App.Infrastructure.OpeningScene.Length);
        animation.Measure(new Size(960, 540));
        animation.Arrange(new Rect(0, 0, 960, 540));
        using var picture = new RenderTargetBitmap(new PixelSize(960, 540));
        picture.Render(animation);

        // Inside the tile, clear of the letter on it; and a corner of the screen, which stays dark.
        var (tile, corner) = (Pixel(picture, 480 + 55, 270 + 45), Pixel(picture, 8, 8));
        Assert.True(tile.Max() > 150, $"no icon: {string.Join(",", tile)}");
        Assert.True(corner.Max() < 80, $"not dark: {string.Join(",", corner)}");
    }

    private static byte[] Pixel(Bitmap picture, int x, int y)
    {
        var bytes = new byte[4];
        var pinned = System.Runtime.InteropServices.GCHandle.Alloc(bytes, System.Runtime.InteropServices.GCHandleType.Pinned);
        try { picture.CopyPixels(new PixelRect(x, y, 1, 1), pinned.AddrOfPinnedObject(), 4, 4); }
        finally { pinned.Free(); }
        return bytes[..3];
    }

    [AvaloniaFact]
    public void Appearance_offers_it_and_its_sound()
    {
        var services = LinuxServices.Build();
        var screen = new SettingsScreen(services.GetRequiredService<SettingsViewModel>(), services);
        var window = new Window { Content = screen, Width = 960, Height = 540 };
        window.Show();
        try
        {
            screen.Show("appearance"); Dispatcher.UIThread.RunJobs();
            var said = screen.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text).ToList();
            Assert.Contains("Opening Animation", said);
            Assert.Contains("Opening Sound", said);
        }
        finally { window.Close(); }
    }
}
