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
        ZapLogo.Address = channel.DisplayLogo;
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

    private Button Control(string icon, string tip, Action click)
    {
        var button = Tv.Button("TvButton", Tv.Icon(icon, 13), () => { click(); _hide.Stop(); _hide.Start(); });
        button.ToolTip = tip;
        button.Padding = new Thickness(11, 7, 11, 7);
        button.Margin = new Thickness(0, 0, 6, 0);
        ControlRow.Children.Add(button);
        return button;
    }

    private Button Control(string label, Action click)
    {
        var button = Tv.Button("TvButton", label, () => { click(); _hide.Stop(); _hide.Start(); });
        button.Margin = new Thickness(0, 0, 6, 0);
        ControlRow.Children.Add(button);
        return button;
    }

    private void BuildControls()
    {
        if (_vm == null) return;
        var vm = _vm;
        var live = vm.Playback.Current?.Kind == PlaybackKind.Live;
        var focused = ControlRow.Children.OfType<Button>().ToList().FindIndex(b => b.IsKeyboardFocused);
        ControlRow.Children.Clear();
        if (live) Control(Icons.Previous, "Previous channel (Page Down)", () => vm.PreviousChannelCommand.Execute(null));
        else Control(Icons.Back10, "Back 10 seconds (Left)", () => vm.SeekBackCommand.Execute(null));
        _playButton = Control(Icons.Pause, "Pause or play (Space)", () => vm.PlayPauseCommand.Execute(null));
        if (live) Control(Icons.Next, "Next channel (Page Up)", () => vm.NextChannelCommand.Execute(null));
        else Control(Icons.Forward, "Forward 30 seconds (Right)", () => vm.SeekForwardCommand.Execute(null));
        Control(Icons.Stop, "Stop", () => vm.StopCommand.Execute(null));
        _muteButton = Control(Icons.Volume, "Mute (M)", () => vm.ToggleMuteCommand.Execute(null));
        Control("−", () => vm.VolumeDownCommand.Execute(null)).ToolTip = "Quieter";
        Control("+", () => vm.VolumeUpCommand.Execute(null)).ToolTip = "Louder";
        Control("Audio", ShowAudioMenu);
        Control("Subtitles", ShowSubtitleMenu);
        Control("Aspect", vm.CycleAspect);
        _recordButton = live ? Control("Record", () => vm.RecordNowCommand.Execute(null)) : null;
        if (live) Control(RecentOn ? "Hide recent" : "Show recent", ToggleRecent);
        Control(Icons.PopOut, "Pop-out window (P)", PopOut);
        Control(Icons.Camera, "Save a picture (Ctrl+S)", () => vm.SnapshotCommand.Execute(null));
        Control(Icons.Fullscreen, "Full screen (F)", () => vm.ToggleFullscreenCommand.Execute(null));
        RefreshButtons();
        if (focused >= 0 && focused < ControlRow.Children.Count) Tv.FocusLater((Button)ControlRow.Children[focused]);
    }

    private void RefreshButtons()
    {
        if (_vm == null) return;
        if (_playButton != null) _playButton.Content = Tv.Icon(_vm.IsPaused ? Icons.Play : Icons.Pause, 13);
        if (_muteButton != null) _muteButton.Content = Tv.Icon(_vm.Muted ? Icons.Muted : Icons.Volume, 13);
        if (_recordButton != null) _recordButton.Content = _vm.IsRecording ? "Stop recording" : "Record";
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

    private void ShowAudioMenu()
    {
        if (_vm == null) return;
        var vm = _vm;
        var current = vm.Engine.CurrentAudioTrack;
        var entries = vm.Engine.AudioTracks
            .Select(t => new MenuEntry(t.Name, () => vm.Engine.SetAudioTrack(t.Id), Ticked: t.Id == current, Current: t.Id == current)).ToList();
        entries.Add(new MenuEntry("Audio earlier  (−50 ms)   [", () => vm.ChangeAudioDelay(-50)));
        entries.Add(new MenuEntry("Audio later  (+50 ms)   ]", () => vm.ChangeAudioDelay(+50)));
        TvMenu.Show("Audio", entries);
    }

    private void ShowSubtitleMenu()
    {
        if (_vm == null) return;
        var vm = _vm;
        var current = vm.Engine.CurrentSubtitleTrack;
        var entries = vm.Engine.SubtitleTracks
            .Select(t => new MenuEntry(t.Id < 0 ? "Off" : t.Name, () => vm.Engine.SetSubtitleTrack(t.Id), Ticked: t.Id == current, Current: t.Id == current)).ToList();
        entries.Add(new MenuEntry("Load subtitle file…", () =>
        {
            var path = Dialogs.OpenFile("Subtitle file", "Subtitles (*.srt;*.ass;*.ssa;*.sub;*.vtt)|*.srt;*.ass;*.ssa;*.sub;*.vtt");
            if (path != null) vm.Engine.AddSubtitleFile(path);
        }));
        TvMenu.Show("Subtitles", entries);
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
            var logo = LogoImage.For(channel.DisplayLogo, 120).With(width: 30, height: 22, margin: new Thickness(0, 0, 6, 0));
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
