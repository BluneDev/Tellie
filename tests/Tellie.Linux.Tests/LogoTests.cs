using Xunit;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Microsoft.Extensions.DependencyInjection;
using Tellie.App.Linux;
using Tellie.App.ViewModels;
using Tellie.Core.Settings;
using Tellie.Playback;

namespace Tellie.Linux.Tests;

public class LogoTests
{
    [AvaloniaFact]
    public void The_logo_in_the_menu_follows_the_theme()
    {
        var services = LinuxServices.Build();
        var settings = services.GetRequiredService<SettingsStore>();
        var was = settings.Current.Theme;
        void Pick(ThemeId theme)
        {
            settings.Update(s => s.Theme = theme);
            ThemeApplier.Apply(Application.Current!, settings.Current);
            Dispatcher.UIThread.RunJobs();
        }
        settings.Update(s => s.LastLiveChannelId = null);
        Overlay.CloseAll();
        Pick(ThemeId.TvFriend);
        var window = new MainWindow(services.GetRequiredService<ShellViewModel>(), services.GetRequiredService<PlayerService>(), services) { Width = 1280, Height = 720 };
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            bool Shows(string name) => window.GetVisualDescendants().OfType<Image>().Any(i => i.Source == AppLogo.Of(name));

            Assert.True(Shows("sunburst"));
            Pick(ThemeId.Green);
            Assert.True(Shows("green"));
            Assert.False(Shows("sunburst"));
        }
        finally
        {
            window.Close();
            Pick(was);
        }
    }
}
