using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Microsoft.Extensions.DependencyInjection;
using Serilog;
using Tellie.App.Controls;
using Tellie.App.Infrastructure;
using Tellie.App.ViewModels;
using Tellie.Core.Settings;

namespace Tellie.App.Linux;

public partial class App : Application
{
    public static IServiceProvider? Services { get; private set; }

    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop && Services == null)
        {
            Directory.CreateDirectory(AppPaths.Root);
            Log.Logger = new LoggerConfiguration().MinimumLevel.Information()
                .WriteTo.File(Path.Combine(AppPaths.LogDir, "tellie-.log"), rollingInterval: RollingInterval.Day, retainedFileCountLimit: 14, shared: true).CreateLogger();
            var backend = new AvaloniaUiBackend();
            Ui.Backend = backend; Dialogs.Host = backend;
            Services = LinuxServices.Build();
            ChannelLogos.Services = Services;
            DemoSeed.Run(Services, desktop.Args ?? Array.Empty<string>());
            var settings = Services.GetRequiredService<SettingsStore>();
            ThemeApplier.Apply(this, settings.Current);
            settings.Changed += s => Ui.Post(() => ThemeApplier.Apply(this, s));
            desktop.MainWindow = new MainWindow(Services.GetRequiredService<ShellViewModel>(), Services.GetRequiredService<Tellie.Playback.PlayerService>(), Services);
            var lifecycle = new LinuxLifecycle(Services);
            lifecycle.Start();
            desktop.Exit += (_, _) => { try { lifecycle.Shutdown(); } catch { } try { (Services as IDisposable)?.Dispose(); } catch { } Log.CloseAndFlush(); };
            // Developer aid: "Tellie --play file" opens the picture straight away, to check the video host on a machine.
            var play = desktop.Args is { } a && Array.IndexOf(a, "--play") is var i and >= 0 && i + 1 < a.Length ? a[i + 1] : null;
            if (play != null)
                desktop.MainWindow.Opened += async (_, _) =>
                {
                    await Task.Delay(1500); // the native video surface is made once the window is on screen
                    Services.GetRequiredService<ShellViewModel>().ShowFull();
                    Services.GetRequiredService<Tellie.App.Services.PlaybackService>().PlayFile(play, "Test picture");
                };
        }
        base.OnFrameworkInitializationCompleted();
    }
}
