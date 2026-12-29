using System.Net;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Serilog;
using Tellie.App.Controls;
using Tellie.App.Infrastructure;
using Tellie.App.Services;
using Tellie.App.ViewModels;
using Tellie.Core.Models;
using Tellie.Core.Security;
using Tellie.Core.Settings;
using Tellie.Data;
using Tellie.Data.Services;
using Tellie.Playback;

namespace Tellie.App.Linux;

/// <summary>The service graph, as <c>App.Build</c> makes it for Windows, without the Windows-only parts (theme service, updater, lifecycle, WPF window).</summary>
public static class LinuxServices
{
    public static ServiceProvider Build()
    {
        var s = new ServiceCollection();
        s.AddLogging(b => b.AddSerilog(Log.Logger, dispose: false));

        s.AddSingleton(new SettingsStore(AppPaths.SettingsFile));
        s.AddSingleton<ICredentialProtector>(_ => CredentialProtectors.CreateDefault(Path.Combine(AppPaths.Root, "login.key")));
        s.AddSingleton(new Database(AppPaths.Database));
        s.AddSingleton(_ =>
        {
            var handler = new SocketsHttpHandler { AutomaticDecompression = DecompressionMethods.All, PooledConnectionLifetime = TimeSpan.FromMinutes(5), ConnectTimeout = TimeSpan.FromSeconds(20) };
            var http = new HttpClient(Tellie.Core.Net.CertificateTrust.Apply(handler)) { Timeout = TimeSpan.FromMinutes(5) };
            http.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (X11; Linux x86_64) Tellie/1.0");
            return http;
        });

        s.AddSingleton<ProviderRepository>(); s.AddSingleton<CatalogueRepository>(); s.AddSingleton<EpgRepository>();
        s.AddSingleton<UserDataRepository>(); s.AddSingleton<RecordingRepository>(); s.AddSingleton<RecordingRuleRepository>(); s.AddSingleton<SearchRepository>();
        s.AddSingleton<EpgService>(); s.AddSingleton<PlaylistSyncService>(); s.AddSingleton<MediaServerSync>(); s.AddSingleton<BackupService>(); s.AddSingleton<StreamLinks>(); s.AddSingleton<ScoreboardService>();
        s.AddSingleton(p => new LogoService(p.GetRequiredService<HttpClient>(), p.GetRequiredService<SettingsStore>(), AppPaths.LogoDir, p.GetService<ILogger<LogoService>>()));
        s.AddSingleton(p => new Tellie.Core.Sports.EspnClient(p.GetRequiredService<HttpClient>(), Path.Combine(AppPaths.Root, "scores")));

        s.AddSingleton<StatusService>();
        s.AddSingleton<ProviderCache>(); s.AddSingleton<ChannelIndex>(); s.AddSingleton<ParentalService>();
        s.AddSingleton<ServerRecorder>(p => new ServerRecorder(p.GetRequiredService<RecordingRepository>(), p.GetRequiredService<ProviderRepository>(), p.GetRequiredService<CatalogueRepository>()));
        s.AddSingleton<RecordingService>();
        s.AddSingleton<DownloadService>();
        s.AddSingleton<PlayerService>(p => { PlayerService.AudioPassthrough = p.GetRequiredService<SettingsStore>().Current.AudioPassthrough; return new PlayerService(p.GetService<ILogger<PlayerService>>()); });
        s.AddSingleton<PlaybackService>();
        s.AddSingleton<PlayerViewModel>();
        s.AddSingleton<PlaylistsViewModel>(); s.AddSingleton<LiveTvViewModel>(); s.AddSingleton<SearchViewModel>(); s.AddSingleton<RecordingsViewModel>(); s.AddSingleton<SportsViewModel>(); s.AddSingleton<SettingsViewModel>(); s.AddSingleton<HomeViewModel>();
        s.AddSingleton<MaintenanceService>();
        s.AddSingleton(p => new Tellie.Core.Sync.SyncStateFile(Path.Combine(AppPaths.Root, "sync.dat"), p.GetRequiredService<ICredentialProtector>()));
        s.AddSingleton<SyncService>();
        s.AddSingleton<TmdbRepository>(); s.AddSingleton<TmdbService>();
        s.AddSingleton<ShellViewModel>(p => new ShellViewModel(Pages(p), p.GetRequiredService<PlayerViewModel>(), p.GetRequiredService<StatusService>(), p.GetRequiredService<SettingsStore>(), p.GetRequiredService<ChannelIndex>(), p.GetRequiredService<ParentalService>()));
        s.AddSingleton<IPlayerHost>(p => p.GetRequiredService<ShellViewModel>());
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
}
