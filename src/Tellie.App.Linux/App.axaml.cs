using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using Microsoft.Extensions.DependencyInjection;
using Serilog;
using Tellie.App.Controls;
using Tellie.App.Infrastructure;
using Tellie.App.ViewModels;
using Tellie.Core.Diagnostics;
using Tellie.Core.Settings;

namespace Tellie.App.Linux;

public partial class App : Application
{
    public static IServiceProvider? Services { get; private set; }

    /// <summary>Held by <c>Program</c> while the app runs.</summary>
    public static SingleInstance? Single { get; set; }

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
            var memory = WatchMemory();
            Services = LinuxServices.Build();
            ChannelLogos.Services = Services;
            var status = Services.GetRequiredService<StatusService>();
            // A screen that goes wrong says so and the app stays open, as on Windows.
            Dispatcher.UIThread.UnhandledException += (_, e) => { Log.Error(e.Exception, "Unhandled UI exception"); e.Handled = true; status.Error("Something went wrong: " + e.Exception.Message); };
            AppDomain.CurrentDomain.UnhandledException += (_, e) => Log.Fatal(e.ExceptionObject as Exception, "Unhandled exception");
            TaskScheduler.UnobservedTaskException += (_, e) => { Log.Error(e.Exception, "Unobserved task exception"); e.SetObserved(); };
            DemoSeed.Run(Services, desktop.Args ?? Array.Empty<string>());
            var settings = Services.GetRequiredService<SettingsStore>();
            ThemeApplier.Apply(this, settings.Current);
            Motion.Standard = AnimationTimes.Of(settings.Current.AnimationSpeed);
            settings.Changed += s => Ui.Post(() => { ThemeApplier.Apply(this, s); Motion.Standard = AnimationTimes.Of(s.AnimationSpeed); });
            // Held before the window is made: making it already asks for the last channel, which must not be heard over the animation.
            var opening = !settings.Current.StartMinimisedToTray && !(desktop.Args ?? Array.Empty<string>()).Contains("--play");
            if (opening) Services.GetRequiredService<Tellie.Playback.PlayerService>().Held = true;
            var window = new MainWindow(Services.GetRequiredService<ShellViewModel>(), Services.GetRequiredService<Tellie.Playback.PlayerService>(), Services);
            if (opening) window.PlayOpening(settings.Current.OpeningStyle);
            desktop.MainWindow = window;
            var lifecycle = new LinuxLifecycle(Services);
            lifecycle.Start(window);
            Single?.OnShowRequested(() => Ui.Post(lifecycle.Restore));
            desktop.Exit += (_, _) => { try { lifecycle.Shutdown(); } catch { } try { (Services as IDisposable)?.Dispose(); } catch { } memory.Dispose(); Log.CloseAndFlush(); };
            // Developer aid: "Tellie --play file" opens the picture straight away, to check the video host on a machine.
            var play = desktop.Args is { } a && Array.IndexOf(a, "--play") is var i and >= 0 && i + 1 < a.Length ? a[i + 1] : null;
            if (play != null)
                desktop.MainWindow.Opened += async (_, _) =>
                {
                    await Task.Delay(500);
                    Services.GetRequiredService<ShellViewModel>().ShowFull();
                    Services.GetRequiredService<Tellie.App.Services.PlaybackService>().PlayFile(play, "Test picture");
                };
        }
        base.OnFrameworkInitializationCompleted();
    }

    /// <summary>If memory runs away, say so and close, before the whole computer stops responding.</summary>
    private static IDisposable WatchMemory()
    {
        var limitMb = MemoryGuard.LimitMb(Environment.GetEnvironmentVariable("TELLIE_MEMORY_LIMIT_MB"));
        Log.Information("Memory limit {LimitMb} MB", limitMb);
        return MemoryGuard.Watch(limitMb << 20, LinuxMemory.Used, used =>
        {
            try { Log.Fatal("Tellie was using {UsedMb} MB of memory (limit {LimitMb} MB) and closed itself so the computer stays usable", used >> 20, limitMb); Log.CloseAndFlush(); }
            finally { System.Diagnostics.Process.GetCurrentProcess().Kill(); } // a normal exit waits for LibVLC, which may be what is stuck
        }, TimeSpan.FromSeconds(1));
    }
}
