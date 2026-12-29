using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Microsoft.Extensions.DependencyInjection;
using Tellie.App.Controls;
using Tellie.App.Infrastructure;
using Tellie.App.Services;
using Tellie.App.ViewModels;
using Tellie.Core.Models;
using Tellie.Core.Settings;
using Tellie.Data;

namespace Tellie.App.Linux;

/// <summary>
/// The full screen player's overlay, lying over the picture, as <c>PlayerView</c> on Windows: what is playing, the position, the
/// buttons, the recent channels, the zap banner and the Scoreboard.
/// </summary>
public sealed partial class PlayerScreen : Panel
{
    private readonly PlayerViewModel _vm;
    private readonly IServiceProvider _services;
    private readonly DispatcherTimer _hide = new() { Interval = TimeSpan.FromSeconds(5) };
    private readonly DispatcherTimer _zapHide = new() { Interval = TimeSpan.FromSeconds(4) };
    private readonly DispatcherTimer _refresh = new() { Interval = TimeSpan.FromSeconds(15) };
    private DispatcherTimer? _bufferWait;
    private bool _shown, _active;
    private readonly TextBlock _statsBody = new() { FontSize = 12 };
    private readonly Border _statsPanel = new() { Background = Fill("#B0000000"), CornerRadius = new CornerRadius(8), Padding = new Thickness(12, 9), Margin = new Thickness(16, 70, 16, 16), IsVisible = false, IsHitTestVisible = false, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
    private Point _lastPointer;
    private int _cardTicket, _infoTicket;
    private Button? _playButton, _muteButton, _recordButton, _liveButton;

    private static readonly IBrush White = Brushes.White;
    private static readonly IBrush Muted = Fill("#9EFFFFFF");
    private static readonly IBrush Focused = Fill("#EEF3FF");
    private static readonly IBrush OnFocused = Fill("#0A1753");
    private static readonly IBrush Wash = Fill("#1FFFFFFF");
    private static readonly IBrush Red = Fill("#D6334C");
    private static readonly IBrush Purple = Fill("#9B6BF0");

    private static IBrush Fill(string colour) => new SolidColorBrush(Color.Parse(colour)).ToImmutable();

    // The pieces that change.
    private readonly TextBlock _problem = new() { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, MaxWidth = 520, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, Foreground = Fill("#FFB4B4"), FontSize = 15 };
    private readonly Panel _chrome = new() { IsVisible = false };
    private readonly TextBlock _cornerClock = new() { IsVisible = false, FontSize = 17, FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Top, IsHitTestVisible = false };
    private readonly TextBlock _heading = new() { FontSize = 16, FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _clock = new() { FontSize = 17, FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(18, 0, 0, 0) };
    private readonly LogoImage _logo = new() { DecodeWidth = 240 };
    private readonly TextBlock _title = new() { FontSize = 24, FontWeight = FontWeight.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly StackPanel _timeRow = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 4, 0, 0) };
    private readonly WrapPanel _channelRow = new() { Margin = new Thickness(0, 6, 0, 0) };
    private readonly TextBlock _description = new() { FontSize = 13, LineHeight = 18, MaxLines = 3, TextWrapping = TextWrapping.Wrap, TextTrimming = TextTrimming.CharacterEllipsis, Foreground = Fill("#DDE3F0"), HorizontalAlignment = HorizontalAlignment.Left, MaxWidth = 640 };
    private readonly TextBlock _next = new() { FontSize = 13, Foreground = Muted, Margin = new Thickness(0, 6, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly DockPanel _seekRow = new() { Margin = new Thickness(48, 10, 48, 0) };
    private readonly TextBlock _position = new() { FontSize = 12, Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _length = new() { FontSize = 12, Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
    private readonly Grid _seek = new() { Height = 14, Background = Brushes.Transparent, Cursor = new Cursor(StandardCursorType.Hand) };
    private readonly Rectangle _seekFill = new() { Height = 3, Fill = White, HorizontalAlignment = HorizontalAlignment.Left, Width = 0 };
    private readonly Grid _liveLine = new() { Height = 2, Margin = new Thickness(0, 14, 0, 0) };
    private readonly Rectangle _liveFill = new() { Fill = White, HorizontalAlignment = HorizontalAlignment.Left, Width = 0 };
    private readonly StackPanel _leftRow = new() { Orientation = Orientation.Horizontal };
    private readonly StackPanel _centreRow = new() { Orientation = Orientation.Horizontal };
    private readonly StackPanel _rightRow = new() { Orientation = Orientation.Horizontal };
    private readonly ScrollViewer _cardScroll = new() { HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Hidden, VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled, Margin = new Thickness(0, 12, 0, 0) };
    private readonly StackPanel _cards = new() { Orientation = Orientation.Horizontal, Height = 34, Margin = new Thickness(48, 0) };
    private readonly Border _zap = new() { IsVisible = false, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(48, 0, 48, 32), Background = Fill("#D9000000"), CornerRadius = new CornerRadius(12), Padding = new Thickness(16, 10) };
    private readonly LogoImage _zapLogo = new() { DecodeWidth = 180 };
    private readonly TextBlock _zapName = new() { FontSize = 17, FontWeight = FontWeight.SemiBold };
    private readonly TextBlock _zapNow = new() { FontSize = 14 };
    private readonly TextBlock _zapNext = new() { FontSize = 13, Opacity = 0.7 };
    private readonly Border _messagePanel = new() { Background = Fill("#B0000000"), CornerRadius = new CornerRadius(10), Padding = new Thickness(18, 9), IsVisible = false, HorizontalAlignment = HorizontalAlignment.Center };
    private readonly TextBlock _messageText = new() { FontSize = 20, FontWeight = FontWeight.SemiBold };
    private readonly TextBlock _buffering = new() { Text = "Loading…", FontSize = 15, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 10, 0, 0), IsVisible = false };

    /// <summary>The picture goes into a small window of its own.</summary>
    public Action? PopOutRequested { get; set; }

    public PlayerScreen(PlayerViewModel vm, IServiceProvider services)
    {
        _vm = vm; _services = services;
        Focusable = true;
        Background = Brushes.Transparent;
        Avalonia.Controls.Documents.TextElement.SetForeground(this, White);
        // The controls sit on a dark shade over the picture, so they stay light-on-dark in every theme.
        Resources["TvText"] = White;
        Resources["TvMuted"] = Muted;
        Resources["TvFocus"] = Focused;
        Resources["TvOnFocus"] = OnFocused;
        Resources["TvWash"] = Wash;
        Resources["TvWashFaint"] = Fill("#12FFFFFF");
        AddStyles();
        Build();

        _hide.Tick += (_, _) => { if (_vm is { IsPaused: false, HasContent: true } && !Overlay.IsOpen) HideControls(); };
        _zapHide.Tick += (_, _) => { _zapHide.Stop(); Motion.Hide(_zap); };
        _refresh.Tick += (_, _) => { if (_shown) _ = UpdateInfoAsync(); };
        SetUpScoreboard();
        PointerMoved += OnPointerMovedHere;
        PointerPressed += OnClicked;
        // Volume. With Shift the wheel is left to the row of recent channels.
        PointerWheelChanged += (_, e) => { if (e.KeyModifiers == KeyModifiers.None) { _vm.Wheel(e.Delta.Y); e.Handled = true; } };
        AddHandler(PointerPressedEvent, OnPressOutsideVolume, RoutingStrategies.Tunnel);
        SizeChanged += (_, _) => { UpdatePosition(); _liveFill.Width = Bounds.Width * _progress; };

        _problem.Text = vm.Playback.Available ? "" : vm.Playback.EngineError;
        vm.PropertyChanged += (_, e) => Ui.Post(() => OnVmChanged(e.PropertyName));
        vm.Playback.NowPlayingChanged += np => Ui.Post(() => OnNowPlaying(np));
        BuildControls();
    }

    private T Service<T>() where T : notnull => _services.GetRequiredService<T>();
    private SettingsStore Settings => Service<SettingsStore>();

    /// <summary>Whether the controls are up (tests ask).</summary>
    internal bool ControlsShown => _shown;

    // ---- Layout ---------------------------------------------------------------------------------------------------

    private void AddStyles()
    {
        // Styles, not values set on the button: a value set on the button would beat the white highlight.
        Style Make(Func<Selector?, Selector> selector, IBrush background) => new(selector) { Setters = { new Setter(Button.BackgroundProperty, background) } };
        foreach (var (name, brush) in new[] { ("round", Wash), ("red", Red), ("purple", Purple), ("card", Fill("#33FFFFFF")) })
        {
            Styles.Add(Make(x => x.OfType<Button>().Class(name), brush));
            Styles.Add(Make(x => x.OfType<Button>().Class(name).Class(":focus"), Focused));
        }
    }

    private void Build()
    {
        var shade = new Rectangle
        {
            IsHitTestVisible = false,
            Fill = new LinearGradientBrush
            {
                StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative), EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative),
                GradientStops =
                {
                    new GradientStop(Color.Parse("#99000000"), 0), new GradientStop(Color.Parse("#00000000"), 0.18),
                    new GradientStop(Color.Parse("#00000000"), 0.45), new GradientStop(Color.Parse("#D9000000"), 0.75), new GradientStop(Color.Parse("#F2000000"), 1),
                },
            },
        };

        var back = Tv.Button("item", "◀ Back", () => _vm.CloseCommand.Execute(null));
        back.CornerRadius = new CornerRadius(14); back.Padding = new Thickness(10, 4); back.Margin = new Thickness(0, 0, 10, 0); back.FontSize = 13;
        back.HorizontalAlignment = HorizontalAlignment.Left;
        back.PointerExited += LetGo;
        BackButton = back;
        var top = Tv.Row(back, _heading).With(margin: new Thickness(48, 28, 0, 0), h: HorizontalAlignment.Left, v: VerticalAlignment.Top);

        var info = new DockPanel { Margin = new Thickness(48, 0) };
        DockPanel.SetDock(_clock, Dock.Right);
        var plate = new Border { Width = 84, Height = 60, Margin = new Thickness(0, 0, 18, 0), VerticalAlignment = VerticalAlignment.Top, CornerRadius = new CornerRadius(10), Background = Fill("#26FFFFFF"), Padding = new Thickness(6), Child = _logo };
        DockPanel.SetDock(plate, Dock.Left);
        info.Children.Add(_clock);
        info.Children.Add(plate);
        info.Children.Add(Tv.Column(_title, _timeRow, _channelRow, _description, _next));

        DockPanel.SetDock(_position, Dock.Left);
        DockPanel.SetDock(_length, Dock.Right);
        _seek.Children.Add(new Rectangle { Height = 3, Fill = Fill("#33FFFFFF") });
        _seek.Children.Add(_seekFill);
        _seek.PointerPressed += (_, e) =>
        {
            if (_vm is { CanSeek: true, LengthMs: > 0 }) _vm.SeekTo(PlayTimeText.AtFraction(e.GetPosition(_seek).X / Math.Max(1, _seek.Bounds.Width), _vm.LengthMs));
            e.Handled = true;
        };
        _seekRow.Children.Add(_position); _seekRow.Children.Add(_length); _seekRow.Children.Add(_seek);

        _liveLine.Children.Add(new Rectangle { Fill = Fill("#33FFFFFF") });
        _liveLine.Children.Add(_liveFill);

        var buttons = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,*"), Margin = new Thickness(48, 10, 48, 0) };
        var left = new Viewbox { StretchDirection = StretchDirection.DownOnly, HorizontalAlignment = HorizontalAlignment.Left, Child = _leftRow };
        var right = new Viewbox { StretchDirection = StretchDirection.DownOnly, HorizontalAlignment = HorizontalAlignment.Right, Child = _rightRow };
        Grid.SetColumn(_centreRow, 1); Grid.SetColumn(right, 2);
        buttons.Children.Add(left); buttons.Children.Add(_centreRow); buttons.Children.Add(right);

        _cardScroll.Content = _cards;
        var bottom = Tv.Column(info, _seekRow, _liveLine, buttons, _cardScroll).With(margin: new Thickness(0, 0, 0, 24), v: VerticalAlignment.Bottom);

        _chrome.Children.Add(shade);
        _chrome.Children.Add(_cornerClock);
        _chrome.Children.Add(top);
        _chrome.Children.Add(bottom);

        _zap.Child = Tv.Row(
            new Panel { Width = 64, Height = 44, Margin = new Thickness(0, 0, 14, 0), Children = { _zapLogo } },
            Tv.Column(_zapName, _zapNow, _zapNext).With(v: VerticalAlignment.Center));

        _messagePanel.Child = _messageText;
        var middle = Tv.Column(_messagePanel, _buffering).With(h: HorizontalAlignment.Center, v: VerticalAlignment.Center);
        middle.IsHitTestVisible = false;

        Children.Add(_problem);
        Children.Add(_chrome);
        Children.Add(_zap);
        Children.Add(BuildScorePanel());
        _statsPanel.Child = _statsBody;
        Children.Add(_statsPanel);
        Children.Add(middle);
        Children.Add(BuildVolumePanel());
    }

    public Button BackButton { get; private set; } = null!;
    public Button? PlayButton => _playButton;

    // ---- Showing and hiding -----------------------------------------------------------------------------------

    public void Activate()
    {
        _active = true;
        ShowStats();
        _refresh.Start();
        ApplyScoreboard();
        _zap.IsVisible = false;
        Dispatcher.UIThread.Post(ShowControls, DispatcherPriority.Background);
    }

    public void Deactivate()
    {
        _active = false;
        ShowStats();
        _refresh.Stop(); _hide.Stop(); _zapHide.Stop();
        ApplyScoreboard(); // _active is off, so this hides it and stops its updates
        _shown = false;
        CloseVolume();
        _chrome.IsVisible = false;
        Cursor = Cursor.Default;
    }

    /// <summary>Brings the controls up, with the volume slider out. For screenshots.</summary>
    internal void Peek()
    {
        ShowControls();
        if (!_volumeOpen) ToggleVolume();
    }

    internal void ShowControls()
    {
        if (!_active) return;
        var was = _shown;
        _shown = true;
        Motion.Reveal(_chrome);
        _zap.IsVisible = false;
        Cursor = Cursor.Default;
        Restart();
        if (was) return;
        BuildControls();
        _ = UpdateInfoAsync();
        _ = LoadCardsAsync();
        Tv.FocusLater(_playButton);
    }

    private void Restart() { _hide.Stop(); _hide.Start(); }

    private void HideControls()
    {
        _shown = false;
        CloseVolume();
        _hide.Stop();
        Motion.Hide(_chrome);
        Cursor = new Cursor(StandardCursorType.None);
        Focus();
    }

    private void OnPointerMovedHere(object? sender, PointerEventArgs e)
    {
        var p = e.GetPosition(this);
        if (Math.Abs(p.X - _lastPointer.X) + Math.Abs(p.Y - _lastPointer.Y) < 3) return;
        _lastPointer = p;
        ShowControls();
    }

    private void OnClicked(object? sender, PointerPressedEventArgs e)
    {
        // One click on the picture brings the controls up or puts them away; a double click switches full screen.
        if (e.Handled || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        e.Handled = true; // not a drag of the window
        if (e.ClickCount == 2) { _vm.ToggleFullscreenCommand.Execute(null); return; }
        if (_shown) HideControls(); else ShowControls();
    }

    // ---- Keys ---------------------------------------------------------------------------------------------------

    public bool HandleKey(Key key, KeyModifiers mods)
    {
        if (key is Key.Escape or Key.Back or Key.BrowserBack)
        {
            if (_volumeOpen) { CloseVolume(); _muteButton?.Focus(NavigationMethod.Directional); return true; }
            if (_shown && !_vm.IsPaused && _vm.HasContent) { HideControls(); return true; }
            if (key != Key.Escape && _vm.FlipOnBack()) return true;
            _vm.CloseCommand.Execute(null);
            return true;
        }
        if (key == Key.P && mods == KeyModifiers.None && _vm.HasContent) { PopOutRequested?.Invoke(); return true; }
        if (key == Key.Enter && _vm.HasDigits) return _vm.HandleKey(KeyMap.ToUi(key), KeyMap.ToUi(mods));
        var lit = TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement();
        if (_shown)
        {
            // OK, then Up: the quick guide.
            if (key == Key.Up && _vm.IsLive && _playButton?.IsFocused == true) { _ = ShowQuickGuideAsync(); return true; }
            Restart();
            var arrow = key is Key.Left or Key.Right or Key.Up or Key.Down;
            // With nothing lit (the pointer moved off), the first press of an arrow brings the highlight back to Pause.
            if ((IsFocused || !Tv.HasFocusWithin(this)) && (arrow || key is Key.Enter or Key.Tab)) { _playButton?.Focus(NavigationMethod.Directional); return true; }
            if (lit is Slider && arrow) return false;
            // Arrows move between the buttons and cards while the overlay is up.
            if (arrow) { Tv.Move(this, key); return true; }
            if (key is Key.Enter or Key.Tab) return false;
            if (key == Key.Space && lit is Button) return false;
        }
        else if (key == Key.Enter || _vm.IsLive && key is Key.Left or Key.Right) { ShowControls(); return true; }
        return _vm.HandleKey(KeyMap.ToUi(key), KeyMap.ToUi(mods));
    }

    // ---- Content --------------------------------------------------------------------------------------------------

    private void OnVmChanged(string? name)
    {
        switch (name)
        {
            case nameof(PlayerViewModel.Message):
                _messageText.Text = _vm.Message;
                _messagePanel.IsVisible = _vm.Message.Length > 0;
                break;
            case nameof(PlayerViewModel.StatsText): ShowStats(); break;
            case nameof(PlayerViewModel.IsBuffering): ShowBuffering(_vm.IsBuffering); break;
            case nameof(PlayerViewModel.PositionMs) or nameof(PlayerViewModel.LengthMs) or nameof(PlayerViewModel.CanSeek): if (_shown) UpdatePosition(); break;
            case nameof(PlayerViewModel.IsPaused) or nameof(PlayerViewModel.Muted) or nameof(PlayerViewModel.Volume) or nameof(PlayerViewModel.IsRecording) or nameof(PlayerViewModel.IsBehindLive):
                RefreshButtons();
                if (name == nameof(PlayerViewModel.IsPaused) && _vm.IsPaused && _active) ShowControls();
                break;
        }
    }

    private void OnNowPlaying(NowPlaying? np)
    {
        if (!_active) return;
        ApplyScoreboard();
        if (_shown) { BuildControls(); _ = UpdateInfoAsync(); _ = LoadCardsAsync(); }
        else if (np is { Kind: PlaybackKind.Live }) _ = ShowZapAsync(np);
        else ShowControls();
    }

    private async Task ShowZapAsync(NowPlaying np)
    {
        var channel = np.Channel;
        if (channel == null) return;
        _zapLogo.Address = ChannelLogos.For(channel);
        _zapName.Text = $"{_vm!.Playback.NumberOf(channel)}  {channel.DisplayName}".Trim();
        _zapNow.Text = ""; _zapNext.Text = "";
        Motion.Reveal(_zap);
        _zapHide.Stop(); _zapHide.Start();
        var (now, next) = await Service<EpgRepository>().NowNextAsync(channel.Id, DateTimeOffset.UtcNow);
        if (_vm.Playback.Current?.Channel?.Id != channel.Id) return;
        _zapNow.Text = now == null ? "" : $"{now.StartTime.LocalDateTime:HH:mm} – {now.StopTime.LocalDateTime:HH:mm}  {now.Title}";
        _zapNext.Text = next == null ? "" : $"Next: {next.StartTime.LocalDateTime:HH:mm} {next.Title}";
    }

    private double _progress;

    private async Task UpdateInfoAsync()
    {
        var ticket = ++_infoTicket;
        var np = _vm.Playback.Current;
        var settings = Settings.Current;
        var time = DateTime.Now.ToString(settings.Clock24h ? "HH:mm" : "h:mm tt");
        var bottomRight = settings.PlayerClockCorner == PlayerClockCorner.BottomRight;
        var topRight = settings.PlayerClockCorner == PlayerClockCorner.TopRight;
        _clock.Text = bottomRight ? time : "";
        _cornerClock.IsVisible = !bottomRight;
        _cornerClock.Text = time;
        _cornerClock.HorizontalAlignment = topRight ? HorizontalAlignment.Right : HorizontalAlignment.Left;
        _cornerClock.Margin = topRight ? new Thickness(0, 30, 48, 0) : new Thickness(48, 70, 0, 0); // top left sits below Back
        var live = np?.Kind == PlaybackKind.Live;
        _heading.Text = live ? Service<LiveTvViewModel>().SelectedCategory?.Name ?? "" : "";
        // The same picture as the guide: the playlist's own logo is often pinched into a square.
        _logo.Address = live && np!.Channel != null ? ChannelLogos.For(np.Channel) ?? np.Logo : np?.Logo;
        _seekRow.IsVisible = !(live || np == null);
        _liveLine.IsVisible = live;
        _cardScroll.IsVisible = live && RecentOn;

        Programme? now = null, next = null;
        if (live && np!.Channel != null)
        {
            (now, next) = await Service<EpgRepository>().NowNextAsync(np.Channel.Id, DateTimeOffset.UtcNow);
            if (ticket != _infoTicket) return;
        }
        else now = np?.Programme;

        _timeRow.Children.Clear();
        _channelRow.Children.Clear();
        _title.Text = live ? now?.Title ?? np!.Title : np?.Title ?? "Nothing is playing";
        _description.Text = now?.Desc ?? "";
        _next.Text = next == null ? "" : $"Next: {next.StartTime.LocalDateTime:HH:mm} {next.Title}";
        _next.IsVisible = next != null;

        _progress = 0;
        if (live && now != null)
        {
            var t = DateTimeOffset.UtcNow;
            _progress = Math.Clamp((t - now.StartTime).TotalSeconds / Math.Max(1, (now.StopTime - now.StartTime).TotalSeconds), 0, 1);
            _timeRow.Children.Add(Tv.Text($"{now.StartTime.LocalDateTime:HH:mm} – {now.StopTime.LocalDateTime:HH:mm}", 13).With(v: VerticalAlignment.Center));
            var bar = new Grid { Width = 120, Height = 3, Margin = new Thickness(10, 0), VerticalAlignment = VerticalAlignment.Center };
            bar.Children.Add(new Border { Background = Fill("#33FFFFFF") });
            bar.Children.Add(new Border { Background = White, Width = 120 * _progress, HorizontalAlignment = HorizontalAlignment.Left });
            _timeRow.Children.Add(bar);
            _timeRow.Children.Add(Tv.Text($"{Math.Max(0, (int)Math.Ceiling((now.StopTime - t).TotalMinutes))} min left", 13, opacity: 0.65));
        }
        else if (!live && np?.Subtitle != null) _timeRow.Children.Add(Tv.Text(np.Subtitle, 13));
        _liveFill.Width = Math.Max(0, Bounds.Width * _progress);

        if (np?.Channel is { } channel)
        {
            _channelRow.Children.Add(Tv.Text($"{_vm!.Playback.NumberOf(channel)}  {channel.DisplayName}".Trim(), 14, FontWeight.Medium).With(margin: new Thickness(0, 0, 8, 0)));
            if (channel.HasCatchUp) _channelRow.Children.Add(Tv.Text("catch-up", 11, opacity: 0.65).With(margin: new Thickness(0, 0, 8, 0), v: VerticalAlignment.Center));
            foreach (var badge in LiveScreen.Badges(channel.DisplayName, now)) _channelRow.Children.Add(LiveScreen.Badge(badge));
        }
        UpdatePosition();
    }

    private void UpdatePosition()
    {
        var length = _vm.LengthMs;
        _position.Text = PlayTimeText.Format(_vm.PositionMs);
        _length.Text = length > 0 ? PlayTimeText.Format(length) : "";
        _seekFill.Width = length > 0 ? Math.Max(0, _seek.Bounds.Width * Math.Clamp((double)_vm.PositionMs / length, 0, 1)) : 0;
    }

    // ---- Buttons and cards -------------------------------------------------------------------------------------
    // The transport sits in the middle, sound and picture to the right, the rest to the left.

    private const double ButtonSize = 32;

    private Button Control(Panel row, object content, string tip, Action click)
    {
        var button = Tv.Button("btn", content, () => { click(); Restart(); });
        button.Classes.Add("round");
        ToolTip.SetTip(button, tip);
        button.Margin = new Thickness(3, 0);
        button.VerticalAlignment = VerticalAlignment.Center;
        button.Width = button.Height = ButtonSize; // all alike, whatever is on them
        button.CornerRadius = new CornerRadius(ButtonSize / 2);
        button.Padding = new Thickness(0);
        button.HorizontalContentAlignment = HorizontalAlignment.Center;
        button.VerticalContentAlignment = VerticalAlignment.Center;
        button.PointerExited += LetGo;
        row.Children.Add(button);
        return button;
    }

    private static Control Centred(Control c) { c.HorizontalAlignment = HorizontalAlignment.Center; c.VerticalAlignment = VerticalAlignment.Center; return c; }
    private static Control Icon(string data, double size) => Centred(Tv.Icon(data, size));

    private async Task ReturnToLive()
    {
        if (_vm.Playback.Current?.Kind == PlaybackKind.Live)
        {
            if (_vm.IsBehindLive) _vm.GoLiveCommand.Execute(null); // asking when already live would only restart the picture
            return;
        }
        var last = await Service<UserDataRepository>().GetRecentChannelsAsync(1);
        if (last.Count > 0) await Service<PlaybackService>().PlayChannelAsync(last[0]);
        else Service<IPlayerHost>().Navigate("live");
    }

    private void BuildControls()
    {
        var live = _vm.Playback.Current?.Kind == PlaybackKind.Live;
        var focused = AllButtons().FindIndex(b => b.IsFocused);
        _leftRow.Children.Clear(); _centreRow.Children.Clear(); _rightRow.Children.Clear();

        Control(_leftRow, Icon(Icons.More, 12), "Subtitles, audio, picture shape and more", ShowMoreMenu);
        _recordButton = live && Settings.Current is { RecordingOn: true, RecordButtons: true } ? Control(_leftRow, RecordDot(false), "Record this channel", () => _vm.RecordNowCommand.Execute(null)) : null;
        ScoreboardButton(_leftRow, live);

        // No Stop for a film or an episode: it is stopped from the pages it plays on behind.
        var film = _vm.Playback.Current?.Kind is PlaybackKind.Movie or PlaybackKind.Episode;
        // Pause sits in the middle of the window: what follows Forward is as wide as Stop.
        if (!film) Control(_centreRow, Icon(Icons.Stop, 11), "Stop", () => _vm.StopCommand.Execute(null));
        Control(_centreRow, Icon(Icons.Back10, 12), $"Back {_vm.Skip} seconds", () => _vm.SeekBackCommand.Execute(null));
        _playButton = Control(_centreRow, Icon(Icons.Pause, 12), "Pause or play (Space)", () => _vm.PlayPauseCommand.Execute(null));
        Control(_centreRow, Icon(Icons.Forward, 12), $"Forward {_vm.Skip} seconds", () => _vm.SeekForwardCommand.Execute(null));

        // The way back to live, on live TV only: not on a film, an episode or a recording.
        _liveButton = live
            ? Control(_centreRow, Centred(new TextBlock { Text = "LIVE", FontSize = 9, FontWeight = FontWeight.Bold }), "Back to live", () => _ = ReturnToLive())
            : null;
        if (_liveButton == null && !film) _centreRow.Children.Add(new Border { Width = ButtonSize + 6 });

        Control(_rightRow, Icon(Icons.PopOut, 11), "Pop-out window (P)", () => PopOutRequested?.Invoke());
        _muteButton = Control(_rightRow, Icon(Icons.Volume, 11), "Volume (M mutes)", ToggleVolume);
        Control(_rightRow, Icon(Icons.Fullscreen, 11), "Full screen (F)", () => _vm.ToggleFullscreenCommand.Execute(null));

        RefreshButtons();
        var all = AllButtons();
        if (focused >= 0 && focused < all.Count) Tv.FocusLater(all[focused]);
    }

    private List<Button> AllButtons() =>
        _leftRow.Children.OfType<Button>().Concat(_centreRow.Children.OfType<Button>()).Concat(_rightRow.Children.OfType<Button>()).ToList();

    private void RefreshButtons()
    {
        if (_liveButton != null)
        {
            // Always there to be found: red when there is something to catch up, faint when already live.
            var live = _vm.Playback.Current?.Kind == PlaybackKind.Live;
            var behind = live && _vm.IsBehindLive;
            _liveButton.Classes.Set("red", behind);
            _liveButton.Opacity = live && !behind ? 0.5 : 1;
            ToolTip.SetTip(_liveButton, !live ? "Back to live TV" : behind ? "Back to live" : "Already live");
        }
        if (_playButton != null) _playButton.Content = Icon(_vm.IsPaused ? Icons.Play : Icons.Pause, 12);
        if (_muteButton != null) _muteButton.Content = Icon(_vm.Muted ? Icons.Muted : Icons.Volume, 11);
        if (_recordButton != null)
        {
            // A red dot to start; a white dot on red while it records.
            _recordButton.Content = RecordDot(_vm.IsRecording);
            ToolTip.SetTip(_recordButton, _vm.IsRecording ? "Stop recording" : "Record this channel");
            _recordButton.Classes.Set("red", _vm.IsRecording);
        }
        StyleScoreboardButton();
        SetSlider();
    }

    private static Control RecordDot(bool recording) => Centred(new Ellipse { Width = 12, Height = 12, Fill = recording ? White : Red });

    private bool RecentOn => Settings.Current.PlayerRecent;

    private void ToggleRecent()
    {
        Settings.Update(s => s.PlayerRecent = !s.PlayerRecent);
        BuildControls();
        _ = UpdateInfoAsync();
        _ = LoadCardsAsync();
    }

    /// <summary>What is used now and then, behind the three dots.</summary>
    internal void ShowMoreMenu()
    {
        var entries = new List<MenuEntry>
        {
            new("Subtitles", Sub: SubtitleEntries),
            new("Audio", Sub: AudioEntries),
            new("Picture shape", Sub: AspectEntries),
            new(_vm.SleepLabel is { } left ? $"Sleep timer ({left})" : "Sleep timer", Sub: SleepEntries),
        };
        entries.Add(new MenuEntry(_vm.StatsOn ? "Hide stats" : "Show stats", () => _vm.ToggleStats()));
        if (_vm.Playback.Sources.Count > 1) entries.Insert(0, new MenuEntry("Source", Sub: SourceEntries));
        if (_vm.Playback.Current?.Kind == PlaybackKind.Live && _vm.Playback.ZapList.Count > 0) entries.Insert(0, new MenuEntry("Channels", () => _ = ShowQuickGuideAsync()));
        if (_vm.Playback.Current?.Kind == PlaybackKind.Live)
            entries.Add(new MenuEntry(RecentOn ? "Hide recent channels" : "Show recent channels", ToggleRecent));
        TvMenu.Show("More", entries);
    }

    /// <summary>"Loading…" only when the wait is a real one: a seek or skip buffers for a moment, and a label that flicks up for that looks poor.</summary>
    private void ShowBuffering(bool on)
    {
        _bufferWait?.Stop();
        if (!on) { _buffering.IsVisible = false; return; }
        _bufferWait = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1500) };
        _bufferWait.Tick += (_, _) => { _bufferWait?.Stop(); if (_vm.IsBuffering) _buffering.IsVisible = true; };
        _bufferWait.Start();
    }

    /// <summary>The category's channels with what is on now and next, over the picture: OK plays one, Back closes it.</summary>
    private async Task ShowQuickGuideAsync()
    {
        var play = _vm.Playback;
        if (play.Current is not { Kind: PlaybackKind.Live, Channel: { } on } || play.ZapList.Count == 0) return;
        var at = Math.Max(0, play.ZapList.ToList().FindIndex(c => c.Id == on.Id));
        var epg = Service<EpgRepository>();
        var entries = new List<MenuEntry>();
        // The channels around this one: a category can hold hundreds.
        foreach (var channel in play.ZapList.Skip(Math.Max(0, at - 10)).Take(40))
        {
            var (now, next) = await epg.NowNextAsync(channel.Id, DateTimeOffset.UtcNow);
            var line = now?.Title ?? "No guide information";
            if (next != null) line += $"   ·   {next.StartTime.LocalDateTime:HH:mm} {next.Title}";
            var picked = channel;
            entries.Add(new MenuEntry($"{_vm!.Playback.NumberOf(channel)}  {channel.DisplayName}".Trim() + "\n" + line, () => _ = play.PlayChannelAsync(picked), Current: channel.Id == on.Id));
        }
        if (_active && play.Current?.Channel?.Id == on.Id) TvMenu.Show("Channels", entries);
    }

    private void ShowStats()
    {
        _statsBody.Text = _vm.StatsText;
        _statsPanel.IsVisible = _active && _vm.StatsText.Length > 0;
    }

    private IReadOnlyList<MenuEntry> SourceEntries()
    {
        var play = _vm.Playback;
        return play.Sources.Select(s => new MenuEntry(s.Label, () => _ = play.PlaySourceAsync(s.Id), Ticked: s.Current, Current: s.Current)).ToList();
    }

    private IReadOnlyList<MenuEntry> SleepEntries()
    {
        var entries = new[] { 15, 30, 45, 60, 90, 120 }
            .Select(m => new MenuEntry(m < 60 ? $"{m} minutes" : m == 60 ? "1 hour" : m == 90 ? "1 hour 30 minutes" : "2 hours", () => _vm.SleepIn(m))).ToList();
        if (_vm.SleepLabel != null) entries.Add(new MenuEntry("Off", () => _vm.SleepIn(0)));
        return entries;
    }

    private IReadOnlyList<MenuEntry> AudioEntries()
    {
        var current = _vm.Engine.CurrentAudioTrack;
        var entries = _vm.Engine.AudioTracks
            .Select(t => new MenuEntry(t.Name, () => _vm.Engine.SetAudioTrack(t.Id), Ticked: t.Id == current, Current: t.Id == current)).ToList();
        entries.Add(new MenuEntry("Audio earlier  (−50 ms)   [", () => _vm.ChangeAudioDelay(-50)));
        entries.Add(new MenuEntry("Audio later  (+50 ms)   ]", () => _vm.ChangeAudioDelay(+50)));
        return entries;
    }

    private IReadOnlyList<MenuEntry> AspectEntries()
    {
        var current = Settings.Current.VideoAspect;
        return Enum.GetValues<VideoAspect>()
            .Select(a => new MenuEntry(PlayerViewModel.AspectName(a), () => _vm.SetAspect(a), Ticked: a == current, Current: a == current)).ToList();
    }

    private IReadOnlyList<MenuEntry> SubtitleEntries()
    {
        var current = _vm.Engine.CurrentSubtitleTrack;
        var entries = _vm.Engine.SubtitleTracks
            .Select(t => new MenuEntry(t.Id < 0 ? "Off" : t.Name, () => _vm.Playback.ChooseSubtitle(t), Ticked: t.Id == current, Current: t.Id == current)).ToList();
        entries.Add(new MenuEntry("Load subtitle file…", () =>
        {
            var path = Dialogs.OpenFile("Subtitle file", "Subtitles (*.srt;*.ass;*.ssa;*.sub;*.vtt)|*.srt;*.ass;*.ssa;*.sub;*.vtt");
            if (path != null) _vm.Playback.LoadSubtitleFile(path);
        }));
        return entries;
    }

    /// <summary>The settings card, a divider, then the channels watched recently.</summary>
    private async Task LoadCardsAsync()
    {
        var ticket = ++_cardTicket;
        if (_vm.Playback.Current?.Kind != PlaybackKind.Live || !RecentOn) { _cards.Children.Clear(); return; }
        var recent = await Service<UserDataRepository>().GetRecentChannelsAsync(12);
        var guide = Service<EpgRepository>();
        var rows = new List<(Channel Channel, string Now)>();
        foreach (var channel in recent)
        {
            var (now, _) = await guide.NowNextAsync(channel.Id, DateTimeOffset.UtcNow);
            rows.Add((channel, now?.Title ?? ""));
        }
        if (ticket != _cardTicket) return;
        _cards.Children.Clear();

        if (rows.Count > 0) _cards.Children.Add(Tv.Muted("Recent", 10).With(v: VerticalAlignment.Center, margin: new Thickness(0, 0, 10, 0)));
        foreach (var (channel, now) in rows)
        {
            var text = Tv.Column(Tv.Text($"{_vm!.Playback.NumberOf(channel)}  {channel.DisplayName}".Trim(), 10, FontWeight.SemiBold), Tv.Text(now, 9, opacity: 0.75));
            text.VerticalAlignment = VerticalAlignment.Center;
            var logo = LogoImage.For(ChannelLogos.For(channel), 120).With(width: 24, height: 17, margin: new Thickness(0, 0, 6, 0));
            var content = new DockPanel();
            DockPanel.SetDock(logo, Dock.Left);
            content.Children.Add(logo);
            content.Children.Add(text);
            var picked = channel;
            _cards.Children.Add(Card(content, 136, () => _ = Service<PlaybackService>().PlayChannelAsync(picked)));
        }
    }

    /// <summary>Hovering lights a button by giving it the keys' highlight; moving off puts the light out again.</summary>
    private void LetGo(object? sender, PointerEventArgs e)
    {
        if (sender is Control { IsFocused: true }) Focus();
    }

    private Button Card(Control content, double width, Action click)
    {
        var card = Tv.Button("item", content, click, new Thickness(0, 0, 10, 0));
        card.Classes.Add("card");
        Tv.HoverFocus(card);
        card.PointerExited += LetGo;
        card.Width = width;
        card.Height = 34;
        card.Padding = new Thickness(6, 2);
        card.CornerRadius = new CornerRadius(6);
        return card;
    }
}
