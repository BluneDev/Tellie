using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Tellie.App.Controls;
using Tellie.App.Infrastructure;
using Tellie.App.ViewModels;
using Tellie.App.Views;
using Tellie.Core.Settings;

namespace Tellie.App;

public partial class ShellWindow : Window
{
    private readonly ShellViewModel _vm;
    private readonly SettingsStore _settings;
    private readonly Dictionary<object, FrameworkElement> _views = new();
    private readonly Dictionary<string, Button> _tabs = new();
    private readonly Image _logo = new()
    {
        Source = new System.Windows.Media.Imaging.BitmapImage(new Uri("pack://application:,,,/Resources/logo.png")),
        Height = 24, Width = 24, Margin = new Thickness(0, 0, 14, 0), VerticalAlignment = VerticalAlignment.Center,
    };
    private readonly TextBlock _clock = Tv.Text("", 12);
    private WindowState _beforeFullscreen;
    private (double Width, double Height) _smallest;
    private System.Windows.Shell.WindowChrome? _chrome;
    private bool _fullscreen;
    public bool ReallyClose { get; set; }
    public Func<bool>? ConfirmClose { get; set; }

    public ShellWindow(ShellViewModel vm, SettingsStore settings)
    {
        _vm = vm; _settings = settings;
        DataContext = vm;
        InitializeComponent();
        TvMenu.Attach(Overlay);
        BuildNav();
        DragScroll.Install(this);
        BuildCaptionButtons();
        ShowToast();
        vm.PropertyChanged += OnVmChanged;
        vm.Player.PropertyChanged += OnPlayerChanged;
        settings.Changed += _ => Ui.Post(() => { BuildNav(); Rescale(); });
        Root.SizeChanged += (_, _) => Rescale();
        StateChanged += (_, _) => Rescale();
        // Coming back from the taskbar while full screen has to cover the whole screen again.
        StateChanged += (_, _) => Dispatcher.BeginInvoke(CoverScreen);
        Loaded += (_, _) => { Rescale(); Page?.FocusDefault(); };
        Closed += (_, _) => ClosePopOut();
        vm.Selected = vm.Pages.FirstOrDefault(p => p.Key == "live") ?? vm.Pages.FirstOrDefault();
    }

    private ITvPage? Page => PageHost.Content as ITvPage;
    internal ITvPage? CurrentPage => Page;

    private void Rescale()
    {
        if (Root.ActualWidth < 1 || Root.ActualHeight < 1) return;
        // The side menu gets its own width, so the pages keep theirs.
        var scale = Math.Min(Root.ActualWidth / (_settings.Current.ModernLayout ? 960 + SideMenu : 960), Root.ActualHeight / 540);
        Stage.LayoutTransform = new ScaleTransform(scale, scale);
    }

    // ---- Navigation -----------------------------------------------------------------------------------------

    private const double SideMenu = 76;

    /// <summary>Tabs along the top, as in the original, or (trial look) a menu down the left side.</summary>
    private void BuildNav()
    {
        var s = _settings.Current;
        var side = s.ModernLayout;
        Nav.Orientation = side ? Orientation.Vertical : Orientation.Horizontal;
        Nav.Width = side ? SideMenu : double.NaN;
        Nav.Margin = side ? new Thickness(0) : new Thickness(24, 22, 0, 0);
        PageHost.Margin = new Thickness(side ? SideMenu : 0, 0, 0, 0);
        NavShade.Visibility = side ? Visibility.Visible : Visibility.Collapsed;
        _logo.Width = _logo.Height = side ? 34 : 24;
        _logo.Margin = side ? new Thickness(0, 16, 0, 14) : new Thickness(0, 0, 14, 0);
        var wasFocused = _tabs.FirstOrDefault(t => t.Value.IsKeyboardFocused).Key;
        Nav.Children.Clear();
        _tabs.Clear();
        Detach(_clock);
        Nav.Children.Add(_logo);
        foreach (var item in _vm.Pages)
        {
            if (item.Key == "recordings" && !s.RecordingOn || item.Key == "sports" && !s.SportsTab) continue;
            var icon = Tv.Icon(item.Icon, side ? 17 : 14);
            var label = Tv.Text(item.Title, side ? 9 : 12, FontWeights.Medium).With(margin: side ? new Thickness(0, 4, 0, 0) : new Thickness(7, 0, 0, 0));
            if (side) { icon.HorizontalAlignment = HorizontalAlignment.Center; label.HorizontalAlignment = HorizontalAlignment.Center; }
            // Search is just the magnifying glass.
            var content = item.Key == "search" ? (UIElement)icon : side ? Tv.Column(icon, label) : Tv.Row(icon, label);
            var tab = Tv.Button("TvTab", content, () => _vm.Selected = item);
            Tv.SetSelected(tab, _vm.Selected == item);
            if (side) { tab.Padding = new Thickness(0, 7, 0, 6); tab.Margin = new Thickness(7, 0, 7, 3); Tv.SetRadius(tab, new CornerRadius(10)); }
            if (item.Key == "search") tab.ToolTip = item.Title;
            _tabs[item.Key] = tab;
            Nav.Children.Add(tab);
        }
        SetClock();
        _clock.Margin = side ? new Thickness(0, 14, 0, 0) : new Thickness(14, 0, 0, 0); _clock.VerticalAlignment = VerticalAlignment.Center;
        _clock.HorizontalAlignment = side ? HorizontalAlignment.Center : HorizontalAlignment.Left;
        _clock.TextAlignment = side ? TextAlignment.Center : TextAlignment.Left;
        _clock.FontSize = side ? 10 : 12;
        Nav.Children.Add(_clock);
        if (wasFocused != null && _tabs.TryGetValue(wasFocused, out var again)) Tv.FocusLater(again);
    }

    /// <summary>The time and date on one line, or one above the other in the narrow side menu.</summary>
    private void SetClock()
    {
        var text = _vm.ShowClock ? _vm.Clock : "";
        _clock.Text = _settings.Current.ModernLayout ? text.Replace("  ", "\n") : text;
    }

    private static void Detach(FrameworkElement e)
 => (e.Parent as Panel)?.Children.Remove(e);

    private void FocusNav()
    {
        if (_vm.Selected != null && _tabs.TryGetValue(_vm.Selected.Key, out var tab)) tab.Focus();
    }

    private void ShowPage()
    {
        var model = _vm.CurrentPage;
        if (model == null) return;
        if (!_views.TryGetValue(model, out var view))
        {
            view = model switch
            {
                LiveTvViewModel => new LiveTvView(),
                VodViewModel => new VodView(),
                SearchViewModel => new SearchView(),
                RecordingsViewModel => new RecordingsView(),
                SportsViewModel => new SportsView(),
                SettingsViewModel => new SettingsView(),
                _ => new UserControl(),
            };
            view.DataContext = model;
            Motion.SetFromY(view, 12);
            Motion.SetAppear(view, true);
            _views[model] = view;
        }
        ShowNav(true);
        PageHost.Content = view;
        foreach (var (key, tab) in _tabs) Tv.SetSelected(tab, key == _vm.Selected?.Key);
        // Keep the focus on the tabs while the user is moving along them.
        if (!Nav.IsKeyboardFocusWithin) Dispatcher.BeginInvoke(() => Page?.FocusDefault(), System.Windows.Threading.DispatcherPriority.Loaded);
    }

    // ---- View model ------------------------------------------------------------------------------------------

    private void OnVmChanged(object? s, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(ShellViewModel.CurrentPage): ShowPage(); break;
            case nameof(ShellViewModel.Mode): ApplyMode(); break;
            case nameof(ShellViewModel.Clock) or nameof(ShellViewModel.ShowClock): SetClock(); break;
            case nameof(ShellViewModel.Toast): ShowToast(); break;
        }
    }

    private void OnPlayerChanged(object? s, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(PlayerViewModel.IsFullscreen)) ApplyFullscreen();
        if (e.PropertyName == nameof(PlayerViewModel.HasContent) && !_vm.Player.HasContent) ClosePopOut();
        if (e.PropertyName == nameof(PlayerViewModel.Message)) ShowToast();
    }

    /// <summary>The notice line. While not full screen it also shows the player's own messages (channel numbers, volume).</summary>
    private void ShowToast()
    {
        var text = _vm.Toast;
        if (string.IsNullOrEmpty(text) && _vm.Mode != PlayerMode.Full && _vm.Player.Message.StartsWith("Channel ", StringComparison.Ordinal)) text = _vm.Player.Message;
        ToastText.Text = text;
        ToastBox.Visibility = string.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible;
    }

    private void ApplyMode()
    {
        var full = _vm.Mode == PlayerMode.Full;
        PlayerHost.Visibility = full ? Visibility.Visible : Visibility.Collapsed;
        Pages.Visibility = full ? Visibility.Hidden : Visibility.Visible;
        CaptionButtons.Visibility = _fullscreen ? Visibility.Collapsed : Visibility.Visible;
        if (full) ClosePopOut();
        if (full) PlayerHost.Activate();
        else
        {
            PlayerHost.Deactivate();
            if (_fullscreen) _vm.Player.ToggleFullscreenCommand.Execute(null);
            Dispatcher.BeginInvoke(() => Page?.FocusDefault(), System.Windows.Threading.DispatcherPriority.Loaded);
        }
    }

    private void ApplyFullscreen()
    {
        var fs = _vm.Player.IsFullscreen;
        if (fs == _fullscreen) return;
        _fullscreen = fs;
        if (fs)
        {
            _beforeFullscreen = WindowState;
            WindowState = WindowState.Normal;
            ResizeMode = ResizeMode.NoResize;
            _smallest = (MinWidth, MinHeight);
            (MinWidth, MinHeight) = (0, 0); // an upright screen is narrower than the smallest window
            // The custom title bar trims a maximised window to the space above the taskbar, cutting off the player's
            // buttons even though the window itself is the size of the screen. There is no title bar in full screen.
            _chrome = System.Windows.Shell.WindowChrome.GetWindowChrome(this);
            System.Windows.Shell.WindowChrome.SetWindowChrome(this, null);
            WindowState = WindowState.Maximized;
            CoverScreen();
            _vm.ShowFull();
        }
        else
        {
            WindowState = WindowState.Normal;
            ResizeMode = ResizeMode.CanResize;
            System.Windows.Shell.WindowChrome.SetWindowChrome(this, _chrome);
            (MinWidth, MinHeight) = _smallest;
            WindowState = _beforeFullscreen == WindowState.Minimized ? WindowState.Normal : _beforeFullscreen;
        }
        CaptionButtons.Visibility = fs ? Visibility.Collapsed : Visibility.Visible;
        Rescale();
    }

    /// <summary>Full screen covers the taskbar too. Coming from a maximised window, Windows keeps that window's size and
    /// leaves the bottom of the screen (and the player's buttons) cut off, so the size is set outright.</summary>
    private void CoverScreen()
    {
        if (!_fullscreen || WindowState != WindowState.Maximized) return;
        var window = new System.Windows.Interop.WindowInteropHelper(this).Handle;
        var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        if (!GetMonitorInfo(MonitorFromWindow(window, 2), ref info)) return;
        var area = info.Monitor;
        SetWindowPos(window, IntPtr.Zero, area.Left, area.Top, area.Right - area.Left, area.Bottom - area.Top, 0x0004 | 0x0010 | 0x0020); // same order, no focus, redo the frame
    }

    // ---- Maximising a window with no frame: stop at the taskbar, except when full screen ---------------------------

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        System.Windows.Interop.HwndSource.FromHwnd(new System.Windows.Interop.WindowInteropHelper(this).Handle)?.AddHook(
            (IntPtr window, int message, IntPtr w, IntPtr l, ref bool handled) =>
            {
                if (message != 0x0024) return IntPtr.Zero; // WM_GETMINMAXINFO
                var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
                if (!GetMonitorInfo(MonitorFromWindow(window, 2), ref info)) return IntPtr.Zero;
                var area = _fullscreen ? info.Monitor : info.Work;
                var limits = Marshal.PtrToStructure<MinMaxInfo>(l);
                limits.MaxPosition = new NativePoint { X = area.Left - info.Monitor.Left, Y = area.Top - info.Monitor.Top };
                limits.MaxSize = new NativePoint { X = area.Right - area.Left, Y = area.Bottom - area.Top };
                var dpi = VisualTreeHelper.GetDpi(this);
                limits.MinTrackSize = new NativePoint { X = (int)(MinWidth * dpi.DpiScaleX), Y = (int)(MinHeight * dpi.DpiScaleY) };
                limits.MaxTrackSize = new NativePoint { X = Math.Max(limits.MaxTrackSize.X, limits.MaxSize.X), Y = Math.Max(limits.MaxTrackSize.Y, limits.MaxSize.Y) };
                Marshal.StructureToPtr(limits, l, false);
                handled = true;
                return IntPtr.Zero;
            });
    }

    [StructLayout(LayoutKind.Sequential)] private struct NativePoint { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] private struct NativeRect { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] private struct MinMaxInfo { public NativePoint Reserved, MaxSize, MaxPosition, MinTrackSize, MaxTrackSize; }
    [StructLayout(LayoutKind.Sequential)] private struct MonitorInfo { public int Size; public NativeRect Monitor, Work; public int Flags; }
    [DllImport("user32.dll")] private static extern IntPtr MonitorFromWindow(IntPtr window, int flags);
    [DllImport("user32.dll")] private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags);

    private void BuildCaptionButtons()
    {
        Button Make(string icon, string tip, Action click)
        {
            var path = Tv.Icon(icon, 11);
            var b = new Button { Content = path, ToolTip = tip, Width = 34, Height = 22, Focusable = false };
            b.SetResourceReference(StyleProperty, "TvItem");
            b.Margin = new Thickness(0); b.Padding = new Thickness(0);
            b.HorizontalContentAlignment = HorizontalAlignment.Center;
            b.Click += (_, _) => click();
            CaptionButtons.Children.Add(b);
            return b;
        }
        Make(Icons.Minimise, "Minimise", () => WindowState = WindowState.Minimized);
        Make(Icons.Maximise, "Maximise", () => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized);
        Make(Icons.Close, "Close", Close);
        CaptionButtons.MouseEnter += (_, _) => CaptionButtons.Opacity = 1;
        CaptionButtons.MouseLeave += (_, _) => CaptionButtons.Opacity = 0.35;
    }

    // ---- The pop-out window ------------------------------------------------------------------------------------

    private PopOutWindow? _popOut;
    private bool _popOutClosing;

    /// <summary>Moves the picture into its own small window and brings the app back to browsing.</summary>
    public void PopOut()
    {
        if (!_vm.Player.HasContent) return;
        if (_fullscreen) _vm.Player.ToggleFullscreenCommand.Execute(null);
        _vm.Dock();
        if (_popOut != null) { _popOut.Activate(); return; }
        _popOutClosing = false;
        _popOut = new PopOutWindow(_vm.Player);
        _popOut.ReturnRequested += () => { _vm.ShowFull(); Activate(); };
        _popOut.Closed += (_, _) =>
        {
            _popOut = null;
            if (!_popOutClosing) _vm.Player.StopCommand.Execute(null); // the user closed it: stop, rather than play unseen
        };
        _popOut.Show();
    }

    private void ClosePopOut()
    {
        if (_popOut == null) return;
        _popOutClosing = true;
        _popOut.Close();
    }

    // ---- Keys ------------------------------------------------------------------------------------------------

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        var mods = Keyboard.Modifiers;
        if (TvMenu.IsOpen) { if (TvMenu.HandleKey(key)) e.Handled = true; return; }
        if (mods.HasFlag(ModifierKeys.Alt)) return;

        // Typing in a text box must never be taken as a player shortcut.
        if (Keyboard.FocusedElement is TextBox or PasswordBox)
        {
            var box = (UIElement)Keyboard.FocusedElement;
            if (key == Key.Down) { box.MoveFocus(new TraversalRequest(FocusNavigationDirection.Down)); e.Handled = true; }
            else if (key == Key.Up) { if (!box.MoveFocus(new TraversalRequest(FocusNavigationDirection.Up))) FocusNav(); e.Handled = true; }
            else if (key == Key.Escape) { if (Page?.HandleBack() != true) FocusNav(); e.Handled = true; }
            return;
        }

        if (_vm.Mode == PlayerMode.Full) { if (PlayerHost.HandleKey(key, mods)) e.Handled = true; return; }

        if (key == Key.F11) { _vm.ShowFull(); _vm.Player.ToggleFullscreenCommand.Execute(null); e.Handled = true; return; }

        if (Nav.IsKeyboardFocusWithin)
        {
            var side = _settings.Current.ModernLayout;
            // Into the page: down from the top tabs, right from the side menu (where up and down move along it).
            if (key == (side ? Key.Right : Key.Down)) { Page?.FocusDefault(); e.Handled = true; }
            else if (key == (side ? Key.Left : Key.Up)) e.Handled = true;
            else if (key is Key.Escape or Key.Back && _vm.Selected?.Key != "live") { _vm.Navigate("live"); e.Handled = true; }
            else if (IsPlayerKey(key, mods) && _vm.Player.HandleKey(key, mods)) e.Handled = true;
            return;
        }

        if (Page?.HandleKey(key, mods) == true) { e.Handled = true; return; }
        if (IsPlayerKey(key, mods) && _vm.Player.HandleKey(key, mods)) { e.Handled = true; return; }
        if (key is Key.Escape or Key.Back or Key.BrowserBack)
        {
            if (Page?.HandleBack() != true) FocusNav();
            e.Handled = true;
        }
    }

    /// <summary>Keys the player answers to from any screen. Arrows stay with the screen.</summary>
    private bool IsPlayerKey(Key key, ModifierKeys mods) =>
        key is >= Key.D0 and <= Key.D9 or >= Key.NumPad0 and <= Key.NumPad9
            or Key.MediaPlayPause or Key.VolumeUp or Key.VolumeDown or Key.VolumeMute or Key.M
        || key == Key.Enter && _vm.Player.HasDigits
        || key == Key.F && mods == ModifierKeys.None && _vm.Player.HasContent
        || key is Key.R or Key.S && mods == ModifierKeys.Control;

    /// <summary>A panel that covers the screen (the category rail) hides the tabs while it is open.</summary>
    public void ShowNav(bool show)
    {
        Nav.Visibility = show ? Visibility.Visible : Visibility.Hidden;
        NavShade.Visibility = show && _settings.Current.ModernLayout ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>Raises the focus to the tabs (Up from the top of a screen).</summary>
    public void GoToNav() => FocusNav();

    private void Window_Closing(object? sender, CancelEventArgs e)
    {
        if (ReallyClose) return;
        if (ConfirmClose != null && !ConfirmClose()) e.Cancel = true;
    }
}
