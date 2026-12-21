using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using LibVLCSharp.Avalonia;
using LibVLCSharp.Shared;
using Tellie.App.Infrastructure;
using Tellie.App.ViewModels;
using Tellie.Playback;

namespace Tellie.App.Linux;

public partial class MainWindow : Window
{
    private readonly ShellViewModel _vm;
    private readonly PlayerService _engine;
    private readonly IServiceProvider _services;
    private readonly Dictionary<NavItem, Button> _buttons = new();
    private VideoView? _video;
    private string _videoMessage = "";

    public MainWindow() : this(null!, null!, null!) { }

    public MainWindow(ShellViewModel vm, PlayerService engine, IServiceProvider services)
    {
        InitializeComponent();
        _vm = vm; _engine = engine; _services = services;
        if (vm == null) return;
        DataContext = vm;
        BuildNav();
        vm.PropertyChanged += OnVmChanged;
        vm.Player.FullscreenChanged += on => { WindowState = on ? WindowState.FullScreen : WindowState.Normal; Refresh(); };
        AttachVideo();
        Refresh();
        KeyDown += OnKeyDown;
        Opened += (_, _) => { _vm.Selected ??= _vm.Pages.FirstOrDefault(); (_buttons.Values.FirstOrDefault())?.Focus(); };
    }

    public bool VideoAvailable => _video != null;
    public string VideoMessage => _videoMessage;

    private void BuildNav()
    {
        foreach (var item in _vm.Pages)
        {
            var icon = new Avalonia.Controls.Shapes.Path { Data = Geometry.Parse(item.Icon), Fill = Brushes.Transparent, Width = 22, Height = 22, Stretch = Stretch.Uniform };
            icon.Bind(Shape.FillProperty, icon.GetResourceObservable("Dim"));
            var content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { icon, new TextBlock { Text = item.Title, VerticalAlignment = VerticalAlignment.Center } } };
            var b = new Button { Content = content, Tag = item };
            b.Classes.Add("nav");
            b.Click += (_, _) => _vm.Selected = item;
            _buttons[item] = b;
            Nav.Children.Add(b);
        }
    }

    /// <summary>The picture. VLC needs its libraries; with none, a message stands in so the window still opens.</summary>
    private void AttachVideo()
    {
        var error = _engine.Initialise();
        if (error != null) { _videoMessage = "Playback is not available: " + error; return; }
        _video = new VideoView { MediaPlayer = _engine.Player, Focusable = false };
        VideoHost.Children.Add(_video);
    }

    private void OnVmChanged(object? sender, PropertyChangedEventArgs e) => Refresh();

    private void Refresh()
    {
        foreach (var (item, b) in _buttons) b.Classes.Set("selected", item == _vm.Selected);
        ClockText.Text = _vm.ShowClock ? _vm.Clock : "";
        var full = _vm.Mode == PlayerMode.Full;
        // The native video surface must exist before playback starts, so it is never hidden, only shrunk to a point while another screen shows.
        Header.IsVisible = !(full && _vm.Player.IsFullscreen);
        VideoHost.IsVisible = true;
        BarHost.Content = full ? (_bar ??= new PlayerBar(_vm.Player)) : null; BarHost.IsVisible = full;
        VideoHost.Width = full ? double.NaN : 1; VideoHost.Height = full ? double.NaN : 1;
        VideoHost.HorizontalAlignment = full ? HorizontalAlignment.Stretch : HorizontalAlignment.Left; VideoHost.VerticalAlignment = full ? VerticalAlignment.Stretch : VerticalAlignment.Top;
        var screen = full ? null : ScreenFor(_vm.CurrentPage);
        PageHost.Content = screen; PageHost.IsVisible = !full && screen != null;
        Placeholder.IsVisible = !full && _vm.Selected != null && screen == null;
        PlaceholderText.Text = _vm.Selected == null ? "" : _vm.Selected.Title + " is coming to Linux in a later build.";
        ToastBox.IsVisible = !string.IsNullOrEmpty(_vm.Toast);
        ToastText.Text = _vm.Toast;
        ToastText.Foreground = _vm.ToastIsError ? Brushes.IndianRed : (this.TryFindResource("TextBrush", ActualThemeVariant, out var tb) && tb is IBrush ib ? ib : Brushes.White);
    }

    private PlayerBar? _bar;
    private readonly Dictionary<object, Control> _screens = new();

    /// <summary>The screen for a page, made once and kept. Pages without a screen yet show the placeholder.</summary>
    private Control? ScreenFor(object? page)
    {
        if (page == null) return null;
        if (_screens.TryGetValue(page, out var s)) return s;
        Control? made = page switch { LiveTvViewModel live => new LiveScreen(live, _services), SettingsViewModel settings => new SettingsScreen(settings, _services), VodViewModel vod => new VodScreen(vod), SearchViewModel search => new SearchScreen(search), RecordingsViewModel rec => new RecordingsScreen(rec), SportsViewModel sports => new SportsScreen(sports), _ => null };
        if (made != null) _screens[page] = made;
        return made;
    }

    private void OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (_vm.Mode != PlayerMode.Full) return;
        if (_vm.Player.HandleKey(KeyMap.ToUi(e.Key), KeyMap.ToUi(e.KeyModifiers))) { e.Handled = true; return; }
        // Back leaves the picture and returns to the screen underneath, as on Windows.
        if (e.Key is Key.Escape or Key.Back or Key.BrowserBack) { _vm.Player.CloseCommand.Execute(null); e.Handled = true; }
    }
}
