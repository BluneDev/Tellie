using System.Windows;
using Tellie.App.Infrastructure;
using Tellie.Core.Settings;
using WinForms = System.Windows.Forms;
using Drawing = System.Drawing;

namespace Tellie.App.Services;

/// <summary>Notification-area icon: lets the app keep recording with its window closed, and shows reminders when the window is hidden.</summary>
public sealed class TrayService : IDisposable
{
    private readonly ShellWindow _shell;
    private readonly SettingsStore _settings;
    private WinForms.NotifyIcon? _icon;

    public bool Available => _icon != null;
    public bool WindowHidden => !_shell.IsVisible;

    public TrayService(ShellWindow shell, SettingsStore settings, StatusService status)
    {
        _shell = shell; _settings = settings;
        status.Posted += (t, err) => Ui.Post(() => { if (WindowHidden) Balloon(t, err); });
    }

    public void EnsureIcon()
    {
        if (_icon != null) return;
        try
        {
            Drawing.Icon? icon = null;
            try { if (Environment.ProcessPath != null) icon = Drawing.Icon.ExtractAssociatedIcon(Environment.ProcessPath); } catch { }
            var menu = new WinForms.ContextMenuStrip();
            menu.Items.Add("Open Tellie", null, (_, _) => Ui.Post(Restore));
            menu.Items.Add("Exit", null, (_, _) => Ui.Post(ExitApp));
            _icon = new WinForms.NotifyIcon { Icon = icon ?? Drawing.SystemIcons.Application, Text = "Tellie", ContextMenuStrip = menu, Visible = true };
            _icon.DoubleClick += (_, _) => Ui.Post(Restore);
        }
        catch { _icon = null; }
    }

    public void HideToTray()
    {
        EnsureIcon();
        if (_icon == null) return;
        _shell.Hide();
        Balloon("Tellie is still running. Scheduled recordings will go ahead.", false);
    }

    public void Restore()
    {
        _shell.Show();
        if (_shell.WindowState == WindowState.Minimized) _shell.WindowState = WindowState.Normal;
        _shell.Activate();
    }

    public void ExitApp()
    {
        _shell.ReallyClose = true;
        _shell.Close();
        Application.Current.Shutdown();
    }

    private void Balloon(string text, bool err)
    {
        if (_icon == null) return;
        _icon.BalloonTipIcon = err ? WinForms.ToolTipIcon.Warning : WinForms.ToolTipIcon.Info;
        _icon.BalloonTipTitle = "Tellie"; _icon.BalloonTipText = text;
        _icon.ShowBalloonTip(5000);
    }

    public void Dispose() { if (_icon != null) { _icon.Visible = false; _icon.Dispose(); _icon = null; } }
}
