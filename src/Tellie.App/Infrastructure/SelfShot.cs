using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Extensions.DependencyInjection;

namespace Tellie.App.Infrastructure;

/// <summary>
/// Developer aid: "Tellie.exe --shot out.png [--page live] [--delay 4]" renders the main window's WPF visuals to a PNG and exits.
/// "--do a,b" opens parts of the screen (menu, rail, full...) on the way there.
/// </summary>
public static class SelfShot
{
    public static bool TryParse(string[] args, out string path, out string? page, out double delay)
    {
        path = ""; page = null; delay = 4;
        for (var i = 0; i < args.Length; i++)
        {
            if (args[i] == "--shot" && i + 1 < args.Length) path = args[++i];
            else if (args[i] == "--page" && i + 1 < args.Length) page = args[++i];
            else if (args[i] == "--delay" && i + 1 < args.Length) double.TryParse(args[++i], System.Globalization.CultureInfo.InvariantCulture, out delay);
        }
        return path.Length > 0;
    }

    public static void Schedule(Window w, string path, double delay, Action<string?>? navigate, string? page, string[] args)
    {
        if (page != null) navigate?.Invoke(page);
        var t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(delay) };
        t.Tick += (_, _) =>
        {
            t.Stop();
            try
            {
                var shot = Application.Current.Windows.OfType<Tellie.App.Views.PopOutWindow>().FirstOrDefault() as Window ?? w;
                var dpi = VisualTreeHelper.GetDpi(shot);
                var wpx = (int)Math.Ceiling(shot.ActualWidth * dpi.DpiScaleX); var hpx = (int)Math.Ceiling(shot.ActualHeight * dpi.DpiScaleY);
                var rtb = new RenderTargetBitmap(wpx, hpx, dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
                rtb.Render((Visual)shot.Content);
                var enc = new PngBitmapEncoder(); enc.Frames.Add(BitmapFrame.Create(rtb));
                Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
                using var fs = File.Create(path); enc.Save(fs);
            }
            catch (Exception ex) { File.WriteAllText(path + ".error.txt", ex.ToString()); }
            if (w is ShellWindow shell) shell.ReallyClose = true; // leave, rather than go to the tray
            Application.Current.Shutdown();
        };
        t.Start();
        var i = Array.IndexOf(args, "--do");
        if (i < 0 || i + 1 >= args.Length) return;
        var steps = new Queue<string>(args[i + 1].Split(','));
        var d = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.5) };
        d.Tick += (_, _) =>
        {
            if (steps.Count == 0) { d.Stop(); return; }
            var step = steps.Dequeue();
            if (step == "tabs") ((ShellWindow)w).GoToNav();   // highlight the current tab
            else if (step == "popout") ((ShellWindow)w).PopOut();
            else if (step == "popbar") Application.Current.Windows.OfType<Tellie.App.Views.PopOutWindow>().FirstOrDefault()?.ShowControls();
            else if (step == "next") ((Tellie.App.ViewModels.ShellViewModel)w.DataContext).Player.NextChannelCommand.Execute(null);
            else if (step.StartsWith("ch") && long.TryParse(step.AsSpan(2), out var id)) _ = PlayAsync(id);
            else if (step == "close") ((Tellie.App.ViewModels.ShellViewModel)w.DataContext).Player.CloseCommand.Execute(null);
            else if (step == "closewindow") w.Close();
            else if (step == "back") ((Tellie.App.ViewModels.ShellViewModel)w.DataContext).Player.SeekBackCommand.Execute(null);
            else if (step == "state")
            {
                var engine = ((Tellie.App.ViewModels.ShellViewModel)w.DataContext).Player.Engine;
                File.AppendAllText(path + ".state.txt", $"{engine.State} at {engine.PositionMs} ms, message '{((Tellie.App.ViewModels.ShellViewModel)w.DataContext).Player.Message}', window {(!w.IsVisible ? "hidden" : w.WindowState == WindowState.Minimized ? "minimised" : "open")}, picture {(Services.VideoStage.Current?.Showing == true ? "on screen" : "off")}{Environment.NewLine}");
            }
            else if (step == "osd") ((ShellWindow)w).PlayerHost.Peek();
            else if (step == "more") ((ShellWindow)w).PlayerHost.ShowMoreMenu();
            else if (step.StartsWith("clicktag=") && Tellie.App.Controls.Tv.Descendant<System.Windows.Controls.Button>((DependencyObject)w.Content, b => b.Tag as string == step[9..]) is { } tagged)
                tagged.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            else if (step == "pickrename" && Tellie.App.Controls.Tv.Descendant<System.Windows.Controls.Button>((DependencyObject)w.Content, b => b.Tag is Tellie.App.Controls.MenuEntry { Label: "Rename category" }) is { } entry)
                w.Dispatcher.BeginInvoke(() => entry.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent))); // the prompt waits, so not from inside this tick
            else if (step.StartsWith("type=") && Application.Current.Windows.OfType<Tellie.App.Views.InputDialog>().FirstOrDefault() is { } asking)
            {
                ((System.Windows.Controls.TextBox)asking.FindName("Box")).Text = step[5..].Replace('_', ' ');
                ((System.Windows.Controls.Button)asking.FindName("Yes")).RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            }
            // Highlights a button as hovering would, found by the start of its tooltip.
            else if (step.StartsWith("focustip=") && Tellie.App.Controls.Tv.Descendant<System.Windows.Controls.Button>((DependencyObject)w.Content, b => b.ToolTip is string tip && tip.StartsWith(step[9..], StringComparison.Ordinal)) is { } hovered)
                System.Windows.Input.Keyboard.Focus(hovered);
            else if (step == "screen") ((Tellie.App.ViewModels.ShellViewModel)w.DataContext).Player.ToggleFullscreenCommand.Execute(null);
            else if (step == "max") w.WindowState = WindowState.Maximized;
            else if (step == "min") w.WindowState = WindowState.Minimized;
            else if (step == "restore") w.WindowState = WindowState.Normal;
            else if (step.StartsWith("wheelat=")) WheelAt(w, step[8..]);
            else (((ShellWindow)w).CurrentPage)?.Debug(step);
        };
        d.Start();
    }

    /// <summary>A notch of the wheel at "across/down", as fractions of the window, on whatever is there.</summary>
    private static void WheelAt(Window w, string at)
    {
        var parts = at.Split('/').Select(p => double.Parse(p, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
        var hit = w.InputHitTest(new Point(parts[0] * w.ActualWidth, parts[1] * w.ActualHeight)) as DependencyObject;
        while (hit != null && hit is not UIElement) hit = LogicalTreeHelper.GetParent(hit);
        if (hit is UIElement over) Tellie.App.Controls.Tv.TurnWheel(over, -120);
    }

    private static async Task PlayAsync(long channelId)
    {
        if (await App.Services.GetRequiredService<Tellie.Data.CatalogueRepository>().GetChannelAsync(channelId) is { } channel)
            await App.Services.GetRequiredService<Services.PlaybackService>().PlayChannelAsync(channel);
    }
}
