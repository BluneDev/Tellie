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
                var shot = Application.Current.Windows.OfType<Tellie.App.Views.InputDialog>().FirstOrDefault() as Window
                    ?? Application.Current.Windows.OfType<Tellie.App.Views.PopOutWindow>().FirstOrDefault() as Window ?? w;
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
        var d = new DispatcherTimer { Interval = TimeSpan.FromSeconds(args.Contains("--fast") ? 1.0 : 1.5) };
        d.Tick += (_, _) =>
        {
            if (steps.Count == 0) { d.Stop(); return; }
            var step = steps.Dequeue();
            if (step.StartsWith("go=")) navigate?.Invoke(step[3..]);  // switch page, as a tab click does
            else if (step == "tabs") ((ShellWindow)w).GoToNav();   // highlight the current tab
            // The opening animation: intro=Neon plays it, intro=Neon@900 holds one moment.
            else if (step.StartsWith("frames=")) OpeningAnimation.Frames(Enum.Parse<Tellie.Core.Settings.OpeningStyle>(step[7..], true), path + "-" + step[7..]);
            else if (step.StartsWith("intro="))
            {
                var parts = step[6..].Split('@');
                ((ShellWindow)w).PlayOpening(Enum.Parse<Tellie.Core.Settings.OpeningStyle>(parts[0], true));
                if (parts.Length > 1) ((ShellWindow)w).Opening?.Freeze(double.Parse(parts[1], System.Globalization.CultureInfo.InvariantCulture));
            }
            else if (step == "introstate") File.AppendAllText(path + ".state.txt", $"opening {(((ShellWindow)w).Opening is { } o ? o.Ending ? "fading" : "playing" : "gone")}{Environment.NewLine}");
            else if (step == "rail") ((ShellWindow)w).OpenCategories(); // the guide's category list, as the logo opens it
            else if (step == "popout") ((ShellWindow)w).PopOut();
            else if (step == "popbar") Application.Current.Windows.OfType<Tellie.App.Views.PopOutWindow>().FirstOrDefault()?.ShowControls();
            else if (step == "next") ((Tellie.App.ViewModels.ShellViewModel)w.DataContext).Player.NextChannelCommand.Execute(null);
            else if (step.StartsWith("ch") && long.TryParse(step.AsSpan(2), out var id)) _ = PlayAsync(id);
            else if (step == "close") ((Tellie.App.ViewModels.ShellViewModel)w.DataContext).Player.CloseCommand.Execute(null);
            // Test aid: play a picture file straight into the engine (a still image is a one-frame video), and go full screen.
            else if (step.StartsWith("playfile=")) ((Tellie.App.ViewModels.ShellViewModel)w.DataContext).Player.Engine.Play(new Tellie.Playback.PlayRequest(new Uri(step[9..]).AbsoluteUri, false));
            else if (step == "full") ((Tellie.App.ViewModels.ShellViewModel)w.DataContext).ShowFull();
            else if (step == "closewindow") w.Close();
            else if (step == "back") ((Tellie.App.ViewModels.ShellViewModel)w.DataContext).Player.SeekBackCommand.Execute(null);
            else if (step == "state")
            {
                var engine = ((Tellie.App.ViewModels.ShellViewModel)w.DataContext).Player.Engine;
                File.AppendAllText(path + ".state.txt", $"{engine.State} at {engine.PositionMs} ms, playing {((Tellie.App.ViewModels.ShellViewModel)w.DataContext).Player.Playback.Current?.Kind} {((Tellie.App.ViewModels.ShellViewModel)w.DataContext).Player.Playback.Current?.Title}, message '{((Tellie.App.ViewModels.ShellViewModel)w.DataContext).Player.Message}', window {(!w.IsVisible ? "hidden" : w.WindowState == WindowState.Minimized ? "minimised" : "open")}, picture {(Services.VideoStage.Current?.Showing == true ? "on screen" : "off")}, behind live {((Tellie.App.ViewModels.ShellViewModel)w.DataContext).Player.IsBehindLive}, player {((Tellie.App.ViewModels.ShellViewModel)w.DataContext).Mode}, full screen {((Tellie.App.ViewModels.ShellViewModel)w.DataContext).Player.IsFullscreen}, controls {(((FrameworkElement)((ShellWindow)w).PlayerHost.FindName("Chrome")) is { IsVisible: true, IsHitTestVisible: true } ? "up" : "away")}, curtain {(Application.Current.Windows.OfType<Tellie.App.Controls.ScreenCurtain>().Any() ? "up" : "gone")}{(((ShellWindow)w).PlayerHost.VolumeOpen ? ", volume out" : "")}, window background {((System.Windows.Interop.HwndSource)PresentationSource.FromVisual(w)).CompositionTarget.BackgroundColor}{Environment.NewLine}");
            }
            else if (step == "osd") ((ShellWindow)w).PlayerHost.Peek();
            else if (step == "bar") ((ShellWindow)w).PlayerHost.Show(); // the controls alone; "osd" opens the volume too
            else if (step == "scoreboard") ((ShellWindow)w).PlayerHost.PeekScoreboard();
            // Changing the theme must leave the window see-through, or the video behind it is hidden. Writes what the window looks like.
            else if (step == "themecheck" || step == "themereport")
            {
                var win = (Window)w;
                var source = PresentationSource.FromVisual(win) as System.Windows.Interop.HwndSource;
                File.AppendAllText(path + ".theme.txt", $"{step}: background={win.Background}, surface={source?.CompositionTarget?.BackgroundColor}\n");
                if (step == "themecheck")
                    Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions.GetRequiredService<Tellie.Core.Settings.SettingsStore>(App.Services)
                        .Update(s => s.ThemeColour = s.ThemeColour == Tellie.Core.Settings.ThemeColour.Teal ? Tellie.Core.Settings.ThemeColour.Green : Tellie.Core.Settings.ThemeColour.Teal);
            }
            else if (step == "more") ((ShellWindow)w).PlayerHost.ShowMoreMenu();
            else if (step.StartsWith("clicktag=") && Tellie.App.Controls.Tv.Descendant<System.Windows.Controls.Button>((DependencyObject)w.Content, b => b.Tag as string == step[9..]) is { } tagged)
                tagged.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            // A button by what it says, for those with no tag (the Settings tabs); "_" stands for a space.
            else if (step.StartsWith("clicktext=") && Tellie.App.Controls.Tv.Descendant<System.Windows.Controls.Button>((DependencyObject)w.Content, b => b.Content as string == step[10..].Replace('_', ' ')) is { } named)
                named.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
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
            else if (step == "pause") ((Tellie.App.ViewModels.ShellViewModel)w.DataContext).Player.PlayPauseCommand.Execute(null);
            else if (step == "golive") ((Tellie.App.ViewModels.ShellViewModel)w.DataContext).Player.GoLiveCommand.Execute(null);
            else if (step == "focused") // what the keyboard is on, written with the click report
                File.AppendAllText(Environment.GetEnvironmentVariable("TELLIE_SHOT_HITS") ?? "hits.txt",
                    $"focus: {System.Windows.Input.Keyboard.FocusedElement?.GetType().Name ?? "nothing"} {(System.Windows.Input.Keyboard.FocusedElement as FrameworkElement)?.Name} {(System.Windows.Input.Keyboard.FocusedElement as FrameworkElement)?.Tag?.GetType().Name} {((System.Windows.Input.Keyboard.FocusedElement as FrameworkElement)?.Tag as Tellie.App.ViewModels.VodItem)?.Name}{(System.Windows.Input.Keyboard.FocusedElement as System.Windows.Controls.ContentControl)?.Content as string}{Environment.NewLine}");
            else if (step.StartsWith("key=") && Enum.TryParse<System.Windows.Input.Key>(step[4..], out var key)) // as pressed on the keyboard
                System.Windows.Input.InputManager.Current.ProcessInput(new System.Windows.Input.KeyEventArgs(System.Windows.Input.Keyboard.PrimaryDevice, PresentationSource.FromVisual(w)!, Environment.TickCount, key) { RoutedEvent = System.Windows.Input.Keyboard.PreviewKeyDownEvent });
            // The pointer moving off whatever it had lit.
            else if (step == "unhover") (System.Windows.Input.Keyboard.FocusedElement as UIElement)?.RaiseEvent(new System.Windows.Input.MouseEventArgs(System.Windows.Input.Mouse.PrimaryDevice, Environment.TickCount) { RoutedEvent = System.Windows.Input.Mouse.MouseLeaveEvent });
            else if (step == "press") (System.Windows.Input.Keyboard.FocusedElement as System.Windows.Controls.Button)?.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            else if (step.StartsWith("trace=")) Trace(w, step[6..]);
            else if (step == "clickvideo")
            {
                // As a real press goes: the tunnelling event first, then, unless that took it, the click.
                System.Windows.Input.MouseButtonEventArgs Press(RoutedEvent e) => new(System.Windows.Input.Mouse.PrimaryDevice, Environment.TickCount, System.Windows.Input.MouseButton.Left) { RoutedEvent = e };
                var preview = Press(System.Windows.Input.Mouse.PreviewMouseDownEvent);
                ((ShellWindow)w).PlayerHost.RaiseEvent(preview);
                if (!preview.Handled) ((ShellWindow)w).PlayerHost.RaiseEvent(Press(UIElement.MouseLeftButtonDownEvent));
            }
            else if (step.StartsWith("grab=")) ((Tellie.App.ViewModels.ShellViewModel)w.DataContext).Player.Engine.Snapshot(Path.Combine(Path.GetDirectoryName(path)!, step[5..] + ".png"));
            else if (step == "hit") Hit(w);
            else if (step is "titlebaroff" or "titlebaron") ((ShellWindow)w).SetTitleBar(step == "titlebaron");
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
    /// <summary>Goes to a page and notes, every frame for a second and a half, how visible it and its main parts are.
    /// A number that falls, or leaps, is seen as a flash.</summary>
    private static void Trace(Window w, string page)
    {
        var series = new Dictionary<string, List<int>>();
        var clock = System.Diagnostics.Stopwatch.StartNew();
        ((Tellie.App.ViewModels.ShellViewModel)w.DataContext).Navigate(page);
        void Frame(object? s, EventArgs e)
        {
            if (((ShellWindow)w).CurrentPage is FrameworkElement view)
                foreach (var name in new[] { "", "Hero", "Body", "Rows", "Browse" })
                    if ((name == "" ? view : view.FindName(name)) is FrameworkElement part && part.IsVisible)
                    {
                        var seen = 1.0;
                        for (DependencyObject? at = part; at is UIElement u; at = System.Windows.Media.VisualTreeHelper.GetParent(at)) seen *= u.Opacity;
                        var key = name == "" ? "page" : name;
                        if (!series.TryGetValue(key, out var list)) series[key] = list = new();
                        var now = (int)Math.Round(seen * 100);
                        if (list.Count == 0 || list[^1] != now) list.Add(now);
                    }
            if (clock.ElapsedMilliseconds < 1400) return;
            System.Windows.Media.CompositionTarget.Rendering -= Frame;
            File.AppendAllText(Environment.GetEnvironmentVariable("TELLIE_SHOT_HITS") ?? "hits.txt",
                string.Concat(series.Select(p => $"{page,-9} {p.Key,-7} {string.Join(" ", p.Value)}{Environment.NewLine}")));
        }
        System.Windows.Media.CompositionTarget.Rendering += Frame;
    }

    /// <summary>What a click would land on: at the tabs, and at the first posters. Written beside the picture.</summary>
    private static void Hit(Window w)
    {
        var lines = new System.Text.StringBuilder();
        var targets = new List<System.Windows.Controls.Button>();
        void Gather(DependencyObject at)
        {
            if (at is System.Windows.Controls.Button { IsVisible: true } b) targets.Add(b);
            for (var i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(at); i++) Gather(System.Windows.Media.VisualTreeHelper.GetChild(at, i));
        }
        Gather(w);
        foreach (var button in targets.Take(14))
        {
            var centre = button.TransformToAncestor(w).Transform(new Point(button.ActualWidth / 2, button.ActualHeight / 2));
            var got = w.InputHitTest(centre) as DependencyObject;
            var reached = false;
            for (var at = got; at != null; at = at is System.Windows.Media.Visual ? System.Windows.Media.VisualTreeHelper.GetParent(at) : LogicalTreeHelper.GetParent(at))
                if (at == button) { reached = true; break; }
            var name = button.Tag?.GetType().Name ?? (button.ToolTip as string) ?? button.Content?.GetType().Name;
            lines.AppendLine($"{name} at {centre.X:0},{centre.Y:0}: {(reached ? "reached" : "BLOCKED by " + got?.GetType().Name + " " + (got as FrameworkElement)?.Name)}");
        }
        System.IO.File.AppendAllText(Environment.GetEnvironmentVariable("TELLIE_SHOT_HITS") ?? "hits.txt", lines.ToString());
    }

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
