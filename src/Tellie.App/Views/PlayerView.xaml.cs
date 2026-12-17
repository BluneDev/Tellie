using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Tellie.App.Controls;
using Tellie.App.Infrastructure;
using Tellie.App.Services;
using Tellie.App.ViewModels;
using Tellie.Core.Models;
using Tellie.Core.Settings;
using Tellie.Data;
using Microsoft.Extensions.DependencyInjection;

namespace Tellie.App.Views;

/// <summary>The full screen player and its overlay.</summary>
public partial class PlayerView : UserControl
{
    private PlayerViewModel? _vm;
    private readonly DispatcherTimer _hide = new() { Interval = TimeSpan.FromSeconds(5) };
    private readonly DispatcherTimer _zapHide = new() { Interval = TimeSpan.FromSeconds(4) };
    private readonly DispatcherTimer _refresh = new() { Interval = TimeSpan.FromSeconds(15) };
    private bool _shown, _active;
    private Point _lastPointer;
    private int _cardTicket, _infoTicket;
    private Button? _playButton, _muteButton, _recordButton;

    private static T Service<T>() where T : notnull => App.Services.GetRequiredService<T>();

    public PlayerView()
    {
        InitializeComponent();
        _hide.Tick += (_, _) => { if (_vm is { IsPaused: false, HasContent: true } && !TvMenu.IsOpen) Hide(); };
        _zapHide.Tick += (_, _) => { _zapHide.Stop(); Motion.Hide(Zap); };
        _refresh.Tick += (_, _) => { if (_shown) _ = UpdateInfoAsync(); };
        DataContextChanged += (_, _) => Attach(DataContext as PlayerViewModel);
        MouseMove += OnMouseMoved;
        MouseLeftButtonDown += OnClick;
        BackButton.Click += (_, _) => _vm?.CloseCommand.Execute(null);
        Seek.MouseLeftButtonDown += (_, e) =>
        {
            if (_vm is { CanSeek: true, LengthMs: > 0 }) _vm.SeekTo((long)(_vm.LengthMs * e.GetPosition(Seek).X / Math.Max(1, Seek.ActualWidth)));
            e.Handled = true;
        };
        SizeChanged += (_, _) => UpdatePosition();
    }

    private void Attach(PlayerViewModel? vm)
    {
        if (vm == null || _vm != null) return;
        _vm = vm;
        EngineProblem.Text = vm.Playback.Available ? "" : vm.Playback.EngineError;
        vm.PropertyChanged += OnVmChanged;
        vm.Playback.NowPlayingChanged += np => Dispatcher.BeginInvoke(() => OnNowPlaying(np));
        BuildControls();
    }

    // ---- Showing and hiding -----------------------------------------------------------------------------------

    public void Activate()
    {
        _active = true;
        _refresh.Start();
        Zap.Visibility = Visibility.Collapsed;
        Dispatcher.BeginInvoke(() => Show(), DispatcherPriority.Loaded);
    }

    public void Deactivate()
    {
        _active = false;
        _refresh.Stop(); _hide.Stop(); _zapHide.Stop();
        _shown = false;
        Cursor = Cursors.Arrow;
    }

    /// <summary>Brings the controls up, with the volume slider out. For screenshots.</summary>
    internal void Peek()
    {
        Show();
        if (!_volumeOpen) ToggleVolume();
    }

    private void Show()
    {
        if (_vm == null) return;
        var was = _shown;
        _shown = true;
        Motion.Show(Chrome);
        Zap.Visibility = Visibility.Collapsed;
        Cursor = Cursors.Arrow;
        _hide.Stop(); _hide.Start();
        if (was) return;
        BuildControls();
        _ = UpdateInfoAsync();
        _ = LoadCardsAsync();
        Tv.FocusLater(_playButton);
    }

    private void Hide()
    {
        _shown = false;
        _hide.Stop();
        Motion.Hide(Chrome);
        Cursor = Cursors.None;
        Focus();
    }

    private void OnMouseMoved(object sender, MouseEventArgs e)
    {
        var p = e.GetPosition(this);
        if ((p - _lastPointer).Length < 3) return;
        _lastPointer = p;
        Show();
    }

    private DateTime _lastClick;
    private void OnClick(object sender, MouseButtonEventArgs e)
    {
        // A double click on the picture switches between window and full screen.
        var now = DateTime.UtcNow;
        if ((now - _lastClick).TotalMilliseconds < 350) { _vm?.ToggleFullscreenCommand.Execute(null); _lastClick = default; }
        else { _lastClick = now; Show(); }
    }

    // ---- Keys ---------------------------------------------------------------------------------------------------

    public bool HandleKey(Key key, ModifierKeys mods)
    {
        if (_vm == null) return false;
        if (key is Key.Escape or Key.Back or Key.BrowserBack)
        {
            if (_shown && !_vm.IsPaused && _vm.HasContent) { Hide(); return true; }
            _vm.CloseCommand.Execute(null);
            return true;
        }
        if (key == Key.P && mods == ModifierKeys.None && _vm.HasContent) { PopOut(); return true; }
        if (key == Key.Enter && _vm.HasDigits) return _vm.HandleKey(key, mods);
        if (_shown)
        {
            _hide.Stop(); _hide.Start();
            // Arrows move between the buttons and cards while the overlay is up.
            if (key is Key.Left or Key.Right or Key.Up or Key.Down or Key.Enter or Key.Tab) return false;
            if (key == Key.Space && Keyboard.FocusedElement is Button) return false;
        }
        else
        {
            if (key == Key.Enter || _vm.IsLive && key is Key.Left or Key.Right) { Show(); return true; }
        }
        return _vm.HandleKey(key, mods);
    }

    // ---- Content --------------------------------------------------------------------------------------------------

    private void OnVmChanged(object? s, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(PlayerViewModel.Message):
                MessageText.Text = _vm!.Message;
                MessagePanel.Visibility = _vm.Message.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
                break;
            case nameof(PlayerViewModel.IsBuffering): Buffering.Visibility = _vm!.IsBuffering ? Visibility.Visible : Visibility.Collapsed; break;
            case nameof(PlayerViewModel.PositionMs) or nameof(PlayerViewModel.LengthMs) or nameof(PlayerViewModel.CanSeek): if (_shown) UpdatePosition(); break;
            case nameof(PlayerViewModel.IsPaused) or nameof(PlayerViewModel.Muted) or nameof(PlayerViewModel.IsRecording): RefreshButtons(); if (_vm!.IsPaused && _active) Show(); break;
        }
    }

    private void OnNowPlaying(NowPlaying? np)
    {
        if (!_active) return;
        if (_shown) { BuildControls(); _ = UpdateInfoAsync(); _ = LoadCardsAsync(); }
        else if (np is { Kind: PlaybackKind.Live }) _ = ShowZapAsync(np);
        else Show();
    }

    private async Task ShowZapAsync(NowPlaying np)
    {
        var channel = np.Channel;
        if (channel == null) return;
        ZapLogo.Address = ChannelLogos.For(channel);
        ZapName.Text = $"{channel.DisplayNumber}  {channel.DisplayName}".Trim();
        ZapNow.Text = ""; ZapNext.Text = "";
        Motion.Show(Zap);
        _zapHide.Stop(); _zapHide.Start();
        var (now, next) = await Service<EpgRepository>().NowNextAsync(channel.Id, DateTimeOffset.UtcNow);
        if (_vm?.Playback.Current?.Channel?.Id != channel.Id) return;
        ZapNow.Text = now == null ? "" : $"{now.StartTime.LocalDateTime:HH:mm} – {now.StopTime.LocalDateTime:HH:mm}  {now.Title}";
        ZapNext.Text = next == null ? "" : $"Next: {next.StartTime.LocalDateTime:HH:mm} {next.Title}";
    }

    private async Task UpdateInfoAsync()
    {
        if (_vm == null) return;
        var ticket = ++_infoTicket;
        var np = _vm.Playback.Current;
        ClockText.Text = DateTime.Now.ToString(Service<SettingsStore>().Current.Clock24h ? "HH:mm" : "h:mm tt");
        var live = np?.Kind == PlaybackKind.Live;
        Heading.Text = live ? Service<LiveTvViewModel>().SelectedCategory?.Name ?? "" : "";
        Logo.Address = np?.Logo;
        SeekRow.Visibility = live || np == null ? Visibility.Collapsed : Visibility.Visible;
        LiveLine.Visibility = live ? Visibility.Visible : Visibility.Collapsed;
        CardScroll.Visibility = live && RecentOn ? Visibility.Visible : Visibility.Collapsed;

        Programme? now = null, next = null;
        if (live && np!.Channel != null)
        {
            (now, next) = await Service<EpgRepository>().NowNextAsync(np.Channel.Id, DateTimeOffset.UtcNow);
            if (ticket != _infoTicket) return;
        }
        else now = np?.Programme;

        TimeRow.Children.Clear();
        ChannelRow.Children.Clear();
        Title.Text = live ? now?.Title ?? np!.Title : np?.Title ?? "Nothing is playing";
        Description.Text = now?.Desc ?? "";
        Next.Text = next == null ? "" : $"Next: {next.StartTime.LocalDateTime:HH:mm} {next.Title}";
        Next.Visibility = next == null ? Visibility.Collapsed : Visibility.Visible;

        var progress = 0.0;
        if (live && now != null)
        {
            var t = DateTimeOffset.UtcNow;
            progress = Math.Clamp((t - now.StartTime).TotalSeconds / Math.Max(1, (now.StopTime - now.StartTime).TotalSeconds), 0, 1);
            TimeRow.Children.Add(Tv.Text($"{now.StartTime.LocalDateTime:HH:mm} – {now.StopTime.LocalDateTime:HH:mm}", 13).With(v: VerticalAlignment.Center));
            var bar = new Grid { Width = 120, Height = 3, Margin = new Thickness(10, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center };
            bar.Children.Add(new Border { Background = new SolidColorBrush(Color.FromArgb(0x33, 255, 255, 255)) });
            bar.Children.Add(new Border { Background = Brushes.White, Width = 120 * progress, HorizontalAlignment = HorizontalAlignment.Left });
            TimeRow.Children.Add(bar);
            TimeRow.Children.Add(Tv.Text($"{Math.Max(0, (int)Math.Ceiling((now.StopTime - t).TotalMinutes))} min left", 13, opacity: 0.65));
        }
        else if (!live && np?.Subtitle != null) TimeRow.Children.Add(Tv.Text(np.Subtitle, 13));
        LiveFill.Width = Math.Max(0, ActualWidth * progress);

        if (np?.Channel is { } channel)
        {
            ChannelRow.Children.Add(Tv.Text($"{channel.DisplayNumber}  {channel.DisplayName}".Trim(), 14, FontWeights.Medium).With(margin: new Thickness(0, 0, 8, 0)));
            if (channel.HasCatchUp) ChannelRow.Children.Add(Tv.Text("catch-up", 11, opacity: 0.65).With(margin: new Thickness(0, 0, 8, 0), v: VerticalAlignment.Center));
            foreach (var badge in LiveTvView.Badges(channel.DisplayName, now)) ChannelRow.Children.Add(LiveTvView.Badge(badge));
        }
        UpdatePosition();
    }

    private void UpdatePosition()
    {
        if (_vm == null) return;
        var length = _vm.LengthMs;
        Position.Text = Time(_vm.PositionMs);
        Length.Text = length > 0 ? Time(length) : "";
        SeekFill.Width = length > 0 ? Math.Max(0, Seek.ActualWidth * Math.Clamp((double)_vm.PositionMs / length, 0, 1)) : 0;
    }

    private static string Time(long ms)
    {
        var t = TimeSpan.FromMilliseconds(Math.Max(0, ms));
        return t.TotalHours >= 1 ? $"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}" : $"{t.Minutes}:{t.Seconds:00}";
    }

    // ---- Buttons and cards -------------------------------------------------------------------------------------
    // The transport sits in the middle, sound and picture to the right, the rest to the left.

    private static readonly Brush Red = Fill(0xD6, 0x33, 0x4C), Green = Fill(0x1E, 0x8E, 0x5A),
        Blue = Fill(0x2F, 0x6F, 0xD6), Purple = Fill(0x7C, 0x4D, 0xD6);

    private static Brush Fill(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }

    private const double ButtonSize = 38;

    // The white highlight of the chosen button is drawn over its colour, so it still shows.
    private Button Control(Panel row, object content, string tip, Action click, Brush? colour = null)
    {
        var button = Tv.Button("TvButton", content, () => { click(); _hide.Stop(); _hide.Start(); });
        button.ToolTip = tip;
        button.Margin = new Thickness(3, 0, 3, 0);
        button.VerticalAlignment = VerticalAlignment.Center;
        button.Width = button.Height = ButtonSize; // all alike, whatever is on them
        button.Padding = new Thickness(0);
        button.HorizontalContentAlignment = HorizontalAlignment.Center;
        button.VerticalContentAlignment = VerticalAlignment.Center;
        if (colour != null) button.Background = colour;
        row.Children.Add(button);
        return button;
    }

    /// <summary>The circling arrow with the number of seconds beside it.</summary>
    private static StackPanel Skip(string icon) =>
        Tv.Row(Tv.Icon(icon, 12), new TextBlock { Text = "10", FontSize = 10, FontWeight = FontWeights.Bold, Margin = new Thickness(3, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center });

    private void BuildControls()
    {
        if (_vm == null) return;
        var vm = _vm;
        var live = vm.Playback.Current?.Kind == PlaybackKind.Live;
        var focused = AllButtons().FindIndex(b => b.IsKeyboardFocused);
        LeftRow.Children.Clear(); CentreRow.Children.Clear(); RightRow.Children.Clear();

        _recordButton = live ? Control(LeftRow, RecordDot(false), "Record this channel", () => vm.RecordNowCommand.Execute(null)) : null;

        // Pause sits in the middle of the window: the gap after Forward is as wide as Stop and its spacing before Back.
        var stop = Control(CentreRow, Tv.Icon(Icons.Stop, 13), "Stop", () => vm.StopCommand.Execute(null), Red);
        stop.Margin = new Thickness(3, 0, StopGap, 0);
        Control(CentreRow, Skip(Icons.Back10), "Back 10 seconds", () => vm.SeekBackCommand.Execute(null), Blue);
        _playButton = Control(CentreRow, Tv.Icon(Icons.Pause, 14), "Pause or play (Space)", () => vm.PlayPauseCommand.Execute(null), Green);
        Control(CentreRow, Skip(Icons.Forward), "Forward 10 seconds", () => vm.SeekForwardCommand.Execute(null), Blue);

        CentreRow.Children.Add(new Border { Width = ButtonSize + 3 + StopGap });

        Control(RightRow, Tv.Icon(Icons.PopOut, 13), "Pop-out window (P)", PopOut);
        Control(RightRow, Tv.Icon(Icons.Fullscreen, 13), "Full screen (F)", () => vm.ToggleFullscreenCommand.Execute(null));
        _muteButton = Control(RightRow, Tv.Icon(Icons.Volume, 13), "Volume (M mutes)", ToggleVolume, Purple);
        AddVolumePopup(vm);
        Control(RightRow, Tv.Icon(Icons.More, 14), "Subtitles, audio, picture shape and more", ShowMoreMenu);

        RefreshButtons();
        var all = AllButtons();
        if (focused >= 0 && focused < all.Count) Tv.FocusLater(all[focused]);
    }

    private const double StopGap = 14;

    private List<Button> AllButtons() =>
        LeftRow.Children.OfType<Button>().Concat(CentreRow.Children.OfType<Button>()).Concat(RightRow.Children.OfType<Button>()).ToList();

    private void RefreshButtons()
    {
        if (_vm == null) return;
        if (_playButton != null) _playButton.Content = Tv.Icon(_vm.IsPaused ? Icons.Play : Icons.Pause, 14);
        if (_muteButton != null) _muteButton.Content = Tv.Icon(_vm.Muted ? Icons.Muted : Icons.Volume, 13);
        if (_recordButton != null)
        {
            // A red dot to start; a white dot on red while it records.
            _recordButton.Content = RecordDot(_vm.IsRecording);
            _recordButton.ToolTip = _vm.IsRecording ? "Stop recording" : "Record this channel";
            if (_vm.IsRecording) _recordButton.Background = Red;
            else _recordButton.ClearValue(BackgroundProperty);
        }
        if (_slider != null && !_slider.IsKeyboardFocusWithin && !_slider.IsMouseCaptureWithin)
        {
            _settingSlider = true;
            _slider.Value = _vm.Muted ? 0 : _vm.Volume;
            _settingSlider = false;
        }
    }

    // ---- Volume ------------------------------------------------------------------------------------------------

    private static readonly Brush VolumeBack = Fill(0x1C, 0x1A, 0x24);

    private Slider? _slider;
    private Border? _volumePanel;
    private bool _volumeOpen, _settingSlider;

    /// <summary>The slider stands above the volume button, taking no room in the row.</summary>
    private void AddVolumePopup(PlayerViewModel vm)
    {
        var slider = new Slider
        {
            Style = (Style)Resources["VolumeSlider"], Orientation = Orientation.Vertical, Minimum = 0, Maximum = 200, Height = 120,
            SmallChange = 5, LargeChange = 10, Value = vm.Muted ? 0 : vm.Volume, IsMoveToPointEnabled = true,
            HorizontalAlignment = HorizontalAlignment.Center,
        };
        slider.ValueChanged += (_, e) =>
        {
            if (_settingSlider) return;
            vm.Muted = false;
            vm.Volume = (int)Math.Round(e.NewValue);
            _hide.Stop(); _hide.Start();
        };
        _slider = slider;
        _volumePanel = new Border
        {
            Width = ButtonSize, Padding = new Thickness(0, 10, 0, 10), CornerRadius = new CornerRadius(10),
            Background = VolumeBack, Child = slider, Visibility = _volumeOpen ? Visibility.Visible : Visibility.Collapsed,
        };
        // A canvas has no size of its own, so what hangs above it does not push the row about.
        var above = new Canvas { Width = 0, Height = ButtonSize, VerticalAlignment = VerticalAlignment.Center };
        Canvas.SetLeft(_volumePanel, -(ButtonSize + 3));
        Canvas.SetBottom(_volumePanel, ButtonSize + 8);
        above.Children.Add(_volumePanel);
        RightRow.Children.Add(above);
    }

    private void ToggleVolume()
    {
        if (_slider == null || _volumePanel == null) return;
        _volumeOpen = !_volumeOpen;
        _volumePanel.Visibility = _volumeOpen ? Visibility.Visible : Visibility.Collapsed;
        if (_volumeOpen) Tv.FocusLater(_slider);
    }

    private static bool RecentOn => Service<SettingsStore>().Current.PlayerRecent;

    private void ToggleRecent()
    {
        Service<SettingsStore>().Update(s => s.PlayerRecent = !s.PlayerRecent);
        BuildControls();
        _ = UpdateInfoAsync();
        _ = LoadCardsAsync();
    }

    private void PopOut() => (Window.GetWindow(this) as ShellWindow)?.PopOut();

    private static System.Windows.Shapes.Ellipse RecordDot(bool recording) =>
        new() { Width = 14, Height = 14, Fill = recording ? Brushes.White : Red };

    /// <summary>What is used now and then, behind the three dots.</summary>
    internal void ShowMoreMenu()
    {
        if (_vm == null) return;
        var entries = new List<MenuEntry>
        {
            new("Subtitles", Sub: SubtitleEntries),
            new("Audio", Sub: AudioEntries),
            new("Picture shape", Sub: AspectEntries),
        };
        if (_vm.Playback.Current?.Kind == PlaybackKind.Live)
            entries.Add(new MenuEntry(RecentOn ? "Hide recent channels" : "Show recent channels", ToggleRecent));
        TvMenu.Show("More", entries);
    }

    private List<MenuEntry> AudioEntries()
    {
        var vm = _vm!;
        var current = vm.Engine.CurrentAudioTrack;
        var entries = vm.Engine.AudioTracks
            .Select(t => new MenuEntry(t.Name, () => vm.Engine.SetAudioTrack(t.Id), Ticked: t.Id == current, Current: t.Id == current)).ToList();
        entries.Add(new MenuEntry("Audio earlier  (−50 ms)   [", () => vm.ChangeAudioDelay(-50)));
        entries.Add(new MenuEntry("Audio later  (+50 ms)   ]", () => vm.ChangeAudioDelay(+50)));
        return entries;
    }

    private List<MenuEntry> AspectEntries()
    {
        var vm = _vm!;
        var current = Service<SettingsStore>().Current.VideoAspect;
        return Enum.GetValues<VideoAspect>()
            .Select(a => new MenuEntry(PlayerViewModel.AspectName(a), () => vm.SetAspect(a), Ticked: a == current, Current: a == current)).ToList();
    }

    private List<MenuEntry> SubtitleEntries()
    {
        var vm = _vm!;
        var current = vm.Engine.CurrentSubtitleTrack;
        var entries = vm.Engine.SubtitleTracks
            .Select(t => new MenuEntry(t.Id < 0 ? "Off" : t.Name, () => vm.Engine.SetSubtitleTrack(t.Id), Ticked: t.Id == current, Current: t.Id == current)).ToList();
        entries.Add(new MenuEntry("Load subtitle file…", () =>
        {
            var path = Dialogs.OpenFile("Subtitle file", "Subtitles (*.srt;*.ass;*.ssa;*.sub;*.vtt)|*.srt;*.ass;*.ssa;*.sub;*.vtt");
            if (path != null) vm.Engine.AddSubtitleFile(path);
        }));
        return entries;
    }

    /// <summary>The settings card, a divider, then the channels watched recently.</summary>
    private async Task LoadCardsAsync()
    {
        var ticket = ++_cardTicket;
        if (_vm?.Playback.Current?.Kind != PlaybackKind.Live || !RecentOn) { Cards.Children.Clear(); return; }
        var recent = await Service<UserDataRepository>().GetRecentChannelsAsync(12);
        var guide = Service<EpgRepository>();
        var rows = new List<(Channel Channel, string Now)>();
        foreach (var channel in recent)
        {
            var (now, _) = await guide.NowNextAsync(channel.Id, DateTimeOffset.UtcNow);
            rows.Add((channel, now?.Title ?? ""));
        }
        if (ticket != _cardTicket) return;
        Cards.Children.Clear();

        var settings = Card(Tv.Icon(Icons.Settings, 18).With(h: HorizontalAlignment.Center), 40, () => Service<IPlayerHost>().Navigate("settings"));
        Cards.Children.Add(settings);
        Cards.Children.Add(new Border { Width = 1, Background = new SolidColorBrush(Color.FromArgb(0x4D, 255, 255, 255)), Margin = new Thickness(0, 6, 10, 6) });
        foreach (var (channel, now) in rows)
        {
            var text = Tv.Column(Tv.Text($"{channel.DisplayNumber}  {channel.DisplayName}".Trim(), 11, FontWeights.SemiBold),
                new TextBlock { Text = now, FontSize = 10, Opacity = 0.75, TextTrimming = TextTrimming.CharacterEllipsis });
            text.VerticalAlignment = VerticalAlignment.Center;
            var logo = LogoImage.For(ChannelLogos.For(channel), 120).With(width: 30, height: 22, margin: new Thickness(0, 0, 6, 0));
            var content = new DockPanel();
            DockPanel.SetDock(logo, Dock.Left);
            content.Children.Add(logo);
            content.Children.Add(text);
            var picked = channel;
            Cards.Children.Add(Card(content, 150, () => _ = Service<PlaybackService>().PlayChannelAsync(picked)));
        }
    }

    private static Button Card(UIElement content, double width, Action click)
    {
        var card = Tv.Button("TvItem", content, click, new Thickness(0, 0, 10, 0));
        card.Width = width;
        card.Padding = new Thickness(6, 4, 6, 4);
        card.Background = new SolidColorBrush(Color.FromArgb(0x33, 255, 255, 255));
        Tv.SetRadius(card, new CornerRadius(6));
        return card;
    }
}
