using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Platform;
using Microsoft.Extensions.DependencyInjection;
using Serilog;
using Tellie.App.Infrastructure;
using Tellie.App.Services;
using Tellie.Core.Settings;
using Tellie.Data.Services;
using Tellie.Playback;

namespace Tellie.App.Linux;

/// <summary>
/// Start-up and shut-down work that is not tied to one screen, as <c>AppLifecycle</c> does on Windows: the tray icon, closing
/// and coming back, the PIN prompt, the recording scheduler, updates, sync and logos.
/// </summary>
public sealed class LinuxLifecycle
{
    private readonly IServiceProvider _sp;
    private readonly SettingsStore _settings;
    private readonly ScreenAwake _screen = new();
    private MainWindow? _window;
    private TrayIcon? _tray;
    private bool _asking;

    public LinuxLifecycle(IServiceProvider sp) { _sp = sp; _settings = sp.GetRequiredService<SettingsStore>(); }

    public void Start(MainWindow window)
    {
        _window = window;
        _sp.GetRequiredService<ParentalService>().AskPin = reason =>
        {
            if (reason.StartsWith("Too many", StringComparison.Ordinal)) { Dialogs.Message("PIN", reason); return null; }
            return Dialogs.Prompt("Enter PIN", reason, "", secret: true, ok: "Unlock");
        };

        AddTrayIcon();
        window.ConfirmClose = ConfirmClose;
        if (_settings.Current.StartMinimisedToTray) window.WindowState = WindowState.Minimized;
        else if (_settings.Current.StartMaximised) window.WindowState = WindowState.Maximized;
        if (LinuxDesktop.StartsWithComputer) LinuxDesktop.SetStartWithComputer(true); // the AppImage may have been moved since it was turned on

        var status = _sp.GetRequiredService<StatusService>();
        status.Posted += (text, _) => Ui.Post(() => NoticeIfAway(text));
        status.Reminded += text => Ui.Post(() => NoticeIfAway(text));
        StayAwake.Elsewhere = LinuxDesktop.KeepAwake;
        _sp.GetRequiredService<PlayerService>().StateChanged += s => _screen.Set(s is PlayerState.Playing or PlayerState.Buffering);

        _ = Task.Run(async () =>
        {
            try { var started = Task.CompletedTask; await Ui.RunAsync(() => started = _sp.GetRequiredService<RecordingService>().StartAsync()); await started; }
            catch (Exception ex) { Log.Error(ex, "Recording scheduler did not start"); }
        });
        _sp.GetRequiredService<MaintenanceService>().Start();
        _sp.GetRequiredService<SyncService>().Start();
        _ = Task.Run(CheckForUpdateAsync);
        if (_settings.Current.LogoOrder.Contains(LogoKind.OpenSource))
        {
            var logos = _sp.GetRequiredService<LogoService>();
            var index = _sp.GetRequiredService<ChannelIndex>();
            _ = Task.Run(async () => { if (await logos.PrepareAsync()) Ui.Post(index.NotifyGuideChanged); });
        }
    }

    private void AddTrayIcon()
    {
        if (Application.Current is not { } app) return;
        try
        {
            var open = new NativeMenuItem("Open Tellie");
            open.Click += (_, _) => Restore();
            var exit = new NativeMenuItem("Exit");
            exit.Click += (_, _) => Exit();
            using var picture = AssetLoader.Open(new Uri("avares://Tellie/Assets/logo.png"));
            _tray = new TrayIcon { Icon = new WindowIcon(picture), ToolTipText = "Tellie", Menu = new NativeMenu { open, exit } };
            _tray.Clicked += (_, _) => Restore();
            TrayIcon.SetIcons(app, new TrayIcons { _tray });
        }
        catch (Exception ex) { Log.Warning("No tray icon: {Message}", ex.Message); }
    }

    /// <summary>Brings the window back from wherever it was put.</summary>
    public void Restore() => _window?.BringBack();

    private void Exit()
    {
        if (_window == null) return;
        _window.ReallyClose = true;
        _window.Close();
    }

    private void NoticeIfAway(string text)
    {
        if (_window is { IsVisible: true, WindowState: not WindowState.Minimized }) return;
        LinuxDesktop.Notify(text);
    }

    /// <summary>
    /// True lets the window close. With "keep running" it is minimised instead, which leaves it on the taskbar, so there is a
    /// way back even where the desktop shows no tray icons.
    /// </summary>
    private bool ConfirmClose()
    {
        var s = _settings.Current;
        if (s.CloseToTray)
        {
            if (s.StopPlaybackInTray) _sp.GetRequiredService<PlaybackService>().Stop();
            if (!s.TrayHintShown) // once: people often take a window that will not close for a hung program
            {
                _settings.Update(x => x.TrayHintShown = true);
                LinuxDesktop.Notify("Tellie is still running in the background. To quit it, choose Exit from its tray icon, or turn off Keep Running When Closed in Settings.");
            }
            _sp.GetRequiredService<ParentalService>().LockTheApp(); // the next person to open it needs the PIN
            _window!.WindowState = WindowState.Minimized;
            return false;
        }

        var active = _sp.GetRequiredService<RecordingService>().AnyActive;
        var downloading = _sp.GetRequiredService<DownloadService>().Busy;
        if (active == 0 && !downloading && !s.ConfirmExit) return true;
        // The close is turned down now and done again after the answer: the question is drawn inside the window.
        if (!_asking)
        {
            _asking = true;
            Avalonia.Threading.Dispatcher.UIThread.Post(() =>
            {
                try
                {
                    var yes = active > 0 ? Dialogs.Confirm("Recording in progress", $"{active} recording(s) are running. Closing Tellie will stop them. Close anyway?", "Close and stop", "Keep running")
                        : downloading ? Dialogs.Confirm("Download in progress", "A download is running. Closing Tellie will stop it; you can carry on by choosing Download again. Close anyway?", "Close", "Keep downloading")
                        : Dialogs.Confirm("Exit Tellie", "Close Tellie?", "Exit", "Stay");
                    if (yes) Exit();
                }
                finally { _asking = false; }
            });
        }
        return false;
    }

    /// <summary>Only a copy running from an AppImage can replace itself.</summary>
    private async Task CheckForUpdateAsync()
    {
        if (!_settings.Current.CheckForUpdates || Environment.GetEnvironmentVariable("APPIMAGE") is not { Length: > 0 } appImage) return;
        if (await new LinuxUpdater(_sp.GetRequiredService<HttpClient>()).UpdateAsync(appImage, LinuxUpdater.CurrentVersion) is { } version)
            Ui.Post(() => _sp.GetRequiredService<StatusService>().Info($"Tellie {version} is downloaded and will be used next time you start it."));
    }

    public void Shutdown()
    {
        _sp.GetRequiredService<DownloadService>().CancelAll();
        _sp.GetRequiredService<MaintenanceService>().Dispose();
        _sp.GetRequiredService<SyncService>().Dispose();
        if (_tray != null) { _tray.IsVisible = false; _tray.Dispose(); _tray = null; }
        LinuxDesktop.KeepAwake(false);
        _screen.Dispose();
    }
}
