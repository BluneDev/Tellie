using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Microsoft.Extensions.DependencyInjection;
using Tellie.App.Controls;
using Tellie.App.Infrastructure;
using Tellie.App.Services;
using Tellie.App.ViewModels;
using Tellie.Core.Settings;
using Tellie.Playback;

namespace Tellie.App.Linux;

/// <summary>The window: tabs, pages, the player and the notice line, as <c>ShellWindow</c> on Windows.</summary>
public partial class MainWindow : Window
{
    private readonly ShellViewModel _vm;
    private readonly PlayerService _engine;
    private readonly IServiceProvider _services;
    private readonly SettingsStore _settings;
    private readonly Dictionary<string, Button> _tabs = new();
    private readonly Dictionary<object, Control> _views = new();
    private readonly Image _logo = new() { Height = 24, Width = 24, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
    private readonly TextBlock _navClock = Tv.Text("", 12);
    private Button? _home, _watching, _stopWatching;
    private Border? _watchingPill; // the dark pill the two sit in, like the one on the Live picture
    private TextBlock? _watchingText;
    private Ellipse? _watchingDot;
    private VideoImage? _video;
    private string _videoMessage = "";
    private PlayerScreen? _player;
    private PopOutWindow? _popOut;
    private bool _popOutClosing;
    private Control? _page;
    private double _scale = 1;

    // The Alternative UI's menu: out of sight, and slid out over the page when asked for.
    private const double SideMenu = 190;
    private bool _menuOpen, _navShown = true;
    private IInputElement? _beforeMenu;

    private bool Side => _settings.Current.ModernLayout;

    public MainWindow() : this(null!, null!, null!) { }

    public MainWindow(ShellViewModel vm, PlayerService engine, IServiceProvider services)
    {
        InitializeComponent();
        _vm = vm; _engine = engine; _services = services;
        _settings = services?.GetService<SettingsStore>()!;
        Overlay.Attach(OverlayHost);
        if (vm == null) return;
        _lock = new LockCover(vm.Lock, Close);
        LockHost.Children.Add(_lock);
        vm.Lock.Changed += ShowLock;
        DataContext = vm;
        AppLogo.Follow(_logo);
        BuildNav();
        MenuScrim.Click += (_, _) => CloseMenu();
        MenuHandle.Click += (_, _) => OpenMenu();
        MenuHandle.PointerEntered += (_, _) => OpenMenu();
        Nav.PointerExited += (_, _) => { if (Side) CloseMenu(); };
        BuildCaptionButtons();
        InstallFrame();
        vm.PropertyChanged += OnVmChanged;
        vm.Player.PropertyChanged += OnPlayerChanged;
        DragScroll.Install(this);
        vm.Player.FullscreenChanged += on => { WindowState = on ? WindowState.FullScreen : WindowState.Normal; CaptionButtons.IsVisible = !on; };
        services.GetRequiredService<PlaybackService>().NowPlayingChanged += _ => Ui.Post(ShowWatching);
        _settings.Changed += _ => Ui.Post(() => { BuildNav(); Rescale(); ShowPage(); });
        SizeChanged += (_, _) => Rescale();
        AttachVideo();
        AddHandler(KeyDownEvent, OnPreviewKey, RoutingStrategies.Tunnel);
        AddHandler(KeyDownEvent, OnLeftOverKey, RoutingStrategies.Bubble);
        AddHandler(KeyUpEvent, (_, e) => { if (e.Key is Key.Escape or Key.Back or Key.BrowserBack) _backDown = _heldBack = false; }, RoutingStrategies.Tunnel);
        Deactivated += (_, _) => _backDown = _heldBack = false;
        Rescale(); ShowPage(); ShowToast(); ApplyMode();
        Opened += (_, _) =>
        {
            _vm.Selected ??= _vm.Pages.FirstOrDefault(p => p.Key == _vm.StartPage) ?? _vm.Pages.FirstOrDefault();
            Rescale();
            FocusPage();
            ShowLock();
        };
    }

    private OpeningAnimation? _opening;
    public OpeningAnimation? Opening => _opening;

    /// <summary>
    /// The animation from Settings, over everything but the window's buttons; a click ends it. Nothing playing is heard until it
    /// has finished.
    /// </summary>
    public void PlayOpening(OpeningStyle style)
    {
        if (_opening != null) { _opening.Silence(); Root.Children.Remove(_opening); }
        var settings = _settings.Current;
        var opening = _opening = new OpeningAnimation(style,
            settings.OpeningSoundOn && settings.Volume > 0 ? OpeningAnimation.Chime(_engine, settings.OpeningTune) : null, settings.LogoTheme);
        _engine.Held = true;
        opening.Finished += () =>
        {
            Root.Children.Remove(opening);
            if (_opening != opening) return; // another has taken its place
            _opening = null;
            _engine.Held = false;
        };
        Root.Children.Insert(Root.Children.IndexOf(CaptionButtons), opening);
    }

    public bool VideoAvailable => _video != null;
    public string VideoMessage => _videoMessage;
    public ITvPage? CurrentPage => _page as ITvPage;

    private void Rescale()
    {
        var size = ClientSize;
        if (size.Width < 1 || size.Height < 1) return;
        // Interface size is the same scaling with the canvas made smaller.
        _scale = Math.Min(size.Width / 960, size.Height / 540) * _settings.Current.InterfaceScale;
        Stage.LayoutTransform = new ScaleTransform(_scale, _scale);
        if (_page is LayoutTransformControl old) old.LayoutTransform = new ScaleTransform(1 / _scale, 1 / _scale);
    }

    // ---- Navigation -----------------------------------------------------------------------------------------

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
        if (_home == null)
        {
            _home = Tv.Button("tab", _logo, OpenCategories);
            _home.Focusable = false; // keys reach the categories another way
            _home.Padding = new Thickness(3);
            _home.HorizontalContentAlignment = HorizontalAlignment.Center;
            ToolTip.SetTip(_home, "Categories");
        }
        _home.Margin = side ? new Thickness(20, 16, 0, 18) : new Thickness(0, 0, 25, 0);
        _home.HorizontalAlignment = HorizontalAlignment.Left;
        _home.VerticalAlignment = VerticalAlignment.Center;
        var wasFocused = _tabs.FirstOrDefault(t => t.Value.IsFocused).Key;
        Nav.Children.Clear();
        _tabs.Clear();
        Nav.Children.Add(_home);
        // The side menu has Search at its head, where it is quickest to reach.
        foreach (var item in side ? _vm.Pages.OrderBy(p => p.Key == "search" ? 0 : 1) : _vm.Pages.AsEnumerable())
        {
            if (!s.TabShown(item.Key) || item.Key == "recordings" && !s.RecordingOn || item.Key == "sports" && !s.SportsTab || item.Key == "settings" && s.SettingsInCategoryList) continue;
            var icon = Tv.Icon(item.Icon, side ? 16 : 14);
            var label = Tv.Text(item.Title, side ? 13 : 12, FontWeight.Medium).With(margin: new Thickness(side ? 12 : 7, 0, 0, 0), v: VerticalAlignment.Center);
            // Along the top, Search is just the magnifying glass.
            Control content = item.Key == "search" && !side ? icon : Tv.Row(icon, label);
            var tab = Tv.Button("tab", content, () => Choose(item));
            tab.Classes.Add("nav");
            tab.Tag = item;
            tab.Classes.Set("selected", _vm.Selected == item);
            if (side) { tab.Padding = new Thickness(13, 9); tab.Margin = new Thickness(10, 0, 10, 3); tab.CornerRadius = new CornerRadius(10); tab.HorizontalAlignment = HorizontalAlignment.Stretch; tab.HorizontalContentAlignment = HorizontalAlignment.Left; }
            if (item.Key == "search") ToolTip.SetTip(tab, item.Title);
            _tabs[item.Key] = tab;
            Nav.Children.Add(tab);
        }
        // The guide keeps the time next to the tabs, or under them in the side menu.
        _navClock.Margin = side ? new Thickness(23, 16, 0, 0) : new Thickness(14, 0, 0, 0);
        _navClock.VerticalAlignment = VerticalAlignment.Center;
        _navClock.HorizontalAlignment = HorizontalAlignment.Left;
        Nav.Children.Add(_navClock);
        SetClock();
        _watchingDot = new Ellipse { Width = 8, Height = 8, Fill = new SolidColorBrush(Color.FromRgb(0xE5, 0x39, 0x35)), Margin = new Thickness(0, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center };
        _watchingText = Tv.Text("LIVE", 11, FontWeight.Bold);
        _watching = Tv.Button("tab", Tv.Row(_watchingDot, _watchingText), BackToPlaying);
        _watching.CornerRadius = new CornerRadius(10);
        _watching.Padding = new Thickness(10, 5, 8, 5);
        _watching.Margin = new Thickness(0);
        _watching.Background = Brushes.Transparent;
        _watching.Foreground = _watchingText.Foreground = Brushes.White;
        var stopIcon = Tv.Icon(Icons.Stop, 10);
        stopIcon.Opacity = 0.75;
        _stopWatching = Tv.Button("tab", stopIcon, StopWatching);
        ToolTip.SetTip(_stopWatching, "Stop");
        _stopWatching.CornerRadius = new CornerRadius(10);
        _stopWatching.Padding = new Thickness(8, 5);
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
        CurrentPage?.CloseCategories(); // choosing from the menu leaves the category list behind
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
        Nav.IsVisible = side ? open : _navShown;
        NavShade.IsVisible = MenuScrim.IsVisible = open;
        MenuHandle.IsVisible = side && !open && _vm.Selected?.Key != "settings";
        CornerClock.IsVisible = side && !open && _navShown && _navClock.Text is { Length: > 0 };
    }

    /// <summary>Slides the side menu out, the highlight on the page being shown. Not over Settings, which has the whole screen.</summary>
    public void OpenMenu()
    {
        if (!Side || _menuOpen || _vm.Selected is not { } at || at.Key == "settings" || _vm.Mode == PlayerMode.Full) return;
        _beforeMenu = FocusManager?.GetFocusedElement();
        _menuOpen = true;
        ArrangeMenu();
        Motion.Arrive(Nav);
        Motion.Arrive(NavShade);
        if (_tabs.TryGetValue(at.Key, out var tab)) Tv.FocusLater(tab);
    }

    /// <summary>Puts the side menu away; <paramref name="restore"/> returns the highlight to where it was.</summary>
    private void CloseMenu(bool restore = true)
    {
        if (!_menuOpen) return;
        _menuOpen = false;
        ArrangeMenu();
        if (!restore) return;
        if (_beforeMenu is Control { IsEffectivelyVisible: true, Focusable: true } before && before != this) before.Focus(NavigationMethod.Directional);
        else FocusPage();
    }

    /// <summary>Left past the edge of a screen: the side menu, where there is one.</summary>
    public void LeftOfPage() => OpenMenu();

    /// <summary>Up from the top of a screen: to the tabs. The side menu is not up there.</summary>
    public void AbovePage() { if (!Side) GoToNav(); }

    /// <summary>Live TV, a film or an episode: the things that carry on behind the pages.</summary>
    private PlaybackKind? CarryingOn => _services.GetRequiredService<PlaybackService>().Current?.Kind is { } k && k is PlaybackKind.Live or PlaybackKind.Movie or PlaybackKind.Episode ? k : null;

    /// <summary>The way back to what is still playing, beside the clock. Live TV is on the guide anyway, so not there; a film or an episode is, to stop it.</summary>
    private void ShowWatching()
    {
        if (_watching == null || _stopWatching == null) return;
        var kind = CarryingOn;
        var show = kind != null && (kind != PlaybackKind.Live || _vm.Selected?.Key != "live");
        _watchingPill!.IsVisible = _watching.IsVisible = show;
        _watchingText!.Text = kind switch { PlaybackKind.Movie => "MOVIE", PlaybackKind.Episode => "SERIES", _ => "LIVE" };
        _watchingDot!.IsVisible = kind == PlaybackKind.Live;
        ToolTip.SetTip(_watching, kind == PlaybackKind.Live ? "Back to live TV" : "Back to what is playing");
        _stopWatching.IsVisible = show && kind != PlaybackKind.Live;
    }

    private void StopWatching()
    {
        _services.GetRequiredService<PlaybackService>().Stop();
        ShowWatching();
        GoToNav(); // the button has gone; the highlight must not go with it
    }

    /// <summary>The stop button beside MOVIE or SERIES (tests press it).</summary>
    internal Button? StopButton => _stopWatching;

    /// <summary>The logo: the guide's category list, going to the guide first when another page is open.</summary>
    public void OpenCategories()
    {
        CloseMenu(restore: false); // the logo is in the side menu too
        if (_vm.Selected?.Key != "live") _vm.Navigate("live");
        Avalonia.Threading.Dispatcher.UIThread.Post(() => (CurrentPage as LiveScreen)?.ShowCategories(), Avalonia.Threading.DispatcherPriority.Background);
    }

    private void BackToPlaying() { if (CarryingOn != null) _vm.ShowFull(); else _vm.Navigate("live"); }

    private void SetClock()
    {
        var text = _vm.ShowClock ? _vm.Clock : "";
        _navClock.Text = CornerClock.Text = text;
        _navClock.IsVisible = text.Length > 0;
        ArrangeMenu();
    }

    /// <summary>To the menu: the tabs take the highlight, or the side menu slides out.</summary>
    public void GoToNav()
    {
        if (Side && !_menuOpen) OpenMenu();
        else if (_vm.Selected != null && _tabs.TryGetValue(_vm.Selected.Key, out var tab)) tab.Focus(NavigationMethod.Directional);
    }

    /// <summary>A panel that covers the screen (the category list) hides the tabs while it is open.</summary>
    public void ShowNav(bool show)
    {
        _navShown = show;
        ArrangeMenu();
    }

    // ---- Pages ------------------------------------------------------------------------------------------------

    /// <summary>The screen for a page, made once and kept. Screens not yet on the scaled canvas are shown at their own size inside it.</summary>
    private Control? ViewFor(object model)
    {
        if (_views.TryGetValue(model, out var view)) return view;
        Control? made = model switch
        {
            LiveTvViewModel live => new LiveScreen(live, _services),
            SettingsViewModel settings => new SettingsScreen(settings, _services),
            VodViewModel vod => new VodScreen(vod, _services),
            HomeViewModel home => new HomeScreen(home),
            SearchViewModel search => new SearchScreen(search),
            RecordingsViewModel rec => new RecordingsScreen(rec, _services),
            SportsViewModel sports => new SportsScreen(sports, _engine),
            _ => null,
        };
        if (made == null) return null;
        if (made is not ITvPage)
            made = new LayoutTransformControl { LayoutTransform = new ScaleTransform(1 / _scale, 1 / _scale), Child = new Border { Child = made, Padding = new Thickness(0, 80, 0, 0) } };
        return _views[model] = made;
    }

    private void ShowPage()
    {
        if (_vm.CurrentPage is not { } model) return;
        var next = ViewFor(model);
        if (next != _page) CloseMenu(restore: false);
        _page = next;
        ShowNav(model is not SettingsViewModel); // Settings has the whole screen, as on Windows
        PageHost.Content = _page;
        SetClock();
        ShowWatching();
        foreach (var (key, tab) in _tabs) tab.Classes.Set("selected", key == _vm.Selected?.Key);
        // Keep the focus on the tabs while the user is moving along them.
        if (Side ? !_menuOpen : !Tv.HasFocusWithin(Nav)) FocusPage();
    }

    private void FocusPage() => Avalonia.Threading.Dispatcher.UIThread.Post(() =>
    {
        if (_vm.Lock.Locked) _lock.FocusPad(); else CurrentPage?.FocusDefault();
    }, Avalonia.Threading.DispatcherPriority.Background);

    private readonly LockCover _lock = null!;

    /// <summary>Puts the lock screen over everything, or takes it away.</summary>
    private void ShowLock()
    {
        var locked = _vm.Lock.Locked;
        if (locked) { Overlay.CloseAll(); ClosePopOut(); CloseMenu(restore: false); }
        LockHost.IsVisible = locked;
        Pages.IsEnabled = PlayerStage.IsEnabled = !locked;
        if (locked) _lock.FocusPad(); else FocusPage();
    }

    // ---- View model -------------------------------------------------------------------------------------------

    private void OnVmChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(ShellViewModel.CurrentPage) or nameof(ShellViewModel.Selected): ShowPage(); break;
            case nameof(ShellViewModel.Mode): ApplyMode(); break;
            case nameof(ShellViewModel.Clock) or nameof(ShellViewModel.ShowClock): SetClock(); break;
            case nameof(ShellViewModel.Toast) or nameof(ShellViewModel.ToastIsError): ShowToast(); break;
        }
    }

    private void OnPlayerChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(PlayerViewModel.HasContent) && !_vm.Player.HasContent) Ui.Post(ClosePopOut);
        if (e.PropertyName == nameof(PlayerViewModel.Message)) Ui.Post(ShowToast);
    }

    /// <summary>The notice line. While not full screen it also shows the player's own messages (channel numbers).</summary>
    private void ShowToast()
    {
        var text = _vm.Toast;
        if (string.IsNullOrEmpty(text) && _vm.Mode != PlayerMode.Full && _vm.Player.Message.StartsWith("Channel ", StringComparison.Ordinal)) text = _vm.Player.Message;
        ToastText.Text = text;
        ToastBox.IsVisible = !string.IsNullOrEmpty(text);
    }

    private void ApplyMode()
    {
        var full = _vm.Mode == PlayerMode.Full;
        if (full) CloseMenu(restore: false);
        PlayerStage.IsVisible = full;
        Pages.IsVisible = !full;
        if (full)
        {
            ClosePopOut();
            if (_player == null)
            {
                _player = new PlayerScreen(_vm.Player, _services) { PopOutRequested = PopOut };
                PlayerHost.Content = _player;
            }
            _player.Activate();
        }
        else
        {
            _player?.Deactivate();
            if (_vm.Player.IsFullscreen) _vm.Player.ToggleFullscreenCommand.Execute(null);
            FocusPage();
        }
        ShowToast();
    }

    /// <summary>The player, once it has been opened (tests look at it).</summary>
    internal PlayerScreen? Player => _player;

    // ---- The pop-out window ------------------------------------------------------------------------------------

    /// <summary>Moves the picture into its own small window, leaving the app browsing, minimised unless that is turned off.</summary>
    public void PopOut()
    {
        if (!_vm.Player.HasContent) return;
        if (_vm.Player.IsFullscreen) _vm.Player.ToggleFullscreenCommand.Execute(null);
        _vm.Dock();
        if (_popOut != null) { MinimiseForPopOut(); _popOut.Activate(); return; }
        _popOutClosing = false;
        _popOut = new PopOutWindow(_vm.Player, _engine, _settings);
        _popOut.ReturnRequested += () => { BringBack(); _vm.ShowFull(); };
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

    private void AttachVideo()
    {
        var error = _engine.Initialise();
        if (error != null) { _videoMessage = "Playback is not available: " + error; return; }
        _video = new VideoImage(_engine) { Focusable = false };
        VideoSnapshot.Take = _video.Snapshot;
        VideoHost.Children.Add(_video);
    }

    // ---- Closing and coming back ------------------------------------------------------------------------------

    /// <summary>Set when the app is really exiting, so nothing asks again.</summary>
    public bool ReallyClose { get; set; }

    /// <summary>False keeps the window: it has been put away, or a question is being asked first.</summary>
    public Func<bool>? ConfirmClose { get; set; }

    private WindowState _before = WindowState.Normal;

    protected override void OnClosing(WindowClosingEventArgs e)
    {
        // Logging out or shutting down is never held up.
        var asked = e.CloseReason is not (WindowCloseReason.ApplicationShutdown or WindowCloseReason.OSShutdown);
        if (!ReallyClose && asked && ConfirmClose != null && !ConfirmClose()) e.Cancel = true;
        base.OnClosing(e);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == WindowStateProperty && change.GetOldValue<WindowState>() is var was && was != WindowState.Minimized && change.GetNewValue<WindowState>() == WindowState.Minimized)
            _before = was;
    }

    /// <summary>Shows the window again, as big as it was before it was minimised.</summary>
    public void BringBack()
    {
        Show();
        if (WindowState == WindowState.Minimized) WindowState = _before;
        Activate();
    }

    // ---- Window frame: no system title bar, the same small buttons as Windows ------------------------------------

    private void BuildCaptionButtons()
    {
        // The buttons reach the top of the window, and Close its right edge too, so the mouse thrown into the corner is on
        // Close. The padding is kept clear of the highlight, which leaves it and the signs where they look right.
        void Make(string icon, string tip, Action click, double right = 0)
        {
            var b = new Button { Content = Tv.Icon(icon, 11), Width = 34 + right, Height = 32, Focusable = false, Padding = new Thickness(0, 10, right, 0) };
            b.Classes.Add("caption");
            b.Click += (_, _) => click();
            ToolTip.SetTip(b, tip);
            CaptionButtons.Children.Add(b);
        }
        Make(Icons.Minimise, "Minimise", () => WindowState = WindowState.Minimized);
        Make(Icons.Maximise, "Maximise", ToggleMaximise);
        Make(Icons.Close, "Close", Close, right: 4);
        CaptionButtons.PointerEntered += (_, _) => CaptionButtons.Opacity = 1;
        CaptionButtons.PointerExited += (_, _) => CaptionButtons.Opacity = 0.35;
    }

    private void ToggleMaximise() => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

    /// <summary>The top 34 pixels move the window and the 6 at each edge resize it, as the Windows frame does.</summary>
    private void InstallFrame()
    {
        WindowEdge? EdgeAt(Point p)
        {
            if (WindowState != WindowState.Normal) return null;
            if (CaptionButtons.IsVisible && CaptionButtons.Bounds.Contains(p)) return null; // the corner belongs to Close
            const double grip = 6;
            bool l = p.X < grip, r = p.X > ClientSize.Width - grip, t = p.Y < grip, b = p.Y > ClientSize.Height - grip;
            return t && l ? WindowEdge.NorthWest : t && r ? WindowEdge.NorthEast : b && l ? WindowEdge.SouthWest : b && r ? WindowEdge.SouthEast
                : l ? WindowEdge.West : r ? WindowEdge.East : t ? WindowEdge.North : b ? WindowEdge.South : null;
        }
        AddHandler(PointerMovedEvent, (_, e) => Cursor = EdgeAt(e.GetPosition(this)) switch
        {
            WindowEdge.West or WindowEdge.East => new Cursor(StandardCursorType.SizeWestEast),
            WindowEdge.North or WindowEdge.South => new Cursor(StandardCursorType.SizeNorthSouth),
            WindowEdge.NorthWest => new Cursor(StandardCursorType.TopLeftCorner),
            WindowEdge.NorthEast => new Cursor(StandardCursorType.TopRightCorner),
            WindowEdge.SouthWest => new Cursor(StandardCursorType.BottomLeftCorner),
            WindowEdge.SouthEast => new Cursor(StandardCursorType.BottomRightCorner),
            _ => Cursor.Default,
        }, RoutingStrategies.Tunnel);
        AddHandler(PointerPressedEvent, (_, e) =>
        {
            if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
            if (EdgeAt(e.GetPosition(this)) is { } edge) { BeginResizeDrag(edge, e); e.Handled = true; }
        }, RoutingStrategies.Tunnel);
        PointerPressed += (_, e) =>
        {
            if (e.Handled || e.GetPosition(this).Y >= 34 || WindowState == WindowState.FullScreen || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
            if (e.ClickCount == 2) ToggleMaximise(); else BeginMoveDrag(e);
        };
    }

    // ---- Keys -------------------------------------------------------------------------------------------------

    private void OnPreviewKey(object? sender, KeyEventArgs e)
    {
        if (e.Handled || Overlay.IsOpen) return;
        var key = e.Key;
        var mods = e.KeyModifiers;
        // Locked: the number pad has the keys, and nothing behind it hears them.
        if (_vm.Lock.Locked) { if (_lock.HandleKey(key)) e.Handled = true; return; }
        if (mods.HasFlag(KeyModifiers.Alt)) return;
        // Typing in a text box must never be taken as a player shortcut.
        if (FocusManager?.GetFocusedElement() is TextBox)
        {
            if (key is Key.Up or Key.Down && CurrentPage is Control within && !CaretHasALineToGoTo(key))
            {
                if (!Tv.Move(within, key) && key == Key.Up) AbovePage();
                e.Handled = true;
            }
            else if (key == Key.Escape) { if (CurrentPage?.HandleBack() != true) GoToNav(); e.Handled = true; }
            return;
        }
        if (key is Key.Escape or Key.Back or Key.BrowserBack && HeldBack()) { e.Handled = true; return; }
        if (_vm.Mode == PlayerMode.Full) { if (_player?.HandleKey(key, mods) == true) e.Handled = true; return; }
        if (key == Key.F11) { _vm.ShowFull(); _vm.Player.ToggleFullscreenCommand.Execute(null); e.Handled = true; return; }
        if (_menuOpen)
        {
            if (key == Key.Right) { CloseMenu(); e.Handled = true; }
            else if (key == Key.Left) e.Handled = true;
            else if (key is Key.Up or Key.Down) { StepNav(key == Key.Down ? 1 : -1); e.Handled = true; }
            else if (key is Key.Escape or Key.Back or Key.BrowserBack)
            {
                // From another page Back goes home to live TV; on live TV it puts the menu away.
                if (_vm.Selected?.Key == "live") CloseMenu();
                else { CurrentPage?.CloseCategories(); CloseMenu(restore: false); _vm.Navigate("live"); }
                e.Handled = true;
            }
            else if (IsPlayerKey(key, mods) && _vm.Player.HandleKey(KeyMap.ToUi(key), KeyMap.ToUi(mods))) e.Handled = true;
            return;
        }
        if (!Side && Tv.HasFocusWithin(Nav))
        {
            // Into the page: down from the top tabs.
            if (key == Key.Down) { CurrentPage?.FocusDefault(); e.Handled = true; }
            else if (key == Key.Up) e.Handled = true;
            else if (key is Key.Left or Key.Right) { StepNav(key == Key.Right ? 1 : -1); e.Handled = true; }
            else if (key is Key.Escape or Key.Back && _vm.Selected?.Key != "live") { _vm.Navigate("live"); e.Handled = true; }
            else if (IsPlayerKey(key, mods) && _vm.Player.HandleKey(KeyMap.ToUi(key), KeyMap.ToUi(mods))) e.Handled = true;
            return;
        }
        if (CurrentPage?.HandleKey(key, mods) == true) { e.Handled = true; return; }
        if (IsPlayerKey(key, mods) && _vm.Player.HandleKey(KeyMap.ToUi(key), KeyMap.ToUi(mods))) { e.Handled = true; return; }
        // The arrows the screen did not take move the highlight; past the edge nearest the tabs, to the tabs.
        // Not while the guide has them: it moves its own cursor, and this runs before it hears the key.
        if (mods == KeyModifiers.None && key is Key.Left or Key.Right or Key.Up or Key.Down && CurrentPage is Control page
            && FocusManager?.GetFocusedElement() is not GuideControl)
        {
            if (!Tv.HasFocusWithin(page)) CurrentPage.FocusDefault();
            else if (!Tv.Move(page, key) && key == (Side ? Key.Left : Key.Up)) GoToNav();
            e.Handled = true;
        }
    }

    /// <summary>In a box of several lines the arrows move the caret until it reaches the first or last one.</summary>
    private bool CaretHasALineToGoTo(Key key)
    {
        if (FocusManager?.GetFocusedElement() is not TextBox { AcceptsReturn: true } box) return false;
        var text = box.Text ?? "";
        var at = Math.Clamp(box.CaretIndex, 0, text.Length);
        return key == Key.Up ? text[..at].Contains('\n') : text[at..].Contains('\n');
    }

    /// <summary>Back that nothing on the page took: close what is open, else go to the tabs.</summary>
    private void OnLeftOverKey(object? sender, KeyEventArgs e)
    {
        if (e.Handled || Overlay.IsOpen || _vm.Lock.Locked || _vm.Mode == PlayerMode.Full || e.Key is not (Key.Escape or Key.Back or Key.BrowserBack)) return;
        if (CurrentPage?.HandleBack() != true) GoToNav();
        e.Handled = true;
    }

    private void StepNav(int by)
    {
        var tabs = _tabs.Values.Concat(new[] { _watching, _stopWatching }.OfType<Button>().Where(b => b.IsVisible)).ToList();
        var at = tabs.FindIndex(t => t.IsFocused);
        if (at >= 0) tabs[Math.Clamp(at + by, 0, tabs.Count - 1)].Focus(NavigationMethod.Directional);
    }

    private bool _backDown, _heldBack;

    /// <summary>Back held in the guide opens what is playing full screen; the rest of that hold is then ignored.</summary>
    private bool HeldBack()
    {
        var repeat = _backDown; // Avalonia does not say: down twice with no release between is a held key
        _backDown = true;
        if (!repeat) return _heldBack = false;
        if (_heldBack) return true;
        // A held Back must not swap channels over and over.
        if (_vm.Mode == PlayerMode.Full && _settings.Current.BackGoesToLastChannel) return true;
        if (!_settings.Current.HoldBackFullScreen || _vm.Mode == PlayerMode.Full || _vm.Selected?.Key != "live"
            || _services.GetRequiredService<PlaybackService>().Current is not { Kind: PlaybackKind.Live }) return false;
        _vm.ShowFull();
        return _heldBack = true;
    }

    private bool IsPlayerKey(Key key, KeyModifiers mods) =>
        key is >= Key.D0 and <= Key.D9 or >= Key.NumPad0 and <= Key.NumPad9 or Key.MediaPlayPause or Key.M
        || key == Key.Enter && _vm.Player.HasDigits
        || key == Key.F && mods == KeyModifiers.None && _vm.Player.HasContent
        || key is Key.R or Key.S && mods == KeyModifiers.Control;
}
