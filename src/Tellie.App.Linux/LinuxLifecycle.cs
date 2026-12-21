using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Tellie.App.Infrastructure;
using Tellie.App.Services;
using Tellie.Core.Settings;
using Tellie.Data.Services;

namespace Tellie.App.Linux;

/// <summary>What <c>AppLifecycle</c> starts on Windows (without the tray and updater): the PIN prompt, the recording scheduler, the playlist and guide updates, sync, and logos.</summary>
public sealed class LinuxLifecycle
{
    private readonly IServiceProvider _sp;
    public LinuxLifecycle(IServiceProvider sp) => _sp = sp;

    public void Start()
    {
        var log = _sp.GetService<ILogger<LinuxLifecycle>>();
        var settings = _sp.GetRequiredService<SettingsStore>();
        _sp.GetRequiredService<ParentalService>().AskPin = reason =>
        {
            if (reason.StartsWith("Too many", StringComparison.Ordinal)) { Dialogs.Message("PIN", reason); return null; }
            return Dialogs.Prompt("Enter PIN", reason, "", secret: true, ok: "Unlock");
        };
        _ = Task.Run(async () =>
        {
            try { var started = Task.CompletedTask; await Ui.RunAsync(() => started = _sp.GetRequiredService<RecordingService>().StartAsync()); await started; }
            catch (Exception ex) { log?.LogError(ex, "Recording scheduler did not start"); }
        });
        _sp.GetRequiredService<MaintenanceService>().Start();
        _sp.GetRequiredService<SyncService>().Start();
        if (settings.Current.LogoOrder.Contains(LogoKind.OpenSource))
        {
            var logos = _sp.GetRequiredService<LogoService>();
            var index = _sp.GetRequiredService<ChannelIndex>();
            _ = Task.Run(async () => { if (await logos.PrepareAsync()) Ui.Post(index.NotifyGuideChanged); });
        }
    }

    public void Shutdown()
    {
        _sp.GetRequiredService<DownloadService>().CancelAll();
        _sp.GetRequiredService<MaintenanceService>().Dispose();
        _sp.GetRequiredService<SyncService>().Dispose();
    }
}
