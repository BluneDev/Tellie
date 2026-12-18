using Tellie.App.Infrastructure;
using Tellie.Core.Settings;
using Microsoft.Extensions.Logging;
using Velopack;
using Velopack.Sources;

namespace Tellie.App.Services;

/// <summary>
/// Keeps an installed copy up to date from the releases on GitHub. A new version is downloaded quietly and installed the
/// next time the app starts, never in the middle of a programme or a recording.
/// </summary>
public sealed class UpdateService
{
    private const string Repository = "https://github.com/BluneDev/Tellie";

    private readonly SettingsStore _settings;
    private readonly StatusService _status;
    private readonly ILogger<UpdateService>? _log;

    public UpdateService(SettingsStore settings, StatusService status, ILogger<UpdateService>? log = null)
    { _settings = settings; _status = status; _log = log; }

    /// <summary>True for a test build: its version carries a suffix such as -test.1.</summary>
    public static bool IsTestBuild =>
        (System.Reflection.Assembly.GetEntryAssembly()?.GetCustomAttributes(typeof(System.Reflection.AssemblyInformationalVersionAttribute), false)
            .OfType<System.Reflection.AssemblyInformationalVersionAttribute>().FirstOrDefault()?.InformationalVersion ?? "").Split('+')[0].Contains('-');

    public async Task CheckAsync()
    {
        if (!_settings.Current.CheckForUpdates) return;
        try
        {
            // A test build (a version like 0.2.1-test.1, packaged on the "test" channel) follows GitHub pre-releases and only
            // updates to other test builds. A normal install ignores pre-releases, so it never receives one.
            var manager = new UpdateManager(new GithubSource(Repository, accessToken: null, prerelease: IsTestBuild));
            if (!manager.IsInstalled) return; // built from source: nothing to replace

            if (await manager.CheckForUpdatesAsync() is not { } update) return;
            await manager.DownloadUpdatesAsync(update);
            var version = update.TargetFullRelease.Version;
            _log?.LogInformation("Version {Version} downloaded", version);
            Ui.Post(() => _status.Info($"Tellie {version} is downloaded and will be installed next time you start it."));
        }
        catch (Exception ex)
        {
            // No connection, or no releases to be found: the app carries on as it is.
            _log?.LogWarning("Could not check for updates: {Message}", ex.Message);
        }
    }
}
