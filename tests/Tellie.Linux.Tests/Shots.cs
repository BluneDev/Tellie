using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Microsoft.Extensions.DependencyInjection;
using Tellie.App.Infrastructure;
using Tellie.App.Linux;
using Tellie.App.ViewModels;
using Tellie.Core.Settings;

namespace Tellie.Linux.Tests;

/// <summary>
/// Developer aid, not a check: with TELLIE_SHOTS=folder (holding demo.m3u and guide.xml) it saves a picture of each page,
/// to lay beside the Windows app's "--shot" pictures of the same data. Does nothing otherwise.
/// </summary>
public class Shots
{
    [AvaloniaFact]
    public async Task Save_each_page()
    {
        var folder = Environment.GetEnvironmentVariable("TELLIE_SHOTS");
        if (string.IsNullOrEmpty(folder)) return;
        var app = Avalonia.Application.Current!;
        var backend = new AvaloniaUiBackend();
        Ui.Backend = backend; Dialogs.Host = backend;
        var services = LinuxServices.Build();
        ChannelLogos.Services = services;
        DemoSeed.Run(services, new[] { "--demo", Path.Combine(folder, "demo.m3u"), Path.Combine(folder, "guide.xml") });
        var settings = services.GetRequiredService<SettingsStore>();
        ThemeApplier.Apply((global::Tellie.App.Linux.App)app, settings.Current);
        var vm = services.GetRequiredService<ShellViewModel>();
        var window = new MainWindow(vm, services.GetRequiredService<Tellie.Playback.PlayerService>(), services) { Width = 1280, Height = 720 };
        window.Show();
        foreach (var page in vm.Pages)
        {
            vm.Selected = page;
            await Settle();
            window.CaptureRenderedFrame()?.Save(Path.Combine(folder, "shots", "linux-" + page.Key + ".png"));
        }
        vm.Selected = vm.Pages.First(p => p.Key == "live");
        await Settle();
        var live = (LiveScreen)window.CurrentPage!;
        live.Guide.RaiseEvent(new Avalonia.Input.KeyEventArgs { RoutedEvent = Avalonia.Input.InputElement.KeyDownEvent, Key = Avalonia.Input.Key.Apps });
        await Settle();
        window.CaptureRenderedFrame()?.Save(Path.Combine(folder, "shots", "linux-menu.png"));
        Overlay.CloseAll();
        live.ShowCategories();
        await Settle();
        window.CaptureRenderedFrame()?.Save(Path.Combine(folder, "shots", "linux-rail.png"));

        // The player over the first channel, with its controls, the volume slider, the Scoreboard and the menu.
        var first = (await services.GetRequiredService<Tellie.Data.CatalogueRepository>().GetAllChannelsAsync()).First();
        await services.GetRequiredService<Tellie.App.Services.PlaybackService>().PlayChannelAsync(first);
        vm.ShowFull();
        await Settle();
        window.Player!.Peek();
        await Settle();
        window.CaptureRenderedFrame()?.Save(Path.Combine(folder, "shots", "linux-player.png"));
        window.Player.PeekScoreboard();
        await Settle();
        window.CaptureRenderedFrame()?.Save(Path.Combine(folder, "shots", "linux-scoreboard.png"));
        window.Player.ShowMoreMenu();
        await Settle();
        window.CaptureRenderedFrame()?.Save(Path.Combine(folder, "shots", "linux-more.png"));
        Overlay.CloseAll();
        services.GetRequiredService<Tellie.App.Services.PlaybackService>().Stop();

        // A film backed out of, playing on top right of the Movies page.
        var film = (await services.GetRequiredService<Tellie.Data.CatalogueRepository>().GetMoviesAsync(null, null, Tellie.Data.CatalogueRepository.VodSortKey.Playlist)).First();
        vm.Selected = vm.Pages.First(p => p.Key == "movies");
        await services.GetRequiredService<Tellie.App.Services.PlaybackService>().PlayMovieAsync(film, resume: false);
        vm.ShowFull();
        await Settle();
        vm.Player.CloseCommand.Execute(null);
        await Settle();
        window.CaptureRenderedFrame()?.Save(Path.Combine(folder, "shots", "linux-vod-playing.png"));
        services.GetRequiredService<Tellie.App.Services.PlaybackService>().Stop();
        window.Close();

        // The lock screen and the parental page, with a PIN set.
        settings.Update(s => { s.PinHash = Tellie.Core.Security.Pin.Hash("1234"); s.ParentalOn = true; s.LockApp = true; });
        var again = LinuxServices.Build();
        var shell = again.GetRequiredService<ShellViewModel>();
        var locked = new MainWindow(shell, again.GetRequiredService<Tellie.Playback.PlayerService>(), again) { Width = 1280, Height = 720 };
        locked.Show();
        await Settle();
        locked.CaptureRenderedFrame()?.Save(Path.Combine(folder, "shots", "linux-lock.png"));
        foreach (var d in "1234") shell.Lock.Type(d);
        shell.Lock.Submit();
        shell.Selected = shell.Pages.First(p => p.Key == "settings");
        await Settle();
        ((SettingsScreen)locked.CurrentPage!).Show("parental");
        await Settle();
        locked.CaptureRenderedFrame()?.Save(Path.Combine(folder, "shots", "linux-parental.png"));
        settings.Update(s => { s.PinHash = null; s.ParentalOn = false; s.LockApp = false; });
        locked.Close();
    }

    private static async Task Settle()
    {
        for (var i = 0; i < 60; i++) { Dispatcher.UIThread.RunJobs(); AvaloniaHeadlessPlatform.ForceRenderTimerTick(); await Task.Delay(50); }
    }
}
