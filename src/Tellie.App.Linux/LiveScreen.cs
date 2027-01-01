using System.Collections.Specialized;
using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using Microsoft.Extensions.DependencyInjection;
using Tellie.App.Controls;
using Tellie.App.Infrastructure;
using Tellie.App.Services;
using Tellie.App.ViewModels;
using Tellie.Core.Models;
using Tellie.Core.Recording;
using Tellie.Core.Settings;
using Tellie.Core.Video;
using Path = Avalonia.Controls.Shapes.Path;
using PlayerState = Tellie.Playback.PlayerState;

namespace Tellie.App.Linux;

/// <summary>The Live screen: what is on the focused programme, the picture, and the guide grid. As <c>LiveTvView</c> on Windows.</summary>
public sealed class LiveScreen : Panel, ITvPage
{
    private readonly LiveTvViewModel _vm;
    private readonly IServiceProvider _services;
    private readonly GuideControl _guide = new() { VerticalAlignment = VerticalAlignment.Stretch };
    private readonly DispatcherTimer _minute = new() { Interval = TimeSpan.FromSeconds(30) };
    private int _ticks;
    private bool _refill;

    private readonly Panel _preview = new() { Width = 530, Height = 300, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Cursor = new Cursor(StandardCursorType.Hand) };
    private readonly Border _pictureFade = new(), _pictureBottom = new();
    private readonly Rectangle _topShade = new() { Height = 96, VerticalAlignment = VerticalAlignment.Top, IsHitTestVisible = false };
    private readonly Ellipse _badgeDot = new() { Width = 5, Height = 5, Fill = new SolidColorBrush(Color.Parse("#FF3B3B")), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 5, 0) };
    private readonly TextBlock _badgeText = new() { Text = "LIVE", FontSize = 10, FontWeight = FontWeight.SemiBold, Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Center };
    private readonly Border _liveBadge = new() { HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, CornerRadius = new CornerRadius(10), Padding = new Thickness(7, 3), Background = new SolidColorBrush(Color.Parse("#59000000")) };
    internal bool BadgeShown => _liveBadge.IsVisible;
    private readonly Path _pauseIcon = new() { Width = 8, Height = 8, Stretch = Stretch.Uniform, Fill = Brushes.White, Opacity = 0.75, Data = Geometry.Parse(Icons.Pause) };
    private readonly Border _pauseButton = new() { Width = 18, Height = 14, Margin = new Thickness(5, 0, -3, 0), Cursor = new Cursor(StandardCursorType.Hand), Background = Brushes.Transparent, VerticalAlignment = VerticalAlignment.Center };

    private readonly StackPanel _hero = new() { Width = 575, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(24, 80, 0, 0) };
    private readonly Border _logoBox = new() { Width = 60, Height = 43, Margin = new Thickness(0, 0, 12, 0), Padding = new Thickness(4), CornerRadius = new CornerRadius(7) };
    private readonly LogoImage _heroLogo = new() { DecodeWidth = 200 };
    private readonly TextBlock _heroTitle = new() { FontSize = 31, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly WrapPanel _heroMeta = new() { Margin = new Thickness(0, 2, 0, 0), MinHeight = 17 };
    private readonly TextBlock _heroText = new() { FontSize = 14, LineHeight = 19, MinHeight = 38, MaxLines = 2, TextWrapping = TextWrapping.Wrap, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 1, 0, 0) };
    private readonly Panel _progressTrack = new() { Width = 210, Height = 2.5, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 9, 0, 0) };
    private readonly Rectangle _progressFill = new() { HorizontalAlignment = HorizontalAlignment.Left };

    private readonly StackPanel _categoryLine = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
    private readonly Button _categoryPill;
    private readonly TextBlock _hint = Tv.Muted("", 11);
    private readonly TextBlock _empty = new() { FontSize = 13, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, TextWrapping = TextWrapping.Wrap, MaxWidth = 560 };

    private readonly StackPanel _welcome = new() { IsVisible = false, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Width = 380 };
    private readonly Button _addButton;

    private readonly Panel _rail = new() { IsVisible = false };
    private readonly StackPanel _railItems = new();

    private PlaybackService Playback => _services.GetRequiredService<PlaybackService>();
    private T Service<T>() where T : notnull => _services.GetRequiredService<T>();

    public GuideControl Guide => _guide;

    public LiveScreen(LiveTvViewModel vm, IServiceProvider services)
    {
        _vm = vm; _services = services;

        // Picture: flush top right, feathered into the background on the left and at the bottom.
        var engine = services.GetRequiredService<Tellie.Playback.PlayerService>();
        _pictureBottom.Child = new VideoImage(engine);
        _pictureBottom.OpacityMask = Fade(new RelativePoint(0, 1, RelativeUnit.Relative), SoftRamp.Foot, 1, 1, 0);
        _pictureFade.Child = _pictureBottom;
        _pictureFade.OpacityMask = Fade(new RelativePoint(1, 0, RelativeUnit.Relative), 0, SoftRamp.Side, 0, 1);
        _topShade.Brush(Shape.FillProperty, "TvTopShade");
        _topShade.OpacityMask = Fade(new RelativePoint(1, 0, RelativeUnit.Relative), 0, SoftRamp.Side, 0, 1);
        _pauseButton.Child = _pauseIcon;
        ToolTip.SetTip(_pauseButton, "Pause");
        _pauseButton.PointerReleased += (_, e) => { e.Handled = true; PauseOrStop(); }; // handled: the picture below opens full screen
        _pauseButton.PointerEntered += (_, _) => _pauseIcon.Opacity = 1;
        _pauseButton.PointerExited += (_, _) => _pauseIcon.Opacity = 0.75;
        _liveBadge.Child = Tv.Row(_badgeDot, _badgeText, _pauseButton);
        _preview.Children.Add(_pictureFade); _preview.Children.Add(_topShade); _preview.Children.Add(_liveBadge);
        _preview.PointerReleased += (_, e) => { if (!e.Handled && Playback.Current != null) Service<IPlayerHost>().ShowFull(); };
        Children.Add(_preview);

        var titleRow = new DockPanel { Height = 47 };
        _logoBox.Brush(Border.BackgroundProperty, "TvLogoBack");
        _logoBox.Child = _heroLogo;
        DockPanel.SetDock(_logoBox, Dock.Left);
        titleRow.Children.Add(_logoBox); titleRow.Children.Add(_heroTitle);
        var track = new Rectangle(); track.Brush(Shape.FillProperty, "TvTrack");
        _progressFill.Brush(Shape.FillProperty, "TvText");
        _progressTrack.Children.Add(track); _progressTrack.Children.Add(_progressFill);
        foreach (var c in new Control[] { titleRow, _heroMeta, _heroText, _progressTrack }) _hero.Children.Add(c);
        Children.Add(_hero);

        _categoryPill = Tv.Button("item", "", OpenRail);
        _categoryPill.CornerRadius = new CornerRadius(10); _categoryPill.Padding = new Thickness(7, 2); _categoryPill.Margin = new Thickness(0); _categoryPill.FontSize = 11;
        _categoryPill.Classes.Add("celldim");
        _categoryPill.Focusable = false;
        _hint.VerticalAlignment = VerticalAlignment.Center; _hint.Margin = new Thickness(8, 0, 0, 0);
        _categoryLine.Children.Add(_categoryPill); _categoryLine.Children.Add(_hint);
        Children.Add(_categoryLine);
        _hero.SizeChanged += (_, _) => PlaceCategoryLine();
        _categoryLine.SizeChanged += (_, _) => PlaceCategoryLine();

        _guide.Margin = new Thickness(24, 240, 0, 12);
        Children.Add(_guide);
        _empty.Brush(TextBlock.ForegroundProperty, "TvMuted");
        Children.Add(_empty);

        _welcome.Children.Add(AppLogo.Follow(new Image { Height = 90, Margin = new Thickness(0, 0, 0, 14) }));
        _welcome.Children.Add(Tv.Text("Add a source", 22, FontWeight.SemiBold).With(h: HorizontalAlignment.Center));
        var about = Tv.Muted("An Xtream login, M3U address, Stalker portal, or a Jellyfin or Emby server. Tellie supplies no channels of its own.", 13);
        about.Margin = new Thickness(0, 8, 0, 16); about.TextWrapping = TextWrapping.Wrap; about.TextAlignment = TextAlignment.Center;
        _welcome.Children.Add(about);
        _addButton = Tv.Button("btn", "Add a source", () => Service<IPlayerHost>().Navigate("playlists"), new Thickness(0));
        _addButton.HorizontalAlignment = HorizontalAlignment.Center;
        var skip = Tv.Button("pill", "Not now", () => Service<IPlayerHost>().Navigate("movies"), new Thickness(0, 10, 0, 0));
        skip.HorizontalAlignment = HorizontalAlignment.Center;
        _welcome.Children.Add(_addButton); _welcome.Children.Add(skip);
        Children.Add(_welcome);

        BuildRail();

        _guide.Load = vm.ProgrammesAsync;
        _guide.Activated += (c, p) => _ = OnActivatedAsync(c, p);
        _guide.MenuRequested += ShowChannelMenu;
        _guide.CursorChanged += UpdateHero;
        _guide.LeftEdge += OpenRail;
        _guide.TopEdge += () => Window?.AbovePage();
        _guide.MayReorder = () => _vm.MayReorderChannels();
        _guide.Reordered += list => _ = _vm.ReorderChannelsAsync(list);
        SizeChanged += (_, _) => Arrange();
        _minute.Tick += (_, _) =>
        {
            _guide.Tick(); UpdateHero();
            if (++_ticks % 20 == 0) { _guide.Reload(); _ = LoadMarksAsync(); }
        };
        AttachedToVisualTree += (_, _) => { _minute.Start(); Arrange(); Refill(); _guide.Reload(); _ = LoadMarksAsync(); };
        DetachedFromVisualTree += (_, _) => _minute.Stop();

        vm.Channels.CollectionChanged += OnChannelsChanged;
        vm.PropertyChanged += (_, e) => Ui.Post(() => OnVmChanged(e));
        Playback.NowPlayingChanged += _ => Ui.Post(() => { UpdateState(); _guide.InvalidateVisual(); });
        Playback.StateChanged += _ => Ui.Post(UpdatePauseButton);
        Service<RecordingService>().Changed += () => Ui.Post(() => _ = LoadMarksAsync());
        Service<ChannelIndex>().GuideChanged += () => Ui.Post(() => { _guide.Reload(); _ = LoadMarksAsync(); });
        Service<SettingsStore>().Changed += _ => Ui.Post(() => { Arrange(); UpdateState(); });
        Refill();
    }

    /// <summary>A soft fade (<see cref="SoftRamp"/>) from the top left towards <paramref name="to"/>, for a picture's edges.</summary>
    internal static LinearGradientBrush Fade(RelativePoint to, double from, double until, double alphaFrom, double alphaTo)
    {
        var b = new LinearGradientBrush { StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative), EndPoint = to };
        foreach (var (at, alpha) in SoftRamp.Stops(from, until, alphaFrom, alphaTo)) b.GradientStops.Add(new GradientStop(Color.FromArgb((byte)Math.Round(alpha * 255), 0, 0, 0), at));
        return b;
    }

    private MainWindow? Window => TopLevel.GetTopLevel(this) as MainWindow;

    private void OnChannelsChanged(object? s, NotifyCollectionChangedEventArgs e)
    {
        if (_refill) return;
        _refill = true;
        Dispatcher.UIThread.Post(Refill, DispatcherPriority.Background);
    }

    private void Refill()
    {
        _refill = false;
        var list = _vm.Channels.ToList();
        foreach (var item in list) { item.PropertyChanged -= OnItemChanged; item.PropertyChanged += OnItemChanged; }
        var first = _guide.Channel == null;
        _guide.SetChannels(list);
        var playing = Playback.Current?.Channel?.Id ?? _vm.SelectedChannel?.Id;
        if (first && playing != null) _guide.SelectChannel(playing.Value);
        UpdateState();
        UpdateHero();
    }

    private void OnItemChanged(object? s, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(ChannelItem.IsPlaying) or nameof(ChannelItem.IsFavourite)) _guide.InvalidateVisual();
    }

    private void OnVmChanged(PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(LiveTvViewModel.SelectedChannel) when _vm.SelectedChannel is { } c && c.Id != _guide.Channel?.Id: _guide.SelectChannel(c.Id); break;
            case nameof(LiveTvViewModel.SelectedCategory) or nameof(LiveTvViewModel.Loading) or nameof(LiveTvViewModel.EmptyText) or nameof(LiveTvViewModel.NoPlaylists):
                UpdateState(); break;
        }
    }

    /// <summary>Grid top follows the number of rows, as in the original.</summary>
    private void Arrange()
    {
        var settings = Service<SettingsStore>().Current;
        _guide.ShowNumbers = settings.ShowChannelNumbers;
        _guide.ChannelColumn = GuideColumn.For(settings.NameWidth);
        _guide.WrapRows = settings.WrapChannelList;
        _guide.Rows = settings.GuideRows;
        _guide.Modern = settings.ModernLayout;
        var top = PictureCard.GuideTop(settings.GuideRows, Bounds.Height);
        ArrangePicture(settings.ModernLayout, top);
        _guide.Margin = new Thickness(24, top, 0, 12);
        PlaceCategoryLine();
        _empty.Margin = new Thickness(24, top + 40, 24, 0);
        _guide.InvalidateVisual();
    }

    /// <summary>The picture: flush and faded into the background as in the original, or (trial look) a rounded card clear of the text.</summary>
    /// <summary>The category and its hint sit midway between the progress line above and the guide's day below, so the two gaps match.</summary>
    private void PlaceCategoryLine()
    {
        var above = _hero.Margin.Top + _hero.Bounds.Height;   // the progress line is the last thing in it
        var below = _guide.Margin.Top + 8;                    // where the letters of "Today" begin
        var line = _categoryLine.Bounds.Height;
        var y = _hero.Bounds.Height > 0 && line > 0 ? Math.Round((above + below - line) / 2) : _guide.Margin.Top - 20;
        if (_categoryLine.Margin.Top != y) _categoryLine.Margin = new Thickness(24, y, 0, 0);
    }

    internal Control PreviewBox => _preview;

    private void ArrangePicture(bool card, double guideTop)
    {
        var (wide, high) = card ? PictureCard.Size(Service<SettingsStore>().Current.GuideRows, Bounds.Height) : (PictureCard.FlushWidth, PictureCard.FlushHeight);
        _preview.Width = wide;
        _preview.Height = high;
        _preview.Margin = card ? new Thickness(0, 38, 14, 0) : new Thickness(0);
        _preview.Clip = card ? new RectangleGeometry(new Rect(0, 0, _preview.Width, high), 12, 12) : null;
        if (card) { _pictureFade.OpacityMask = null; _pictureBottom.OpacityMask = null; }
        _liveBadge.Margin = card ? new Thickness(0, 9, 9, 0) : new Thickness(0, 52, 45, 0);
        _topShade.IsVisible = !card;
        _hero.Width = card && Bounds.Width > 0 ? Math.Clamp(Bounds.Width - _preview.Width - 14 - 24 - 16, 360, 575) : 575;
    }

    /// <summary>The badge's button: pause, or play when paused; a channel that cannot be paused gets Stop instead, and so does a film or an episode.</summary>
    private void PauseOrStop()
    {
        if (Playback.IsOnDemand) { Playback.Stop(); return; }
        if (Playback.Current is not { Kind: PlaybackKind.Live }) return;
        if (Playback.State == PlayerState.Paused || Playback.Engine.CanPause) Playback.Engine.TogglePause();
        else Playback.Stop();
        UpdatePauseButton();
    }

    private void UpdatePauseButton()
    {
        if (Playback.Current == null) return;
        var paused = !Playback.IsOnDemand && Playback.State == PlayerState.Paused;
        var canPause = !Playback.IsOnDemand && Playback.Engine.CanPause;
        _pauseIcon.Data = Geometry.Parse(paused ? Icons.Play : canPause ? Icons.Pause : Icons.Stop);
        ToolTip.SetTip(_pauseButton, paused ? "Play" : canPause ? "Pause" : "Stop");
    }

    private void UpdateState()
    {
        UpdatePauseButton();
        var none = _vm.NoPlaylists;
        _welcome.IsVisible = none;
        _guide.IsVisible = _categoryLine.IsVisible = _hero.IsVisible = !none;
        _categoryPill.Content = "◀ " + (_vm.SelectedCategory?.Name ?? "Categories");
        var hints = Service<SettingsStore>().Current.ShowNavHints;
        _hint.Text = (hints ? "Hold left for categories  |  Hold right to jump to top" : "") + (_vm.Loading ? (hints ? "  |  " : "") + "Loading…" : "");
        _empty.Text = none || _vm.Loading || _vm.Channels.Count > 0 ? "" : _vm.EmptyText;
        var kind = Playback.Current?.Kind;
        _liveBadge.IsVisible = kind == PlaybackKind.Live; // a film or an episode has its pill beside the clock, as on every page
        _preview.IsVisible = Playback.Current != null;
    }

    private async Task LoadMarksAsync()
    {
        var (reminders, recordings) = await _vm.MarksAsync();
        Ui.Post(() =>
        {
            _guide.Reminders.Clear();
            foreach (var r in reminders) _guide.Reminders.Add(r);
            _guide.Recordings = recordings;
            _guide.InvalidateVisual();
        });
    }

    // ---- Hero ----------------------------------------------------------------------------------------------

    private void UpdateHero()
    {
        var channel = _guide.Channel;
        var programme = _guide.Programme;
        // With the pointer away no row is highlighted, so the panel shows what is playing rather than the last row the mouse crossed.
        if (_guide.PointerAway && _vm.Channels.FirstOrDefault(c => c.IsPlaying) is { } playing)
        {
            channel = playing;
            programme = _guide.OnNow(playing);
        }
        _heroMeta.Children.Clear();
        if (channel == null) { _heroTitle.Text = ""; _heroText.Text = ""; _heroLogo.Address = null; _logoBox.IsVisible = false; _progressTrack.Opacity = 0; return; }

        _logoBox.IsVisible = channel.Logo != null;
        if (_heroLogo.Address != channel.Logo) _heroLogo.Address = channel.Logo;

        if (programme == null)
        {
            _heroTitle.Text = channel.Name;
            _heroMeta.Children.Add(Tv.Text(channel.Name, 13, FontWeight.SemiBold));
            _heroText.Text = "No guide information";
            _progressTrack.Opacity = 0;
            return;
        }

        var now = DateTimeOffset.UtcNow;
        var start = programme.StartTime.LocalDateTime;
        var minutes = Math.Max(1, (int)Math.Round((programme.StopTime - programme.StartTime).TotalMinutes));
        var length = minutes >= 60 ? $"{minutes / 60}h {minutes % 60}m" : $"{minutes}m";
        var verb = programme.StartTime > now ? "Starts at" : programme.StopTime <= now ? "Aired at" : "Started at";
        var day = start.Date == DateTime.Today ? "" : start.ToString(" ddd d/M");
        _heroTitle.Text = programme.Title;
        _heroText.Text = programme.Desc ?? "";
        _heroMeta.Children.Add(Tv.Text($"{length} · {verb} {start:HH:mm}{day} ·", 13, FontWeight.SemiBold).With(margin: new Thickness(0, 0, 7, 0)));
        foreach (var badge in Badges(channel.Name, programme)) _heroMeta.Children.Add(Badge(badge));

        _progressTrack.Opacity = programme.IsOn(now) ? 1 : 0;
        if (programme.IsOn(now))
            _progressFill.Width = 210 * Math.Clamp((now - programme.StartTime).TotalSeconds / Math.Max(1, (programme.StopTime - programme.StartTime).TotalSeconds), 0, 1);
    }

    public static IEnumerable<string> Badges(string channelName, Programme? programme)
    {
        var words = channelName.ToUpperInvariant().Split(' ', '|', '[', ']', '(', ')', ':', '-');
        if (words.Contains("4K") || words.Contains("UHD")) yield return "4K";
        else if (words.Contains("FHD")) yield return "FHD";
        else if (words.Contains("HD")) yield return "HD";
        if (programme?.EpisodeNum is { Length: > 0 and <= 12 } episode) yield return episode;
        if (programme?.AgeRating is int age) yield return age + "+";
    }

    internal static Border Badge(string text)
    {
        var badge = new Border
        {
            BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(3), Padding = new Thickness(4, 1), Margin = new Thickness(0, 0, 7, 0),
            VerticalAlignment = VerticalAlignment.Center, Child = Tv.Text(text, 10, FontWeight.SemiBold),
        };
        badge.Brush(Border.BorderBrushProperty, "TvMuted");
        return badge;
    }

    // ---- Actions -------------------------------------------------------------------------------------------

    private async Task OnActivatedAsync(ChannelItem channel, Programme? programme)
    {
        var now = DateTimeOffset.UtcNow;
        if (programme != null && programme.StartTime > now) { await ShowProgrammeMenuAsync(channel, programme); return; }
        if (programme != null && programme.StopTime <= now)
        {
            _vm.SelectedChannel = channel;
            await _vm.PlayProgrammeCommand.ExecuteAsync(await _vm.ItemForAsync(channel, programme));
            return;
        }
        var host = Service<IPlayerHost>();
        if (Playback.Current is { Kind: PlaybackKind.Live } np && np.Channel?.Id == channel.Id && Playback.State != PlayerState.Error) { host.ShowFull(); return; }
        await _vm.PlayCommand.ExecuteAsync(channel);
        if (Service<SettingsStore>().Current.OkFullScreen) host.ShowFull();
    }

    private async Task ShowProgrammeMenuAsync(ChannelItem channel, Programme programme)
    {
        var item = await _vm.ItemForAsync(channel, programme);
        var mark = await _vm.MarkForAsync(channel, programme);
        var record = mark switch
        {
            GuideMark.Recording => new MenuEntry("Stop recording", () => _ = AfterAsync(channel, () => _vm.StopRecordingAsync(channel, programme))),
            GuideMark.Scheduled => new MenuEntry("Cancel recording", () => _ = AfterAsync(channel, () => _vm.StopRecordingAsync(channel, programme))),
            _ => new MenuEntry("Record", () => _ = AfterAsync(channel, () => _vm.RecordProgrammeCommand.ExecuteAsync(item))),
        };
        TvMenu.Show(programme.Title, new[]
        {
            new MenuEntry(item.HasReminder ? "Remove reminder" : "Remind me", () => _ = AfterAsync(channel, () => _vm.RemindProgrammeCommand.ExecuteAsync(item))),
            record,
            new MenuEntry("Record every episode", () => _ = AddRuleAsync(new RecordingRule(0, RuleKind.Series, programme.Title, channel.Id), $"Recording every showing of {programme.Title} on {channel.Name}")),
            new MenuEntry("Record by keyword…", () => PromptKeywordRule(programme.Title)),
            new MenuEntry($"Watch {channel.Name} now", () => _ = _vm.PlayCommand.ExecuteAsync(channel)),
        });
    }

    private async Task AddRuleAsync(RecordingRule rule, string message)
    {
        var refused = await Service<RecordingService>().AddRuleAsync(rule);
        if (refused != null) Service<StatusService>().Error(refused);
        else Service<StatusService>().Info(message);
    }

    private void PromptKeywordRule(string suggestion)
    {
        var text = Dialogs.Prompt("Record by keyword", "Record anything in the next seven days of guide with this in its title or description:", suggestion, ok: "Add rule")?.Trim();
        if (string.IsNullOrEmpty(text)) return;
        _ = AddRuleAsync(new RecordingRule(0, RuleKind.Keyword, text), $"Recording anything with “{text}”");
    }

    private async Task AfterAsync(ChannelItem channel, Func<Task> action)
    {
        _vm.SelectedChannel = channel;
        await action();
        await LoadMarksAsync();
    }

    private async void ShowChannelMenu(ChannelItem channel, Programme? programme)
    {
        var vm = _vm;
        var item = programme == null ? null : await vm.ItemForAsync(channel, programme);
        var mark = programme == null ? GuideMark.None : await vm.MarkForAsync(channel, programme);
        var entries = new List<MenuEntry>();
        var now = DateTimeOffset.UtcNow;
        var group = vm.SelectedCategory?.Group;
        var parental = Service<ParentalService>();

        entries.Add(new(Playback.Current?.Channel?.Id == channel.Id ? "Watch full screen" : "Watch", () => _ = OnActivatedAsync(channel, null)));
        entries.Add(new(channel.IsFavourite ? "Remove from Favourites" : "Add to Favourites", () => _ = vm.ToggleFavouriteCommand.ExecuteAsync(channel)));
        entries.Add(new("Add to category", Sub: () =>
        {
            var list = vm.GroupsFor(channel).Select(g => new MenuEntry(g.Name, () => _ = vm.AddToGroupCommand.ExecuteAsync(new object?[] { channel, g }))).ToList();
            list.Add(new MenuEntry("New category…", () => _ = vm.NewGroupCommand.ExecuteAsync(channel)));
            return list;
        }));
        if (group != null)
        {
            entries.Add(new($"Remove from {group.Name}", () => _ = vm.RemoveFromGroupCommand.ExecuteAsync(channel)));
            entries.Add(new($"Delete {group.Name}", () => _ = vm.DeleteGroupCommand.ExecuteAsync(null)));
        }
        entries.Add(new("Recording", Sub: () =>
        {
            // "Record now" is for what is on now: the channel itself, or the programme that is on. Any other programme just says Record.
            var onNow = programme == null || (programme.StartTime <= now && programme.StopTime > now);
            var marked = mark is GuideMark.Recording or GuideMark.Scheduled;
            var list = new List<MenuEntry>();
            if (onNow && !marked) list.Add(new("Record now", () => _ = AfterAsync(channel, () => vm.RecordNowCommand.ExecuteAsync(channel))));
            if (item != null)
            {
                var past = programme!.StopTime <= now;
                if (marked)
                    list.Add(new(mark == GuideMark.Recording ? "Stop recording" : "Cancel recording", () => _ = AfterAsync(channel, () => vm.StopRecordingAsync(channel, programme))));
                else if (!onNow)
                    list.Add(new(past ? "Save from catch-up" : "Record", () => _ = AfterAsync(channel, () => vm.RecordProgrammeCommand.ExecuteAsync(item))));
                if (programme.StartTime > now)
                    list.Add(new(item.HasReminder ? "Remove reminder" : "Remind me", () => _ = AfterAsync(channel, () => vm.RemindProgrammeCommand.ExecuteAsync(item))));
            }
            return list;
        }));
        entries.Add(new("Guide options", Sub: () => new[]
        {
            new MenuEntry("Guide time shift…", () => _ = AfterAsync(channel, async () => { await vm.GuideOffsetCommand.ExecuteAsync(channel); _guide.Reload(); })),
            new MenuEntry("Jump to now", _guide.ResetTime),
        }));
        if (!Service<SettingsStore>().Current.NumberPerCategory) entries.Add(new("Change channel number", () => _ = vm.SetNumberCommand.ExecuteAsync(channel)));
        entries.Add(new("Move", Sub: () => new[]
        {
            new MenuEntry("Move up", () => _ = vm.MoveUpCommand.ExecuteAsync(channel)),
            new MenuEntry("Move down", () => _ = vm.MoveDownCommand.ExecuteAsync(channel)),
        }));
        entries.Add(new("Rename", () => _ = vm.RenameCommand.ExecuteAsync(channel)));
        if (parental.Enabled) entries.Add(new(channel.Locked ? "Unlock channel" : "Lock channel", () => _ = vm.ToggleLockCommand.ExecuteAsync(channel)));
        entries.Add(new("Hide", () => _ = vm.HideCommand.ExecuteAsync(channel)));
        TvMenu.Show(channel.Name, entries);
    }

    // ---- Category rail --------------------------------------------------------------------------------------

    private void BuildRail()
    {
        var shade = new Border { Background = new SolidColorBrush(Color.Parse("#33000000")) };
        shade.PointerPressed += (_, _) => CloseRail();
        var panel = new Border { Width = 260, HorizontalAlignment = HorizontalAlignment.Left, Padding = new Thickness(20, 35) };
        panel.Brush(Border.BackgroundProperty, "TvPanel");
        var dock = new DockPanel();
        var head = new DockPanel { Margin = new Thickness(0, 0, 0, 12) };
        var logo = AppLogo.Follow(new Image { Width = 60, Height = 34 });
        DockPanel.SetDock(logo, Dock.Right);
        head.Children.Add(logo);
        head.Children.Add(Tv.Muted("CATEGORIES", 12, FontWeight.SemiBold).With(v: VerticalAlignment.Center));
        DockPanel.SetDock(head, Dock.Top);
        var drag = Tv.Muted("Hold and drag to reorder", 10).With(margin: new Thickness(0, -6, 0, 10));
        DockPanel.SetDock(drag, Dock.Top);
        dock.Children.Add(head); dock.Children.Add(drag);
        dock.Children.Add(new ScrollViewer { Content = _railItems, VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Hidden });
        panel.Child = dock;
        _rail.Children.Add(shade); _rail.Children.Add(panel);
        Children.Add(_rail);
        HoldReorder.Attach(_railItems,
            line => (line as Button)?.Tag is CategoryItem { Category: { } c } ? $"{c.ProviderId}:{c.Pinned}" : null,
            () => _ = _vm.ReorderCategoriesAsync(_railItems.Children.OfType<Button>().Select(b => b.Tag).OfType<CategoryItem>().Where(c => c.Category != null).ToList()));
    }

    /// <summary>Opens the category list, from the logo.</summary>
    public void ShowCategories() => OpenRail();

    private void OpenRail()
    {
        _railItems.Children.Clear();
        Button? current = null;
        string? provider = null;
        if (_vm.PlaylistOptions.Count > 0) _railItems.Children.Add(PlaylistDropDown());
        foreach (var category in _vm.Categories)
        {
            if (category.ProviderName != null && category.ProviderName != provider)
                _railItems.Children.Add(Tv.Muted(category.ProviderName, 11, FontWeight.SemiBold).With(margin: new Thickness(11, 8, 0, 4)));
            provider = category.ProviderName;

            var row = new DockPanel();
            if (category.Count > 0 && Service<SettingsStore>().Current.ShowChannelCount)
            {
                var count = Tv.Text(category.Count.ToString(), 11, opacity: 0.65).With(v: VerticalAlignment.Center, margin: new Thickness(8, 0, 0, 0));
                DockPanel.SetDock(count, Dock.Right);
                row.Children.Add(count);
            }
            if (category?.Category?.ParentalLock == true)
            {
                var padlock = Tv.Text("🔒", 11).With(v: VerticalAlignment.Center, margin: new Thickness(8, 0, 0, 0));
                DockPanel.SetDock(padlock, Dock.Right);
                row.Children.Add(padlock);
            }
            var label = Tv.Text(category.Name, 14);
            row.Children.Add(label);
            var picked = category;
            var button = Tv.Button("item", row, () => { _vm.SelectedCategory = picked; CloseRail(); });
            button.Tag = picked;
            if (picked.Key == _vm.SelectedCategory?.Key) { current = button; button.Classes.Add("selected"); }
            if (picked.Category != null)
            {
                void Menu()
                {
                    var entries = new List<MenuEntry>
                    {
                        new("Rename category", () => _ = RenameAsync(picked, label)),
                        new("Hide category", () => _ = HideAsync(picked, button)),
                    };
                    if (picked.Category.SortBy is SortBy.Manual or SortBy.Az) entries.Add(new("Sort by channel number", () => _ = _vm.SortByNumberAsync(picked)));
                    if (Service<ParentalService>().Enabled) entries.Add(new(picked.Category.ParentalLock ? "Unlock category" : "Lock category", () => _ = LockAsync(picked)));
                    TvMenu.Show(picked.Name, entries);
                }
                button.PointerReleased += (_, e) => { if (e.InitialPressMouseButton != MouseButton.Right) return; e.Handled = true; Menu(); };
                button.KeyDown += (_, e) => { if (e.Key is Key.Apps or Key.Delete) { e.Handled = true; Menu(); } };
            }
            _railItems.Children.Add(button);
        }
        // With the option on, Settings is not in the menu bar but here.
        if (Service<SettingsStore>().Current.SettingsInCategoryList)
            _railItems.Children.Add(Tv.Button("item", Tv.Row(Tv.Icon(Icons.Settings, 14), Tv.Text("Settings", 14).With(margin: new Thickness(9, 0, 0, 0))),
                () => { CloseRail(); Service<IPlayerHost>().Navigate("settings"); }, new Thickness(0, 12, 0, 0)));
        Window?.ShowNav(false);
        _rail.IsVisible = true;
        Tv.FocusLater(current ?? _railItems.Children.OfType<Button>().FirstOrDefault());
    }

    /// <summary>"Playlist: All playlists" at the top of the list: all of them together, or one.</summary>
    private Button PlaylistDropDown()
    {
        var button = Tv.Button("pill", Tv.Text(PlaylistPick.Label(_vm!.PlaylistOptions), 13), () => TvMenu.Show("Playlist",
        _vm!.PlaylistOptions.Select(o => new MenuEntry((o.Chosen ? "✓  " : "") + o.Name, () => _ = ShowPlaylistAsync(o.Id))).ToList()));
        button.Tag = "playlist"; // found by the screenshot aid
        return button;
    }

    private async Task ShowPlaylistAsync(long? id)
    {
        await _vm!.ShowPlaylistAsync(id);
        OpenRail(); // that playlist's categories
    }

    private async Task LockAsync(CategoryItem category)
    {
        await _vm.ToggleCategoryLockAsync(category);
        OpenRail(); // shows the padlock
    }

    private async Task RenameAsync(CategoryItem category, TextBlock label)
    {
        await _vm.RenameCategoryAsync(category);
        label.Text = category.Name;
        if (category.Key == _vm.SelectedCategory?.Key) _categoryPill.Content = "◀ " + category.Name;
    }

    /// <summary>Hides a category and leaves the panel open, so several can go one after another.</summary>
    private async Task HideAsync(CategoryItem category, Button line)
    {
        await _vm.HideCategoryAsync(category);
        var at = _railItems.Children.IndexOf(line);
        if (at < 0) return;
        _railItems.Children.RemoveAt(at);
        Tv.FocusLater(_railItems.Children.Skip(at).OfType<Button>().FirstOrDefault() ?? _railItems.Children.OfType<Button>().LastOrDefault());
    }

    private void CloseRail()
    {
        _rail.IsVisible = false;
        Window?.ShowNav(true);
        Tv.FocusLater(_guide);
    }

    // ---- Page -----------------------------------------------------------------------------------------------

    public bool HandleKey(Key key, KeyModifiers mods)
    {
        if (!_rail.IsVisible) return false;
        if (key is Key.Right) { CloseRail(); return true; }
        if (key is Key.Up or Key.Down)
        {
            var rows = _railItems.Children.OfType<Button>().ToList();
            var at = rows.FindIndex(b => b.IsFocused);
            if (rows.Count > 0) rows[Math.Clamp(at + (key == Key.Down ? 1 : -1), 0, rows.Count - 1)].Focus(NavigationMethod.Directional);
            return true;
        }
        if (key != Key.Left) return false;
        Window?.LeftOfPage();
        return true;
    }

    public void CloseCategories() { if (_rail.IsVisible) CloseRail(); }

    public bool HandleBack()
    {
        if (!_rail.IsVisible) return false;
        CloseRail();
        return true;
    }

    public void FocusDefault()
    {
        if (_vm.NoPlaylists) _addButton.Focus(NavigationMethod.Directional);
        else _guide.Focus(NavigationMethod.Directional);
    }
}
