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
    private Button? _playButton, _muteButton, _recordButton, _liveButton;

    private static T Service<T>() where T : notnull => App.Services.GetRequiredService<T>();

    public PlayerView()
    {
        InitializeComponent();
        _hide.Tick += (_, _) => { if (_vm is { IsPaused: false, HasContent: true } && !TvMenu.IsOpen) Hide(); };
        _zapHide.Tick += (_, _) => { _zapHide.Stop(); Motion.Hide(Zap); };
        SetUpScoreboard();
        _refresh.Tick += (_, _) => { if (_shown) _ = UpdateInfoAsync(); };
        DataContextChanged += (_, _) => Attach(DataContext as PlayerViewModel);
        MouseMove += OnMouseMoved;
        PreviewMouseDown += OnPressOutsideVolume;
        MouseLeftButtonDown += OnClick;
        BackButton.Click += (_, _) => _vm?.CloseCommand.Execute(null);
        BackButton.MouseLeave += LetGo;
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
        ApplyScoreboard();
        Zap.Visibility = Visibility.Collapsed;
        Dispatcher.BeginInvoke(() => Show(), DispatcherPriority.Loaded);
    }

    public void Deactivate()
    {
        _active = false;
        _refresh.Stop(); _hide.Stop(); _zapHide.Stop();
        ApplyScoreboard(); // _active is off, so this hides it and stops its updates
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
        Motion.Reveal(Chrome);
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
        CloseVolume();
        _hide.Stop();
        CloseQuickGuide(restoreFocus: false);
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
        // One click on the picture brings the controls up or puts them away; a double click switches full screen.
        var now = DateTime.UtcNow;
        if ((now - _lastClick).TotalMilliseconds < 350) { _vm?.ToggleFullscreenCommand.Execute(null); _lastClick = default; return; }
        _lastClick = now;
        if (_shown) Hide(); else Show();
    }

    // ---- Quick guide: the category's channels, now and next, over the picture ----------------------------------------

    private bool _quickOpen;

    private async void OpenQuickGuide()
    {
        var vm = _vm;
        if (vm?.Playback.Current is not { Kind: PlaybackKind.Live, Channel: { } current }) return;
        var list = vm.Playback.ZapList;
        if (list.Count == 0) return;
        var epg = Service<EpgRepository>();
        const int Window = 7;
        var guide = new Dictionary<long, (Programme?, Programme?)>();
        foreach (var row in Tellie.Core.Channels.QuickGuideRows.Build(list, _ => (null, null), current.Id, Window))
            guide[row.Channel.Id] = await epg.NowNextAsync(row.Channel.Id, DateTimeOffset.UtcNow);
        var rows = Tellie.Core.Channels.QuickGuideRows.Build(list, id => guide.GetValueOrDefault(id), current.Id, Window);
        QuickRows.Children.Clear();
        Button? focus = null;
        foreach (var r in rows)
        {
            var row = r;
            var name = Tv.Text($"{(row.Channel.DisplayNumber is { } n ? n + "  " : "")}{row.Channel.DisplayName}", 14, FontWeights.SemiBold);
            name.TextTrimming = TextTrimming.CharacterEllipsis;
            var detail = Tv.Muted(row.NowTitle.Length == 0 ? "No guide" : row.NowTitle + (row.NextTitle.Length > 0 ? "   ›   " + row.NextTitle : ""), 12);
            detail.TextTrimming = TextTrimming.CharacterEllipsis;
            var button = Tv.Button("TvRow", Tv.Column(name, detail), () => { CloseQuickGuide(); _ = Service<PlaybackService>().PlayChannelAsync(row.Channel); });
            button.HorizontalContentAlignment = HorizontalAlignment.Left;
            button.Padding = new Thickness(14, 7, 14, 7);
            Tv.SetRadius(button, new CornerRadius(10));
            if (row.IsCurrent) { Tv.SetSelected(button, true); focus = button; }
            QuickRows.Children.Add(button);
        }
        KeyboardNavigation.SetDirectionalNavigation(QuickPanel, KeyboardNavigationMode.Contained);
        _quickOpen = true;
        Motion.Reveal(QuickPanel);
        _hide.Stop(); // stays up while it is in use; Back puts it away
        Tv.FocusLater(focus ?? QuickRows.Children.OfType<Button>().FirstOrDefault());
    }

    private void CloseQuickGuide(bool restoreFocus = true)
    {
        if (!_quickOpen) return;
        _quickOpen = false;
        Motion.Hide(QuickPanel);
        if (!restoreFocus) return;
        _hide.Stop(); _hide.Start();
        Tv.FocusLater(_playButton);
    }

    // ---- Keys ---------------------------------------------------------------------------------------------------

    public bool HandleKey(Key key, ModifierKeys mods)
    {
        if (_vm == null) return false;
        if (key is Key.Escape or Key.Back or Key.BrowserBack)
        {
            if (_quickOpen) { CloseQuickGuide(); return true; }
            if (_volumeOpen) { CloseVolume(); _muteButton?.Focus(); return true; }
            if (_shown && !_vm.IsPaused && _vm.HasContent) { Hide(); return true; }
            _vm.CloseCommand.Execute(null);
            return true;
        }
        if (key == Key.P && mods == ModifierKeys.None && _vm.HasContent) { PopOut(); return true; }
        if (key == Key.Enter && _vm.HasDigits) return _vm.HandleKey(key, mods);
        if (_shown)
        {
            _hide.Stop(); _hide.Start();
            // With nothing lit (the pointer moved off), the first press of an arrow brings the highlight back to Pause.
            if (IsKeyboardFocused && key is Key.Left or Key.Right or Key.Up or Key.Down or Key.Enter or Key.Tab) { _playButton?.Focus(); return true; }
            // Up from the buttons: the quick guide (live TV).
            if (key == Key.Up && !_quickOpen && _vm.IsLive && Service<SettingsStore>().Current.QuickGuideKeys && Keyboard.FocusedElement is Button fb && AllButtons().Contains(fb) && !Cards.Children.Contains(fb)) { OpenQuickGuide(); return true; }
            if (_quickOpen) { _hide.Stop(); return key is Key.Left or Key.Right ? true : false; }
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
            case nameof(PlayerViewModel.IsBuffering): ShowBuffering(_vm!.IsBuffering); break;
            case nameof(PlayerViewModel.PositionMs) or nameof(PlayerViewModel.LengthMs) or nameof(PlayerViewModel.CanSeek): if (_shown) UpdatePosition(); break;
            case nameof(PlayerViewModel.IsPaused) or nameof(PlayerViewModel.Muted) or nameof(PlayerViewModel.IsRecording) or nameof(PlayerViewModel.IsBehindLive): RefreshButtons(); if (_vm!.IsPaused && _active) Show(); break;
        }
    }

    private void OnNowPlaying(NowPlaying? np)
    {
        if (!_active) return;
        ApplyScoreboard();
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
        Motion.Reveal(Zap);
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
        var settings = Service<SettingsStore>().Current;
        var time = DateTime.Now.ToString(settings.Clock24h ? "HH:mm" : "h:mm tt");
        ClockText.Text = settings.PlayerClockCorner == PlayerClockCorner.BottomRight ? time : "";
        CornerClock.Visibility = settings.PlayerClockCorner == PlayerClockCorner.BottomRight ? Visibility.Collapsed : Visibility.Visible;
        CornerClock.Text = time;
        CornerClock.HorizontalAlignment = settings.PlayerClockCorner == PlayerClockCorner.TopRight ? HorizontalAlignment.Right : HorizontalAlignment.Left;
        CornerClock.Margin = settings.PlayerClockCorner == PlayerClockCorner.TopRight ? new Thickness(0, 30, 48, 0) : new Thickness(48, 70, 0, 0); // top left sits below Back
        var live = np?.Kind == PlaybackKind.Live;
        Heading.Text = live ? Service<LiveTvViewModel>().SelectedCategory?.Name ?? "" : "";
        // The same picture as the guide: the playlist's own logo is often pinched into a square.
        Logo.Address = live && np!.Channel != null ? ChannelLogos.For(np.Channel) ?? np.Logo : np?.Logo;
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

    // Every button has the same see-through background; red is only for recording.
    private static readonly Brush Red = Fill(0xD6, 0x33, 0x4C);

    private static Brush Fill(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }

    private const double ButtonSize = 32;

    private Button Control(Panel row, object content, string tip, Action click)
    {
        var button = Tv.Button("TvButton", content, () => { click(); _hide.Stop(); _hide.Start(); });
        button.ToolTip = tip;
        button.Margin = new Thickness(3, 0, 3, 0);
        button.VerticalAlignment = VerticalAlignment.Center;
        button.Width = button.Height = ButtonSize; // all alike, whatever is on them
        Tv.SetRadius(button, new CornerRadius(ButtonSize / 2)); // round, in either look
        button.Padding = new Thickness(0);
        button.HorizontalContentAlignment = HorizontalAlignment.Center;
        button.VerticalContentAlignment = VerticalAlignment.Center;
        button.MouseLeave += LetGo;
        row.Children.Add(button);
        return button;
    }

    private async Task ReturnToLive()
    {
        if (_vm == null) return;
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
        if (_vm == null) return;
        var vm = _vm;
        var live = vm.Playback.Current?.Kind == PlaybackKind.Live;
        var focused = AllButtons().FindIndex(b => b.IsKeyboardFocused);
        LeftRow.Children.Clear(); CentreRow.Children.Clear(); RightRow.Children.Clear();

        Control(LeftRow, Tv.Icon(Icons.More, 12), "Subtitles, audio, picture shape and more", ShowMoreMenu);
        _recordButton = live ? Control(LeftRow, RecordDot(false), "Record this channel", () => vm.RecordNowCommand.Execute(null)) : null;
        ScoreboardButton(LeftRow, live);
        if (live && Service<SettingsStore>().Current.QuickGuideKeys) Control(LeftRow, Tv.Text("☰", 14), "Channels, now and next (Up)", OpenQuickGuide);

        // Pause sits in the middle of the window: what follows Forward is as wide as Stop.
        Control(CentreRow, Tv.Icon(Icons.Stop, 11), "Stop", () => vm.StopCommand.Execute(null));
        Control(CentreRow, Tv.Icon(Icons.Back10, 12), $"Back {vm.Skip} seconds", () => vm.SeekBackCommand.Execute(null));
        _playButton = Control(CentreRow, Tv.Icon(Icons.Pause, 12), "Pause or play (Space)", () => vm.PlayPauseCommand.Execute(null));
        Control(CentreRow, Tv.Icon(Icons.Forward, 12), $"Forward {vm.Skip} seconds", () => vm.SeekForwardCommand.Execute(null));

        // The way back to live, on live TV only: not on a film, an episode or a recording.
        _liveButton = live
            ? Control(CentreRow, new TextBlock { Text = "LIVE", FontSize = 9, FontWeight = FontWeights.Bold }, "Back to live", () => _ = ReturnToLive())
            : null;
        if (_liveButton == null) CentreRow.Children.Add(new Border { Width = ButtonSize + 6 });

        Control(RightRow, Tv.Icon(Icons.PopOut, 11), "Pop-out window (P)", PopOut);
        _muteButton = Control(RightRow, Tv.Icon(Icons.Volume, 11), "Volume (M mutes)", ToggleVolume);
        AddVolumePopup(vm);
        Control(RightRow, Tv.Icon(Icons.Fullscreen, 11), "Full screen (F)", () => vm.ToggleFullscreenCommand.Execute(null));

        RefreshButtons();
        var all = AllButtons();
        if (focused >= 0 && focused < all.Count) Tv.FocusLater(all[focused]);
    }

    private List<Button> AllButtons() =>
        LeftRow.Children.OfType<Button>().Concat(CentreRow.Children.OfType<Button>()).Concat(RightRow.Children.OfType<Button>()).ToList();

    private void RefreshButtons()
    {
        if (_vm == null) return;
        if (_liveButton != null)
        {
            // Always there to be found: red when there is something to catch up, faint when already live.
            var live = _vm.Playback.Current?.Kind == PlaybackKind.Live;
            var behind = live && _vm.IsBehindLive;
            if (behind) _liveButton.Background = Red;
            else _liveButton.ClearValue(BackgroundProperty);
            _liveButton.Opacity = live && !behind ? 0.5 : 1;
            _liveButton.ToolTip = !live ? "Back to live TV" : behind ? "Back to live" : "Already live";
        }
        if (_playButton != null) _playButton.Content = Tv.Icon(_vm.IsPaused ? Icons.Play : Icons.Pause, 12);
        if (_muteButton != null) _muteButton.Content = Tv.Icon(_vm.Muted ? Icons.Muted : Icons.Volume, 11);
        if (_recordButton != null)
        {
            // A red dot to start; a white dot on red while it records.
            _recordButton.Content = RecordDot(_vm.IsRecording);
            _recordButton.ToolTip = _vm.IsRecording ? "Stop recording" : "Record this channel";
            if (_vm.IsRecording) _recordButton.Background = Red;
            else _recordButton.ClearValue(BackgroundProperty);
        }
        StyleScoreboardButton();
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
            Style = (Style)Resources["VolumeSlider"], Orientation = Orientation.Vertical, Minimum = 0, Maximum = 150, Height = 120,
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

    private void CloseVolume()
    {
        if (_volumeOpen) ToggleVolume();
    }

    internal bool VolumeOpen => _volumeOpen;

    /// <summary>A click anywhere else puts the volume slider away.</summary>
    private void OnPressOutsideVolume(object sender, MouseButtonEventArgs e)
    {
        if (!_volumeOpen) return;
        var onButton = false;
        for (var at = e.OriginalSource as DependencyObject; at != null && at != this; at = at is Visual ? VisualTreeHelper.GetParent(at) : LogicalTreeHelper.GetParent(at))
        {
            if (at == _volumePanel || at == _muteButton) return;
            onButton |= at is Button;
        }
        CloseVolume();
        if (onButton) return;
        e.Handled = true; // on the picture it only closes the slider; the bar stays,
        _hide.Stop(); _hide.Start(); // for as long again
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
        new() { Width = 12, Height = 12, Fill = recording ? Brushes.White : Red };

    /// <summary>What is used now and then, behind the three dots.</summary>
    internal void ShowMoreMenu()
    {
        if (_vm == null) return;
        var entries = new List<MenuEntry>
        {
            new("Subtitles", Sub: SubtitleEntries),
            new("Audio", Sub: AudioEntries),
            new("Picture shape", Sub: AspectEntries),
            new(_vm.SleepLabel is { } left ? $"Sleep timer ({left})" : "Sleep timer", Sub: SleepEntries),
        };
        if (_vm.Playback.Current?.Kind == PlaybackKind.Live)
            entries.Add(new MenuEntry(RecentOn ? "Hide recent channels" : "Show recent channels", ToggleRecent));
        TvMenu.Show("More", entries);
    }

    private System.Windows.Threading.DispatcherTimer? _bufferWait;

    /// <summary>"Loading…" only when the wait is a real one: a seek or skip buffers for a moment, and a label that flicks up for that looks poor.</summary>
    private void ShowBuffering(bool on)
    {
        _bufferWait?.Stop();
        if (!on) { Buffering.Visibility = Visibility.Collapsed; return; }
        _bufferWait = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1500) };
        _bufferWait.Tick += (_, _) => { _bufferWait?.Stop(); if (_vm?.IsBuffering == true) Buffering.Visibility = Visibility.Visible; };
        _bufferWait.Start();
    }

    private List<MenuEntry> SleepEntries()
    {
        var vm = _vm!;
        var entries = new[] { 15, 30, 45, 60, 90, 120 }
            .Select(m => new MenuEntry(m < 60 ? $"{m} minutes" : m == 60 ? "1 hour" : m == 90 ? "1 hour 30 minutes" : "2 hours", () => vm.SleepIn(m))).ToList();
        if (vm.SleepLabel != null) entries.Add(new MenuEntry("Off", () => vm.SleepIn(0)));
        return entries;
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

        var settings = Card(Tv.Icon(Icons.Settings, 13).With(h: HorizontalAlignment.Center), 32, () => Service<IPlayerHost>().Navigate("settings"));
        Cards.Children.Add(settings);
        Cards.Children.Add(new Border { Width = 1, Background = new SolidColorBrush(Color.FromArgb(0x4D, 255, 255, 255)), Margin = new Thickness(0, 6, 10, 6) });
        if (rows.Count > 0) Cards.Children.Add(Tv.Muted("Recent", 10).With(v: VerticalAlignment.Center, margin: new Thickness(0, 0, 10, 0)));
        foreach (var (channel, now) in rows)
        {
            var text = Tv.Column(Tv.Text($"{channel.DisplayNumber}  {channel.DisplayName}".Trim(), 10, FontWeights.SemiBold),
                new TextBlock { Text = now, FontSize = 9, Opacity = 0.75, TextTrimming = TextTrimming.CharacterEllipsis });
            text.VerticalAlignment = VerticalAlignment.Center;
            var logo = LogoImage.For(ChannelLogos.For(channel), 120).With(width: 24, height: 17, margin: new Thickness(0, 0, 6, 0));
            var content = new DockPanel();
            DockPanel.SetDock(logo, Dock.Left);
            content.Children.Add(logo);
            content.Children.Add(text);
            var picked = channel;
            Cards.Children.Add(Card(content, 136, () => _ = Service<PlaybackService>().PlayChannelAsync(picked)));
        }
    }

    /// <summary>Hovering lights a button by giving it the keys' highlight; moving off puts the light out again.</summary>
    private void LetGo(object sender, MouseEventArgs e)
    {
        if (sender is UIElement { IsKeyboardFocused: true }) Focus();
    }

    private Button Card(UIElement content, double width, Action click)
    {
        var card = Tv.Button("TvItem", content, click, new Thickness(0, 0, 10, 0));
        card.MouseLeave += LetGo;
        card.Width = width;
        card.Padding = new Thickness(6, 2, 6, 2);
        card.Background = new SolidColorBrush(Color.FromArgb(0x33, 255, 255, 255));
        Tv.SetRadius(card, new CornerRadius(6));
        return card;
    }
}
