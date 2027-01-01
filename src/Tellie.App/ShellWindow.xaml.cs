using System.ComponentModel;
using Tellie.App.Services;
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

        Height = 24, Width = 24, Margin = new Thickness(0, 0, 14, 0), VerticalAlignment = VerticalAlignment.Center,
    };
    private readonly TextBlock _navClock = Tv.Text("", 12);  // next to the tabs
    private Button? _home;      // the logo
    private Button? _watching;  // "LIVE" (or "MOVIE", "SERIES"), while something plays behind the other pages
    private Button? _stopWatching;  // beside it for a film or an episode
    private Border? _watchingPill;  // the dark pill the two sit in, like the one on the Live picture
    private TextBlock? _watchingText;
    private System.Windows.Shapes.Ellipse? _watchingDot;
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
        _lock = new LockCover(vm.Lock, Close);
        LockHost.Children.Add(_lock);
        BuildNav();
        MenuScrim.MouseLeftButtonUp += (_, e) => { e.Handled = true; CloseMenu(); };
        MenuHandle.MouseEnter += (_, _) => OpenMenu();
        MenuHandle.MouseLeftButtonUp += (_, e) => { e.Handled = true; OpenMenu(); };
        Nav.MouseLeave += (_, _) => { if (Side) CloseMenu(); };
        DragScroll.Install(this);
        _logo.SetResourceReference(Image.SourceProperty, "AppLogo");
        BuildCaptionButtons();
        ShowToast();
        vm.PropertyChanged += OnVmChanged;
        vm.Player.PropertyChanged += OnPlayerChanged;
        vm.Player.Playback.NowPlayingChanged += _ => ShowWatching();
        settings.Changed += _ => Ui.Post(() => { BuildNav(); Rescale(); });
        Root.SizeChanged += (_, _) => Rescale();
        StateChanged += (_, _) => Rescale();
        // Coming back from the taskbar while full screen has to cover the whole screen again.
        StateChanged += (_, _) => Dispatcher.BeginInvoke(CoverScreen);
        Loaded += (_, _) => { Rescale(); if (vm.Lock.Locked) _lock.FocusPad(); else Page?.FocusDefault(); };
        Activated += (_, _) => { if (vm.Lock.Locked && !_lock.IsKeyboardFocusWithin) _lock.FocusPad(); };
        vm.Lock.Changed += ShowLock;
        Closed += (_, _) => ClosePopOut();
        vm.Selected = vm.Pages.FirstOrDefault(p => p.Key == vm.StartPage) ?? vm.Pages.FirstOrDefault();
        ShowLock();
    }

    private readonly LockCover _lock;
    private OpeningAnimation? _opening;
    public OpeningAnimation? Opening => _opening;

    /// <summary>
    /// Plays an opening animation over the whole window, under its buttons. A key or a click ends it early. Nothing else is
    /// heard until it has finished.
    /// </summary>
    public void PlayOpening(Tellie.Core.Settings.OpeningStyle style)
    {
        if (_opening != null) { _opening.Silence(); Root.Children.Remove(_opening); }
        var settings = _settings.Current;
        var opening = _opening = new OpeningAnimation(style, settings.OpeningSoundOn && settings.Volume > 0 ? settings.OpeningTune : null, settings.LogoTheme);
        var engine = _vm.Player.Engine;
        engine.Held = true;
        opening.Finished += () =>
        {
            Root.Children.Remove(opening);
            if (_opening != opening) return; // another has taken its place
            _opening = null;
            engine.Held = false;
        };
        Root.Children.Insert(Root.Children.IndexOf(CaptionButtons), opening);
    }

    /// <summary>Puts the lock screen over everything, or takes it away.</summary>
    private void ShowLock()
    {
        var locked = _vm.Lock.Locked;
        if (locked) { TvMenu.Close(); ClosePopOut(); CloseMenu(restore: false); }
        LockHost.Visibility = locked ? Visibility.Visible : Visibility.Collapsed;
        Pages.Visibility = locked ? Visibility.Hidden : Visibility.Visible;
        if (locked) _lock.FocusPad();
        else if (IsLoaded) Page?.FocusDefault();
    }

    // Every page stays in this grid once made, and is hidden rather than taken out: putting a big page (hundreds of poster rows) back into the
    // window made WPF send all its pictures and brushes again, a quarter of a second for Movies.
    private readonly Grid _pages = new();
    private FrameworkElement? _pageView;
    private ITvPage? Page => _pageView as ITvPage;
    internal ITvPage? CurrentPage => Page;

    private void Rescale()
    {
        if (Root.ActualWidth < 1 || Root.ActualHeight < 1) return;
        // Interface size is the same scaling with the picture of the screen made smaller: everything draws bigger.
        var scale = Math.Min(Root.ActualWidth / 960, Root.ActualHeight / 540) * _settings.Current.InterfaceScale;
        Stage.LayoutTransform = new ScaleTransform(scale, scale);
    }

    // ---- Navigation -----------------------------------------------------------------------------------------

    // The Alternative UI's menu: out of sight, and slid out over the page when asked for.
    private const double SideMenu = 190;
    private bool _menuOpen, _navShown = true;
    private IInputElement? _beforeMenu;

    private bool Side => _settings.Current.ModernLayout;

    /// <summary>Tabs along the top, as in the original, or (Alternative UI) a menu that slides out at the left.</summary>
    private void BuildNav()
    {
        var s = _settings.Current;
        var side = s.ModernLayout;
        if (!side) _menuOpen = false;
        Nav.Orientation = side ? Orientation.Vertical : Orientation.Horizontal;
        Nav.Width = side ? SideMenu : double.NaN;
        Nav.Margin = side ? new Thickness(0) : new Thickness(24, 22, 0, 0);
        // The side menu is the whole column, so that the mouse resting between two lines has not left it.
        Nav.VerticalAlignment = side ? VerticalAlignment.Stretch : VerticalAlignment.Top;
        Nav.Background = side ? Brushes.Transparent : null;
        _logo.Width = _logo.Height = side ? 30 : 24;
        _logo.Margin = side ? new Thickness(0) : new Thickness(0, 0, 14, 0); // the gap to the tabs belongs to the top look only
        _home ??= Tv.Button("TvTab", _logo, OpenCategories);
        _home.ToolTip = "Categories";
        _home.Background = Brushes.Transparent; // no wash behind the logo on hover
        _home.Focusable = false; // a mouse click would leave the focus glow on it; keys reach the categories another way
        _home.Padding = new Thickness(3);
        _home.Margin = side ? new Thickness(20, 16, 0, 18) : new Thickness(0, 0, 11, 0);
        _home.HorizontalAlignment = HorizontalAlignment.Left;
        _home.VerticalAlignment = VerticalAlignment.Center;
        _home.HorizontalContentAlignment = HorizontalAlignment.Center; // the picture in the middle of its button, level with the menu items below
        _home.VerticalContentAlignment = VerticalAlignment.Center;
        _logo.HorizontalAlignment = HorizontalAlignment.Center;
        var wasFocused = _tabs.FirstOrDefault(t => t.Value.IsKeyboardFocused).Key;
        Nav.Children.Clear();
        _tabs.Clear();
        Nav.Children.Add(_home);
        // The side menu has Search at its head, where it is quickest to reach.
        foreach (var item in side ? _vm.Pages.OrderBy(p => p.Key == "search" ? 0 : 1) : _vm.Pages.AsEnumerable())
        {
            if (!s.TabShown(item.Key) || item.Key == "recordings" && !s.RecordingOn || item.Key == "sports" && !s.SportsTab || item.Key == "settings" && s.SettingsInCategoryList) continue;
            var icon = Tv.Icon(item.Icon, side ? 16 : 14);
            var label = Tv.Text(item.Title, side ? 13 : 12, FontWeights.Medium).With(margin: new Thickness(side ? 12 : 7, 0, 0, 0));
            // Along the top, Search is just the magnifying glass.
            var content = item.Key == "search" && !side ? (UIElement)icon : Tv.Row(icon, label);
            var tab = Tv.Button("TvTab", content, () => Choose(item));
            Tv.SetSelected(tab, _vm.Selected == item);
            if (side) { tab.Padding = new Thickness(13, 9, 13, 9); tab.Margin = new Thickness(10, 0, 10, 3); tab.HorizontalContentAlignment = HorizontalAlignment.Left; Tv.SetRadius(tab, new CornerRadius(10)); }
            if (item.Key == "search" && !side) tab.ToolTip = item.Title;
            _tabs[item.Key] = tab;
            Nav.Children.Add(tab);
        }
        // The guide keeps the time next to the tabs, or under them in the side menu.
        _navClock.Margin = side ? new Thickness(23, 16, 0, 0) : new Thickness(14, 0, 0, 0);
        _navClock.VerticalAlignment = VerticalAlignment.Center;
        _navClock.HorizontalAlignment = HorizontalAlignment.Left;
        (_navClock.Parent as Panel)?.Children.Remove(_navClock);
        Nav.Children.Add(_navClock);
        SetClock();
        _watchingDot = new System.Windows.Shapes.Ellipse { Width = 8, Height = 8, Fill = new SolidColorBrush(Color.FromRgb(0xE5, 0x39, 0x35)), Margin = new Thickness(0, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center };
        _watchingText = Tv.Text("LIVE", 11, FontWeights.Bold);
        _watching = Tv.Button("TvTab", Tv.Row(_watchingDot, _watchingText), BackToPlaying);
        Tv.SetRadius(_watching, new CornerRadius(10));
        _watching.Padding = new Thickness(10, 5, 8, 5);
        _watching.Margin = new Thickness(0);
        _watching.Background = Brushes.Transparent;
        _watching.Foreground = _watchingText.Foreground = Brushes.White;
        var stopIcon = Tv.Icon(Icons.Stop, 10);
        stopIcon.Opacity = 0.75;
        _stopWatching = Tv.Button("TvTab", stopIcon, StopWatching);
        _stopWatching.ToolTip = "Stop";
        Tv.SetRadius(_stopWatching, new CornerRadius(10));
        _stopWatching.Padding = new Thickness(8, 5, 8, 5);
        _stopWatching.Margin = new Thickness(0);
        _stopWatching.Background = Brushes.Transparent;
        _stopWatching.Foreground = Brushes.White;
        var pair = new StackPanel { Orientation = Orientation.Horizontal };
        pair.Children.Add(_watching);
        pair.Children.Add(_stopWatching);
        _watchingPill = new Border
        {
            Child = pair, CornerRadius = new CornerRadius(10), Background = new SolidColorBrush(Color.FromArgb(0x59, 0, 0, 0)),
            Margin = side ? new Thickness(20, 12, 0, 0) : new Thickness(12, 0, 0, 0),
            HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center,
        };
        Nav.Children.Add(_watchingPill);
        ShowWatching();
        ArrangeMenu();
        if (wasFocused != null && _tabs.TryGetValue(wasFocused, out var again)) Tv.FocusLater(again);
    }

    /// <summary>A tab, or a line of the side menu, was chosen.</summary>
    private void Choose(NavItem item)
    {
        if (!Side) { _vm.Selected = item; return; }
        Page?.CloseCategories(); // choosing from the menu leaves the category list behind
        var moving = item != _vm.Selected;
        CloseMenu(restore: !moving);
        if (moving) _vm.Selected = item;
    }

    // ---- The Alternative UI's menu -----------------------------------------------------------------------------

    /// <summary>What is on screen of the tabs or the side menu, for the look and for whether the menu is out.</summary>
    private void ArrangeMenu()
    {
        var side = Side;
        var open = side && _menuOpen;
        Nav.Visibility = (side ? open : _navShown) ? Visibility.Visible : side ? Visibility.Collapsed : Visibility.Hidden;
        NavShade.Visibility = MenuScrim.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
        MenuHandle.Visibility = side && !open && _vm.Selected?.Key != "settings" ? Visibility.Visible : Visibility.Collapsed;
        CornerClock.Visibility = side && !open && _navShown && CornerClock.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>Slides the side menu out, the highlight on the page being shown. Not over Settings, which has the whole screen.</summary>
    public void OpenMenu()
    {
        if (!Side || _menuOpen || _vm.Selected is not { } at || at.Key == "settings" || _vm.Mode == PlayerMode.Full) return;
        _beforeMenu = Keyboard.FocusedElement;
        _menuOpen = true;
        ArrangeMenu();
        Controls.Motion.Arrive(Nav);
        Controls.Motion.Arrive(NavShade);
        if (_tabs.TryGetValue(at.Key, out var tab)) Tv.FocusLater(tab);
    }

    /// <summary>Puts the side menu away; <paramref name="restore"/> returns the highlight to where it was.</summary>
    private void CloseMenu(bool restore = true)
    {
        if (!_menuOpen) return;
        _menuOpen = false;
        ArrangeMenu();
        if (!restore) return;
        if (_beforeMenu is UIElement { IsVisible: true, Focusable: true } before && before != this) before.Focus();
        else Page?.FocusDefault();
    }

    /// <summary>Left past the edge of a screen: the side menu, where there is one.</summary>
    public void LeftOfPage() => OpenMenu();

    /// <summary>Up from the top of a screen: to the tabs. The side menu is not up there.</summary>
    public void AbovePage() { if (!Side) GoToNav(); }

    /// <summary>Live TV, a film or an episode: the things that carry on behind the pages.</summary>
    private PlaybackKind? CarryingOn => _vm.Player.Playback.Current?.Kind is { } k && k is PlaybackKind.Live or PlaybackKind.Movie or PlaybackKind.Episode ? k : null;

    /// <summary>The way back to what is still playing, beside the clock. Live TV is on the guide anyway, so not there; a film or an episode is, to stop it.</summary>
    private void ShowWatching()
    {
        if (_watching == null || _stopWatching == null) return;
        var kind = CarryingOn;
        var show = kind != null && (kind != PlaybackKind.Live || _vm.Selected?.Key != "live");
        _watchingPill!.Visibility = _watching.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        _watchingText!.Text = kind switch { PlaybackKind.Movie => "MOVIE", PlaybackKind.Episode => "SERIES", _ => "LIVE" };
        _watchingDot!.Visibility = kind == PlaybackKind.Live ? Visibility.Visible : Visibility.Collapsed;
        _watching.ToolTip = kind == PlaybackKind.Live ? "Back to live TV" : "Back to what is playing";
        _stopWatching.Visibility = show && kind != PlaybackKind.Live ? Visibility.Visible : Visibility.Collapsed;
    }

    private void StopWatching()
    {
        _vm.Player.Playback.Stop();
        FocusNav(); // the button has gone; the highlight must not go with it
    }

    /// <summary>The logo: the guide's category list, going to the guide first when another page is open.</summary>
    internal void OpenCategories()
    {
        CloseMenu(restore: false); // the logo is in the side menu too
        if (_vm.Selected?.Key != "live") _vm.Navigate("live");
        Dispatcher.BeginInvoke(() => (Page as Views.LiveTvView)?.ShowCategories(), System.Windows.Threading.DispatcherPriority.Loaded);
    }

    /// <summary>LIVE, MOVIE or SERIES: back to what is playing, or to the guide when nothing is.</summary>
    private void BackToPlaying()
    {
        if (CarryingOn != null) _vm.ShowFull(); else _vm.Navigate("live");
    }

    private void SetClock()
    {
        var text = _vm.ShowClock ? _vm.Clock : "";
        _navClock.Text = CornerClock.Text = text;
        _navClock.Visibility = text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        ArrangeMenu();
    }

    /// <summary>To the menu: the tabs take the highlight, or the side menu slides out.</summary>
    private void FocusNav()
    {
        if (Side && !_menuOpen) OpenMenu();
        else if (_vm.Selected != null && _tabs.TryGetValue(_vm.Selected.Key, out var tab)) tab.Focus();
    }

    /// <summary>The page for a view model, made the first time it is asked for and kept.</summary>
    private FrameworkElement ViewFor(object model)
    {
        if (_views.TryGetValue(model, out var view)) return view;
        view = model switch
        {
            LiveTvViewModel => new LiveTvView(),
            VodViewModel => new VodView(),
            HomeViewModel => new HomeView(),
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
        return view;
    }

    /// <summary>
    /// Once Tellie is up and idle, makes Movies and Series and lays them out unseen, so the first switch to them is as quick as any
    /// other. One page at a time: each waits for the last to be done with. They are reloaded with the rest when a playlist updates.
    /// </summary>
    private bool _preloaded;
    private void PreloadPages()
    {
        var waiting = new Queue<NavItem>(_vm.Pages.Where(p => p.Key is "movies" or "series"));
        void Next()
        {
            if (!waiting.TryDequeue(out var page)) return;
            page.Instance ??= page.Create();
            var view = ViewFor(page.Instance);
            if (!_pages.Children.Contains(view))
            {
                view.Visibility = Visibility.Hidden; // hidden, unlike collapsed, is measured and filled
                _pages.Children.Add(view);
            }
            Dispatcher.BeginInvoke(Next, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        }
        Dispatcher.BeginInvoke(Next, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
    }

    private void ShowPage()
    {
        var model = _vm.CurrentPage;
        if (model == null) return;
        var view = ViewFor(model);
        ShowNav(true);
        if (PageHost.Content != _pages) PageHost.Content = _pages;
        var revisit = _pages.Children.Contains(view);
        if (!revisit) _pages.Children.Add(view);
        // The page being left is told so, as taking it out of the window used to: its Unloaded code lets go of what its Loaded code took.
        if (_pageView != view) CloseMenu(restore: false);
        if (_pageView != null && _pageView != view) _pageView.RaiseEvent(new RoutedEventArgs(FrameworkElement.UnloadedEvent, _pageView));
        foreach (FrameworkElement other in _pages.Children) if (other != view) other.Visibility = Visibility.Collapsed;
        _pageView = view;
        // With something playing, the page only fades: the picture is a window of its own behind this one, and followed the slide in jumps.
        Motion.SetFromY(view, _vm.Player.Playback.Current == null ? 12 : 0);
        view.Visibility = Visibility.Visible;
        // Coming back to a page that stayed in the window: its Loaded code (re-reading what was watched, the sort order...) is run again.
        if (revisit)
        {
            // A preloaded page is already loaded: let go first, so that nothing is taken twice.
            view.RaiseEvent(new RoutedEventArgs(FrameworkElement.UnloadedEvent, view));
            view.RaiseEvent(new RoutedEventArgs(FrameworkElement.LoadedEvent, view));
        }
        SetClock();
        ShowWatching();
        foreach (var (key, tab) in _tabs) Tv.SetSelected(tab, key == _vm.Selected?.Key);
        // Keep the focus on the tabs while the user is moving along them.
        if (Side ? !_menuOpen : !Nav.IsKeyboardFocusWithin) Dispatcher.BeginInvoke(() => Page?.FocusDefault(), System.Windows.Threading.DispatcherPriority.Loaded);
        if (!_preloaded) { _preloaded = true; PreloadPages(); }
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
        if (e.PropertyName == nameof(PlayerViewModel.IsFullscreen)) FadeFullscreen();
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
        if (full) CloseMenu(restore: false);
        // Not behind the full-screen curtain, which is already a fade.
        if (Services.VideoStage.Current is { } stage) stage.FadeInPlayer = full && _curtain == null;
        PlayerHost.Visibility = full ? Visibility.Visible : Visibility.Collapsed;
        Pages.Visibility = full ? Visibility.Hidden : Visibility.Visible;
        CaptionButtons.Visibility = _fullscreen ? Visibility.Collapsed : Visibility.Visible;
        if (full) ClosePopOut();
        if (full) PlayerHost.Activate();
        else
        {
            PlayerHost.Deactivate();
            if (_vm.Player.IsFullscreen) _vm.Player.ToggleFullscreenCommand.Execute(null);
            Dispatcher.BeginInvoke(() => Page?.FocusDefault(), System.Windows.Threading.DispatcherPriority.Loaded);
        }
    }

    private int _switch;

    private Controls.ScreenCurtain? _curtain;

    /// <summary>Into and out of full screen behind a quick fade to black: the window and the picture behind it move in
    /// steps, and in plain sight each step shows. The black covers the whole screen, because part way through the
    /// window is small and whatever is behind it would flash up.</summary>
    private async void FadeFullscreen()
    {
        if (_poppingOut) { _switch++; ApplyFullscreen(); return; } // at once: the window is about to be minimised
        if (!IsVisible || WindowState == WindowState.Minimized) { ApplyFullscreen(); return; } // nothing to see
        var mine = ++_switch; // asked again part way: the later request takes over
        var curtain = _curtain ??= new Controls.ScreenCurtain(this);
        curtain.FadeTo(1, 120);
        await Task.Delay(130);
        if (mine != _switch) return;
        WindowAnimations(false);
        ApplyFullscreen();
        await Task.Delay(150); // the window, the layout and the picture behind them settle
        WindowAnimations(true);
        if (mine != _switch) return;
        curtain.FadeTo(0, Controls.Motion.Standard);
        await Task.Delay(Controls.Motion.Standard + 10);
        if (mine != _switch) return;
        curtain.Close();
        _curtain = null;
    }

    // Windows' own grow and shrink would play underneath the fade.
    private void WindowAnimations(bool on)
    {
        var off = on ? 0 : 1;
        DwmSetWindowAttribute(new System.Windows.Interop.WindowInteropHelper(this).Handle, 3, ref off, sizeof(int)); // DWMWA_TRANSITIONS_FORCEDISABLED
    }

    [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);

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
            SetTitleBar(false);
            WindowState = WindowState.Maximized;
            CoverScreen();
            _vm.ShowFull();
        }
        else
        {
            WindowState = WindowState.Normal;
            ResizeMode = ResizeMode.CanResize;
            SetTitleBar(true);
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

    internal void SetTitleBar(bool on)
    {
        if (!on) _chrome = System.Windows.Shell.WindowChrome.GetWindowChrome(this);
        System.Windows.Shell.WindowChrome.SetWindowChrome(this, on ? _chrome : null);
        // Changing the title bar paints the window's own background white, which shows as a white box over the video.
        SeeThrough();
        Dispatcher.BeginInvoke(SeeThrough, System.Windows.Threading.DispatcherPriority.ContextIdle);
    }

    private void SeeThrough()
    {
        if (PresentationSource.FromVisual(this) is System.Windows.Interop.HwndSource { CompositionTarget: { } target })
            target.BackgroundColor = Colors.Transparent;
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
        // The buttons reach the top of the window, and Close its right edge too, so the mouse thrown into the corner is on
        // Close. The padding is kept clear of the highlight, which leaves it and the signs where they look right.
        Button Make(string icon, string tip, Action click, double right = 0)
        {
            var path = Tv.Icon(icon, 11);
            var b = new Button { Content = path, ToolTip = tip, Width = 34 + right, Height = 32, Focusable = false, Padding = new Thickness(0, 10, right, 0) };
            b.SetResourceReference(StyleProperty, "TvCaption");
            b.Click += (_, _) => click();
            CaptionButtons.Children.Add(b);
            return b;
        }
        Make(Icons.Minimise, "Minimise", () => WindowState = WindowState.Minimized);
        Make(Icons.Maximise, "Maximise", () => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized);
        Make(Icons.Close, "Close", Close, right: 4);
        CaptionButtons.MouseEnter += (_, _) => CaptionButtons.Opacity = 1;
        CaptionButtons.MouseLeave += (_, _) => CaptionButtons.Opacity = 0.35;
    }

    // ---- The pop-out window ------------------------------------------------------------------------------------

    private PopOutWindow? _popOut;
    private bool _popOutClosing, _poppingOut;

    /// <summary>Moves the picture into its own small window, leaving the app browsing, minimised unless that is turned off.</summary>
    public void PopOut()
    {
        if (!_vm.Player.HasContent) return;
        _poppingOut = _settings.Current.MinimiseOnPopOut;
        if (_vm.Player.IsFullscreen) _vm.Player.ToggleFullscreenCommand.Execute(null);
        _poppingOut = false;
        _vm.Dock();
        if (_popOut != null) { MinimiseForPopOut(); _popOut.Activate(); return; }
        _popOutClosing = false;
        _popOut = new PopOutWindow(_vm.Player);
        _popOut.ReturnRequested += () =>
        {
            if (WindowState == WindowState.Minimized) SystemCommands.RestoreWindow(this); // maximised stays maximised
            _vm.ShowFull();
            Activate();
        };
        _popOut.Closed += (_, _) =>
        {
            _popOut = null;
            if (!_popOutClosing) _vm.Player.StopCommand.Execute(null); // the user closed it: stop, rather than play unseen
        };
        _popOut.Show();
        MinimiseForPopOut();
    }

    private void MinimiseForPopOut()
    {
        if (_settings.Current.MinimiseOnPopOut) WindowState = WindowState.Minimized;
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
        // The key that ends the opening does nothing else. Alt+F4 still closes.
        if (_opening is { Ending: false } opening && !mods.HasFlag(ModifierKeys.Alt)) { opening.End(); e.Handled = true; return; }
        // Locked: the number pad has the keys, and nothing behind it hears them.
        if (_vm.Lock.Locked) { if (_lock.HandleKey(key)) e.Handled = true; return; }
        if (TvMenu.IsOpen) { if (TvMenu.HandleKey(key)) e.Handled = true; return; }
        if (mods.HasFlag(ModifierKeys.Alt)) return;

        // Typing in a text box must never be taken as a player shortcut.
        if (Keyboard.FocusedElement is TextBox or PasswordBox)
        {
            var box = (UIElement)Keyboard.FocusedElement;
            if (key == Key.Down) { box.MoveFocus(new TraversalRequest(FocusNavigationDirection.Down)); e.Handled = true; }
            else if (key == Key.Up) { if (!box.MoveFocus(new TraversalRequest(FocusNavigationDirection.Up))) AbovePage(); e.Handled = true; }
            else if (key == Key.Escape) { if (Page?.HandleBack() != true) FocusNav(); e.Handled = true; }
            return;
        }

        if (key is Key.Escape or Key.Back or Key.BrowserBack && HeldBack(e.IsRepeat)) { e.Handled = true; return; }
        // A held Back must not swap channels over and over.
        if (e.IsRepeat && _vm.Mode == PlayerMode.Full && _settings.Current.BackGoesToLastChannel && key is Key.Back or Key.BrowserBack) { e.Handled = true; return; }

        if (_vm.Mode == PlayerMode.Full) { if (PlayerHost.HandleKey(key, mods)) e.Handled = true; return; }

        if (key == Key.F11) { _vm.ShowFull(); _vm.Player.ToggleFullscreenCommand.Execute(null); e.Handled = true; return; }

        if (_menuOpen)
        {
            if (key == Key.Right) { CloseMenu(); e.Handled = true; }
            else if (key is Key.Left or Key.Tab) e.Handled = true;
            else if (key is Key.Up or Key.Down) { StepMenu(key == Key.Down ? 1 : -1); e.Handled = true; }
            else if (key is Key.Escape or Key.Back or Key.BrowserBack)
            {
                // From another page Back goes home to live TV; on live TV it puts the menu away.
                if (_vm.Selected?.Key == "live") CloseMenu();
                else { Page?.CloseCategories(); CloseMenu(restore: false); _vm.Navigate("live"); }
                e.Handled = true;
            }
            else if (IsPlayerKey(key, mods) && _vm.Player.HandleKey(KeyMap.ToUi(key), KeyMap.ToUi(mods))) e.Handled = true;
            return;
        }

        if (!Side && Nav.IsKeyboardFocusWithin)
        {
            // Into the page: down from the top tabs.
            if (key == Key.Down) { Page?.FocusDefault(); e.Handled = true; }
            else if (key == Key.Up) e.Handled = true;
            else if (key is Key.Escape or Key.Back && _vm.Selected?.Key != "live") { _vm.Navigate("live"); e.Handled = true; }
            else if (IsPlayerKey(key, mods) && _vm.Player.HandleKey(KeyMap.ToUi(key), KeyMap.ToUi(mods))) e.Handled = true;
            return;
        }

        if (Page?.HandleKey(key, mods) == true) { e.Handled = true; return; }
        if (IsPlayerKey(key, mods) && _vm.Player.HandleKey(KeyMap.ToUi(key), KeyMap.ToUi(mods))) { e.Handled = true; return; }
        if (key is Key.Escape or Key.Back or Key.BrowserBack)
        {
            if (Page?.HandleBack() != true) FocusNav();
            e.Handled = true;
            return;
        }
        // Left with nothing further left on the screen: the side menu. (The tabs along the top are reached by Up.)
        if (Side && key == Key.Left && mods == ModifierKeys.None && Keyboard.FocusedElement is UIElement at and not GuideGrid
            && at.PredictFocus(FocusNavigationDirection.Left) == null && _vm.Selected?.Key != "settings")
        {
            OpenMenu();
            e.Handled = true;
        }
    }

    /// <summary>Up and Down along the side menu, stopping at its ends.</summary>
    private void StepMenu(int by)
    {
        var lines = _tabs.Values.Concat(new[] { _watching, _stopWatching }.OfType<Button>().Where(b => b.IsVisible)).ToList();
        var at = lines.FindIndex(b => b.IsKeyboardFocused);
        if (at >= 0) lines[Math.Clamp(at + by, 0, lines.Count - 1)].Focus();
    }

    private bool _heldBack;

    /// <summary>Back held in the guide opens what is playing full screen; the rest of that hold is then ignored.</summary>
    private bool HeldBack(bool repeat)
    {
        if (!repeat) return _heldBack = false;
        if (_heldBack) return true;
        if (!_settings.Current.HoldBackFullScreen || _vm.Mode == PlayerMode.Full || _vm.Selected?.Key != "live"
            || _vm.Player.Playback.Current is not { Kind: Services.PlaybackKind.Live }) return false;
        _vm.ShowFull();
        return _heldBack = true;
    }

    /// <summary>Keys the player answers to from any screen. Arrows stay with the screen.</summary>
    private bool IsPlayerKey(Key key, ModifierKeys mods) =>
        key is >= Key.D0 and <= Key.D9 or >= Key.NumPad0 and <= Key.NumPad9
            or Key.MediaPlayPause or Key.M
        || key == Key.Enter && _vm.Player.HasDigits
        || key == Key.F && mods == ModifierKeys.None && _vm.Player.HasContent
        || key is Key.R or Key.S && mods == ModifierKeys.Control;

    /// <summary>A panel that covers the screen (the category rail) hides the tabs while it is open.</summary>
    public void ShowNav(bool show)
    {
        _navShown = show;
        ArrangeMenu();
    }

    /// <summary>Raises the focus to the tabs (Up from the top of a screen).</summary>
    public void GoToNav() => FocusNav();

    private void Window_Closing(object? sender, CancelEventArgs e)
    {
        if (ReallyClose) return;
        if (ConfirmClose != null && !ConfirmClose()) e.Cancel = true;
    }
}
