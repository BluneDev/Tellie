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
            settings.Update(s => s.LogoMatchesTheme = false);
            Pick(ThemeId.Green);
            Assert.True(Shows("purple"));
            Assert.False(Shows("green"));
        }
        finally
        {
            window.Close();
            settings.Update(s => s.LogoMatchesTheme = true);
            Pick(was);
        }
    }

    [AvaloniaFact]
    public void The_theme_page_shows_the_logo_each_theme_brings()
    {
        var services = LinuxServices.Build();
        var screen = new SettingsScreen(services.GetRequiredService<SettingsViewModel>(), services);
        var window = new Window { Content = screen, Width = 960, Height = 540 };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        Button Row(string tag) => screen.GetVisualDescendants().OfType<Button>().First(b => b.Tag as string == tag);
        void Click(string tag)
        {
            Row(tag).RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();
        }
        object? Logo(ThemeId theme) => Row("theme" + theme).GetVisualDescendants().OfType<Image>().Single().Source;
        try
        {
            screen.Show("appearance");
            Dispatcher.UIThread.RunJobs();
            Click("themes");
            Assert.Same(AppLogo.Of("green"), Logo(ThemeId.Green));
            Assert.Same(AppLogo.Of("sunburst"), Logo(ThemeId.TvFriend));

            Click("Logo Matches Theme");
            Assert.Same(AppLogo.Of("purple"), Logo(ThemeId.Green));
        }
        finally
        {
            services.GetRequiredService<SettingsStore>().Update(s => s.LogoMatchesTheme = true);
            window.Close();
        }
    }
}
