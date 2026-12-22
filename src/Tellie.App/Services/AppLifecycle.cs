using Tellie.App.Infrastructure;
using Tellie.Core.Models;
using Tellie.Core.Settings;
using Tellie.Data;
using Tellie.Data.Services;
using Microsoft.Extensions.Logging;

namespace Tellie.App.Services;

/// <summary>Start-up and shut-down work that is not tied to one screen.</summary>
public sealed class AppLifecycle
{
    private readonly RecordingService _recordings;
    private readonly MaintenanceService _maintenance;
    private readonly SyncService _sync;
    private readonly ParentalService _parental;
    private readonly PlaybackService _playback;
    private readonly RecordingRepository _recRepo;
    private readonly SettingsStore _settings;
    private readonly StatusService _status;
    private readonly DownloadService _downloads;
    private readonly UpdateService _updates;
    private readonly LogoService _logos;
    private readonly ChannelIndex _index;
    private readonly ILogger<AppLifecycle>? _log;
    public TrayService? Tray { get; private set; }

    public AppLifecycle(RecordingService recordings, MaintenanceService maintenance, ParentalService parental, PlaybackService playback, RecordingRepository recRepo,
        SettingsStore settings, StatusService status, DownloadService downloads, UpdateService updates, LogoService logos, ChannelIndex index, SyncService sync, ILogger<AppLifecycle>? log = null)
    { _recordings = recordings; _maintenance = maintenance; _parental = parental; _playback = playback; _recRepo = recRepo; _settings = settings; _status = status; _downloads = downloads; _updates = updates; _logos = logos; _index = index; _sync = sync; _log = log; }

    public void Start(ShellWindow shell)
    {
        _parental.AskPin = reason =>
        {
            if (reason.StartsWith("Too many", StringComparison.Ordinal)) { Dialogs.Message("PIN", reason); return null; }
            return Dialogs.Prompt("Enter PIN", reason, "", secret: true, ok: "Unlock");
        };

        Tray = new TrayService(shell, _settings, _status);
        Tray.EnsureIcon(); // by the clock the whole time Tellie runs, open or put away
        shell.ConfirmClose = () => ConfirmClose(shell);
        if (_settings.Current.StartMinimisedToTray) shell.Dispatcher.BeginInvoke(() => Tray.HideToTray(), System.Windows.Threading.DispatcherPriority.ApplicationIdle);

        _ = Task.Run(async () =>
        {
            try { var started = Task.CompletedTask; await Ui.RunAsync(() => started = _recordings.StartAsync()); await started; }
            catch (Exception ex) { _log?.LogError(ex, "Recording scheduler did not start"); }
        });
        _maintenance.Start();
        _sync.Start();
        _ = Task.Run(_updates.CheckAsync);
        if (_settings.Current.LogoOrder.Contains(LogoKind.OpenSource))
            _ = Task.Run(async () =>
            {
                if (await _logos.PrepareAsync()) Ui.Post(_index.NotifyGuideChanged); // draw the guide again with them
            });
    }

    /// <summary>True lets the window close. With "keep running in the tray" the first close only hides the window.</summary>
    private bool ConfirmClose(ShellWindow shell)
    {
        var s = _settings.Current;
        if (s.CloseToTray) Tray?.EnsureIcon();
        if (s.CloseToTray && Tray is { Available: true }) // with no icon there would be no way back to the window
        {
            if (s.StopPlaybackInTray) _playback.Stop();
            if (!s.TrayHintShown) // once: people often take a window that will not close for a hung program
            {
                _settings.Update(x => x.TrayHintShown = true);
                Tray.Notice("Tellie is still running in the background. To quit it, right-click this icon and choose Exit, or turn off Keep Running When Closed in Settings.");
            }
            _parental.LockTheApp(); // the next person to open it needs the PIN
            Tray.HideToTray();
            return false;
        }
        var active = _recordings.AnyActive;
        if (active > 0)
            return Dialogs.Confirm("Recording in progress", $"{active} recording(s) are running. Closing Tellie will stop them. Close anyway?", "Close and stop", "Keep running");
        if (_downloads.Busy) return Dialogs.Confirm("Download in progress", "A download is running. Closing Tellie will stop it; you can carry on by choosing Download again. Close anyway?", "Close", "Keep downloading");
        if (s.ConfirmExit) return Dialogs.Confirm("Exit Tellie", "Close Tellie?", "Exit", "Stay");
        return true;
    }

    public void Shutdown() { _downloads.CancelAll(); Tray?.Dispose(); _maintenance.Dispose(); _sync.Dispose(); }
}
