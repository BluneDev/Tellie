using System.Diagnostics;
using System.Net;
using System.Windows;
using System.Windows.Threading;
using Tellie.App.Controls;
using Tellie.App.Infrastructure;
using Tellie.App.Services;
using Tellie.App.ViewModels;
using Tellie.Core.Diagnostics;
using Tellie.Core.Models;
using Tellie.Core.Security;
using Tellie.Core.Settings;
using Tellie.Data;
using Tellie.Data.Services;
using Tellie.Playback;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Serilog;

namespace Tellie.App;

public partial class App : Application
{
    private Mutex? _single;
    private EventWaitHandle? _showAgain;
    private IDisposable? _memoryGuard;
    private volatile string? _playing;
    public static IServiceProvider Services { get; private set; } = null!;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        Tellie.App.Controls.Motion.Install();
        AppPaths.CarryOverOldData();
        Directory.CreateDirectory(AppPaths.Root);

        var first = true;
        if (!e.Args.Contains("--shot")) _single = new Mutex(true, @"Local\Tellie.SingleInstance" + InstanceSuffix, out first);
        if (!first)
        {
            // Most likely it is waiting in the tray: ask it to show itself.
            if (EventWaitHandle.TryOpenExisting(@"Local\Tellie.Show" + InstanceSuffix, out var running))
                using (running) { AllowSetForegroundWindow(-1); running.Set(); }
            else MessageBox.Show("Tellie is already running.", "Tellie", MessageBoxButton.OK, MessageBoxImage.Information);
            Shutdown();
            return;
        }

        Log.Logger = new LoggerConfiguration()
            .MinimumLevel.Information()
            .WriteTo.File(Path.Combine(AppPaths.LogDir, "tellie-.log"), rollingInterval: RollingInterval.Day, retainedFileCountLimit: 14, shared: true)
            .CreateLogger();
        var backend = new Tellie.App.Infrastructure.WpfUiBackend();
        Tellie.App.Infrastructure.Ui.Backend = backend; Tellie.App.Infrastructure.Dialogs.Host = backend;
        DispatcherUnhandledException += OnUiException;
        AppDomain.CurrentDomain.UnhandledException += (_, a) => Log.Fatal(a.ExceptionObject as Exception, "Unhandled exception");
        TaskScheduler.UnobservedTaskException += (_, a) => { Log.Error(a.Exception, "Unobserved task exception"); a.SetObserved(); };
        StartMemoryGuard();

        try
        {
            Services = Build();
            Tellie.App.Infrastructure.ChannelLogos.Services = Services;
            Tellie.App.Infrastructure.VideoSnapshot.Take = p => Tellie.App.Services.VideoStage.Current?.Snapshot(p) == true;
            if (VlcSelfTest.TryParse(e.Args, out var vlcFile, out var vlcResult))
            {
                _ = Task.Run(async () => { await VlcSelfTest.RunAsync(Services.GetRequiredService<Tellie.Playback.PlayerService>(), vlcFile, vlcResult); Dispatcher.Invoke(Shutdown); });
                return;
            }
            var settings = Services.GetRequiredService<SettingsStore>();
            var themes = Services.GetRequiredService<ThemeService>();
            themes.Apply(settings.Current);
            Tellie.App.Controls.Motion.Standard = AnimationTimes.Of(settings.Current.AnimationSpeed);
            var last = settings.Current;
            settings.Changed += s =>
            {
                Tellie.App.Controls.Motion.Standard = AnimationTimes.Of(s.AnimationSpeed);
                if (s.Theme != last.Theme || s.ThemeColour != last.ThemeColour || s.ThemeDark != last.ThemeDark || s.CustomColours != last.CustomColours)
                    Ui.Post(() => themes.Apply(s));
                last = s;
            };

            Services.GetRequiredService<PlaybackService>().NowPlayingChanged += np => _playing = np?.Title;
            Services.GetRequiredService<VideoStage>();
            DemoSeed.Run(Services, e.Args);
            // Over the screens from the first frame; not when opening out of sight in the tray, nor in a screenshot (unless asked).
            var opening = (!e.Args.Contains("--shot") || e.Args.Contains("--opening")) && !settings.Current.StartMinimisedToTray;
            // Before the window is built: building it restores the last channel, and sound already on its way cannot be held back.
            if (opening) Services.GetRequiredService<Tellie.Playback.PlayerService>().Held = true;
            var shell = Services.GetRequiredService<ShellWindow>();
            MainWindow = shell;
            // Screenshots can be taken without a window appearing over whatever is being watched.
            if (e.Args.Contains("--shot") && Environment.GetEnvironmentVariable("TELLIE_OFFSCREEN") == "1")
            {
                shell.WindowStartupLocation = WindowStartupLocation.Manual;
                (shell.Left, shell.Top, shell.ShowActivated, shell.ShowInTaskbar) = (-20000, 0, false, false);
            }
            // Not for an off-screen screenshot: maximising would bring it onto a real monitor.
            else if (settings.Current.StartMaximised) shell.WindowState = WindowState.Maximized;
            SessionEnding += (_, _) => shell.ReallyClose = true;
            if (opening) shell.PlayOpening(settings.Current.OpeningStyle); // lets the sound go when it has finished
            shell.Show();
            var lifecycle = Services.GetRequiredService<AppLifecycle>();
            lifecycle.Start(shell);
            if (_single != null)
            {
                _showAgain = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\Tellie.Show" + InstanceSuffix);
                ThreadPool.RegisterWaitForSingleObject(_showAgain, (_, _) => Ui.Post(() => lifecycle.Tray?.Restore()), null, Timeout.Infinite, executeOnlyOnce: false);
            }
            if (SelfShot.TryParse(e.Args, out var shotPath, out var shotPage, out var shotDelay))
                SelfShot.Schedule(shell, shotPath, shotDelay, k => Services.GetRequiredService<IPlayerHost>().Navigate(k), shotPage, e.Args);
        }
        catch (Exception ex)
        {
            Log.Fatal(ex, "Start-up failed");
            MessageBox.Show("Tellie could not start:\n\n" + ex.Message + "\n\nDetails are in " + AppPaths.LogDir, "Tellie", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(1);
        }
    }

    // A copy using its own data folder (TELLIE_DATA) is a separate Tellie, and may run beside the usual one.
    private static string InstanceSuffix => Environment.GetEnvironmentVariable("TELLIE_DATA") is { Length: > 0 } data
        ? "." + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(data.ToUpperInvariant())), 0, 6) : "";

    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool AllowSetForegroundWindow(int process);

    /// <summary>If memory runs away, say what was playing and close, before the whole computer stops responding.</summary>
    private void StartMemoryGuard()
    {
        var limitMb = MemoryGuard.LimitMb(Environment.GetEnvironmentVariable("TELLIE_MEMORY_LIMIT_MB"));
        // The hard cap sits 1 GB higher, so the watcher gets to write its log line first.
        if (!MemoryGuard.TryApplyHardCap((limitMb + 1024) << 20)) Log.Warning("Windows would not set a memory cap; only watching");
        Log.Information("Memory limit {LimitMb} MB", limitMb);
        _memoryGuard = MemoryGuard.Watch(limitMb << 20, MemoryGuard.PrivateBytes, used =>
        {
            try
            {
                Log.Fatal("Tellie was using {UsedMb} MB of memory (limit {LimitMb} MB) and closed itself so the computer stays usable. Playing: {Playing}", used >> 20, limitMb, _playing ?? "nothing");
                Log.CloseAndFlush();
            }
            finally { Process.GetCurrentProcess().Kill(); } // a normal exit waits for LibVLC, which may be what is stuck
        }, TimeSpan.FromSeconds(1));
    }

    private static ServiceProvider Build()
    {
        var s = new ServiceCollection();
        s.AddLogging(b => b.AddSerilog(Log.Logger, dispose: false));

        s.AddSingleton(new SettingsStore(AppPaths.SettingsFile));
        s.AddSingleton<ICredentialProtector>(_ => CredentialProtectors.CreateDefault(System.IO.Path.Combine(AppPaths.Root, "login.key")));
        s.AddSingleton(new Database(AppPaths.Database));
        s.AddSingleton(_ =>
        {
            var handler = new SocketsHttpHandler { AutomaticDecompression = DecompressionMethods.All, PooledConnectionLifetime = TimeSpan.FromMinutes(5), ConnectTimeout = TimeSpan.FromSeconds(20) };
            var http = new HttpClient(Tellie.Core.Net.CertificateTrust.Apply(handler)) { Timeout = TimeSpan.FromMinutes(5) };
            http.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64) Tellie/1.0");
            return http;
        });

        s.AddSingleton<ProviderRepository>(); s.AddSingleton<CatalogueRepository>(); s.AddSingleton<EpgRepository>();
        s.AddSingleton<UserDataRepository>(); s.AddSingleton<RecordingRepository>(); s.AddSingleton<RecordingRuleRepository>(); s.AddSingleton<SearchRepository>();
        s.AddSingleton<EpgService>(); s.AddSingleton<PlaylistSyncService>(); s.AddSingleton<MediaServerSync>(); s.AddSingleton<BackupService>(); s.AddSingleton<StreamLinks>(); s.AddSingleton<ScoreboardService>();
        s.AddSingleton(p => new LogoService(p.GetRequiredService<HttpClient>(), p.GetRequiredService<SettingsStore>(), AppPaths.LogoDir, p.GetService<ILogger<LogoService>>()));
        s.AddSingleton(p => new Tellie.Core.Sports.EspnClient(p.GetRequiredService<HttpClient>(), System.IO.Path.Combine(AppPaths.Root, "scores")));

        s.AddSingleton<StatusService>(); s.AddSingleton<ThemeService>();
        s.AddSingleton<ProviderCache>(); s.AddSingleton<ChannelIndex>(); s.AddSingleton<ParentalService>();
        s.AddSingleton<ServerRecorder>(p => new ServerRecorder(p.GetRequiredService<RecordingRepository>(), p.GetRequiredService<ProviderRepository>(), p.GetRequiredService<CatalogueRepository>()));
        s.AddSingleton<RecordingService>();
        s.AddSingleton<DownloadService>();
        s.AddSingleton<PlayerService>(p => { PlayerService.AudioPassthrough = p.GetRequiredService<SettingsStore>().Current.AudioPassthrough; return new PlayerService(p.GetService<ILogger<PlayerService>>()); });
        s.AddSingleton<PlaybackService>();
        s.AddSingleton<VideoStage>();
        s.AddSingleton<PlayerViewModel>();
        s.AddSingleton<PlaylistsViewModel>(); s.AddSingleton<LiveTvViewModel>(); s.AddSingleton<SearchViewModel>(); s.AddSingleton<RecordingsViewModel>(); s.AddSingleton<SportsViewModel>(); s.AddSingleton<SettingsViewModel>(); s.AddSingleton<HomeViewModel>();
        s.AddSingleton<MaintenanceService>();
        s.AddSingleton(p => new Tellie.Core.Sync.SyncStateFile(System.IO.Path.Combine(AppPaths.Root, "sync.dat"), p.GetRequiredService<ICredentialProtector>()));
        s.AddSingleton<SyncService>();
        s.AddSingleton<TmdbRepository>(); s.AddSingleton<TmdbService>();
        s.AddSingleton<UpdateService>();
        s.AddSingleton<AppLifecycle>();

        s.AddSingleton<ShellViewModel>(p => new ShellViewModel(Pages(p), p.GetRequiredService<PlayerViewModel>(), p.GetRequiredService<StatusService>(), p.GetRequiredService<SettingsStore>(), p.GetRequiredService<ChannelIndex>(), p.GetRequiredService<ParentalService>()));
        s.AddSingleton<IPlayerHost>(p => p.GetRequiredService<ShellViewModel>());
        s.AddSingleton<ShellWindow>();
        return s.BuildServiceProvider();
    }

    private static IEnumerable<NavItem> Pages(IServiceProvider p)
    {
        yield return new NavItem("home", "Home", Icons.Home, () =>
        {
            var vm = p.GetRequiredService<HomeViewModel>();
            var host = p.GetRequiredService<IPlayerHost>();
            vm.OpenVod += (k, id) =>
            {
                var key = k == Kind.Movie ? "movies" : "series";
                host.Navigate(key);
                if (p.GetRequiredService<ShellViewModel>().Pages.First(x => x.Key == key).Instance is VodViewModel v) _ = v.OpenByIdAsync(id);
            };
            return vm;
        });
        yield return new NavItem("live", "Live", Icons.Live, () => p.GetRequiredService<LiveTvViewModel>());
        yield return new NavItem("movies", "Movies", Icons.Movies, () => ActivatorUtilities.CreateInstance<VodViewModel>(p, Kind.Movie));
        yield return new NavItem("series", "Series", Icons.Series, () => ActivatorUtilities.CreateInstance<VodViewModel>(p, Kind.Series));
        yield return new NavItem("sports", "SportsHub", Icons.Sports, () => p.GetRequiredService<SportsViewModel>());
        yield return new NavItem("recordings", "Recordings", Icons.Recordings, () => p.GetRequiredService<RecordingsViewModel>());
        yield return new NavItem("settings", "Settings", Icons.Settings, () => p.GetRequiredService<SettingsViewModel>());
        yield return new NavItem("search", "Search", Icons.Search, () =>
        {
            var vm = p.GetRequiredService<SearchViewModel>();
            var host = p.GetRequiredService<IPlayerHost>();
            vm.OpenVod += (k, id) =>
            {
                var key = k == Kind.Movie ? "movies" : "series";
                host.Navigate(key);
                if (p.GetRequiredService<ShellViewModel>().Pages.First(x => x.Key == key).Instance is VodViewModel v) _ = v.OpenByIdAsync(id);
            };
            return vm;
        });
    }

    private void OnUiException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        Log.Error(e.Exception, "Unhandled UI exception");
        e.Handled = true;
        try { Services?.GetService<StatusService>()?.Error("Something went wrong: " + e.Exception.Message); } catch { }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        try { Services?.GetService<AppLifecycle>()?.Shutdown(); } catch { }
        try { (Services as IDisposable)?.Dispose(); } catch { }
        _memoryGuard?.Dispose();
        Log.CloseAndFlush();
        _single?.Dispose();
        base.OnExit(e);
    }
}
