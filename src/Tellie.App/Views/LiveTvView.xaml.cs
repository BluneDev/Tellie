using System.Collections.Specialized;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using Tellie.App.Controls;
using Tellie.App.Infrastructure;
using Tellie.App.Services;
using Tellie.App.ViewModels;
using Tellie.Core.Models;
using Tellie.Core.Recording;
using Tellie.Core.Settings;
using Microsoft.Extensions.DependencyInjection;
using PlayerState = Tellie.Playback.PlayerState;

namespace Tellie.App.Views;

/// <summary>The Live screen: what is on the focused programme, the picture, and the guide grid.</summary>
public partial class LiveTvView : UserControl, ITvPage
{
    private LiveTvViewModel? _vm;
    private readonly DispatcherTimer _minute = new() { Interval = TimeSpan.FromSeconds(30) };
    private int _ticks;
    private bool _refill;

    private static T Service<T>() where T : notnull => App.Services.GetRequiredService<T>();

    public LiveTvView()
    {
        InitializeComponent();
        TopShade.OpacityMask = VideoStage.Fade(new Point(0, 0), new Point(1, 0), 0, Tellie.Core.Video.SoftRamp.Side, 0, 1);
        Guide.Activated += (c, p) => _ = OnActivatedAsync(c, p);
        Guide.MenuRequested += ShowChannelMenu;
        Guide.CursorChanged += UpdateHero;
        Guide.LeftEdge += OpenRail;
        Guide.MayReorder = () => _vm?.MayReorderChannels() == true;
        Guide.Reordered += list => _ = _vm!.ReorderChannelsAsync(list);
        HoldReorder.Attach(RailItems,
            line => (line as Button)?.Tag is CategoryItem { Category: { } c } ? $"{c.ProviderId}:{c.Pinned}" : null,
            SaveRailOrder);
        Guide.TopEdge += () => (Window.GetWindow(this) as ShellWindow)?.AbovePage();
        CategoryPill.Click += (_, _) => OpenRail();
        RailShade.MouseLeftButtonDown += (_, _) => CloseRail();
        AddButton.Click += (_, _) => Service<IPlayerHost>().Navigate("playlists");
        SkipButton.Click += (_, _) => Service<IPlayerHost>().Navigate("movies");
        Preview.MouseLeftButtonUp += (_, _) => { if (Playback.Current != null) Service<IPlayerHost>().ShowFull(); };
        Preview.Cursor = Cursors.Hand;
        PauseButton.MouseLeftButtonUp += (_, e) => { e.Handled = true; PauseOrStop(); }; // handled: the picture below opens full screen
        PauseButton.MouseEnter += (_, _) => PauseIcon.Opacity = 1;
        PauseButton.MouseLeave += (_, _) => PauseIcon.Opacity = 0.75;
        SizeChanged += (_, _) => Arrange();
        Hero.SizeChanged += (_, _) => PlaceCategoryLine();
        CategoryLine.SizeChanged += (_, _) => PlaceCategoryLine();
        DataContextChanged += (_, _) => Attach(DataContext as LiveTvViewModel);
        _minute.Tick += (_, _) =>
        {
            Guide.Tick(); UpdateHero();
            if (++_ticks % 20 == 0) { Guide.Reload(); _ = LoadMarksAsync(); }
        };
        Loaded += (_, _) =>
        {
            _minute.Start();
            Guide.Reload();
            _ = LoadMarksAsync();
            UpdateState();
        };
        Unloaded += (_, _) => _minute.Stop();
    }

    private PlaybackService Playback => Service<PlaybackService>();

    private void Attach(LiveTvViewModel? vm)
    {
        if (vm == null || _vm != null) return;
        _vm = vm;
        Guide.Load = vm.ProgrammesAsync;
        vm.Channels.CollectionChanged += OnChannelsChanged;
        vm.PropertyChanged += OnVmChanged;
        Playback.NowPlayingChanged += np => Dispatcher.BeginInvoke(() => { UpdateState(); Guide.InvalidateVisual(); });
        Playback.StateChanged += _ => Dispatcher.BeginInvoke(UpdatePauseButton);
        Service<RecordingService>().Changed += () => Dispatcher.BeginInvoke(() => _ = LoadMarksAsync());
        Service<ChannelIndex>().GuideChanged += () => Dispatcher.BeginInvoke(() => { Guide.Reload(); _ = LoadMarksAsync(); });
        Service<SettingsStore>().Changed += _ => Dispatcher.BeginInvoke(Arrange);
        Refill();
        UpdateState();
    }

    private void OnChannelsChanged(object? s, NotifyCollectionChangedEventArgs e)
    {
        if (_refill) return;
        _refill = true;
        Dispatcher.BeginInvoke(Refill, DispatcherPriority.DataBind);
    }

    private void Refill()
    {
        _refill = false;
        if (_vm == null) return;
        var list = _vm.Channels.ToList();
        foreach (var item in list) { item.PropertyChanged -= OnItemChanged; item.PropertyChanged += OnItemChanged; }
        var first = Guide.Channel == null;
        Guide.SetChannels(list);
        var playing = Playback.Current?.Channel?.Id ?? _vm.SelectedChannel?.Id;
        if (first && playing != null) Guide.SelectChannel(playing.Value);
        UpdateState();
        UpdateHero();
    }

    private void OnItemChanged(object? s, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(ChannelItem.IsPlaying) or nameof(ChannelItem.IsFavourite)) Guide.InvalidateVisual();
    }

    private void OnVmChanged(object? s, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(LiveTvViewModel.SelectedChannel) when _vm!.SelectedChannel is { } c && c.Id != Guide.Channel?.Id: Guide.SelectChannel(c.Id); break;
            case nameof(LiveTvViewModel.SelectedCategory) or nameof(LiveTvViewModel.Loading) or nameof(LiveTvViewModel.EmptyText) or nameof(LiveTvViewModel.NoPlaylists):
                UpdateState(); break;
        }
    }

    /// <summary>Grid top follows the number of rows, as in the original.</summary>
    private void Arrange()
    {
        var settings = Service<SettingsStore>().Current;
        Guide.ShowNumbers = settings.ShowChannelNumbers;
        Guide.ChannelColumn = GuideColumn.For(settings.NameWidth);
        Guide.WrapRows = settings.WrapChannelList;
        Guide.Rows = settings.GuideRows;
        // A big Interface Size leaves little height: the lower limit wins, so the guide is short rather than the screen failing to open.
        var top = PictureCard.GuideTop(settings.GuideRows, ActualHeight);
        ArrangePicture(settings.ModernLayout, top);
        Guide.Modern = settings.ModernLayout;
        Guide.Margin = new Thickness(24, top, 0, 12);
        PlaceCategoryLine();
        Empty.Margin = new Thickness(24, top + 40, 24, 0);
        Guide.InvalidateVisual();
    }

    /// <summary>The category and its hint sit midway between the progress line above and the guide's day below, so the two gaps match.</summary>
    private void PlaceCategoryLine()
    {
        var above = Hero.Margin.Top + Hero.ActualHeight;          // the progress line is the last thing in it
        var below = Guide.Margin.Top + 8;                         // where the letters of "Today" begin
        var y = Hero.ActualHeight > 0 && CategoryLine.ActualHeight > 0 ? Math.Round((above + below - CategoryLine.ActualHeight) / 2) : Guide.Margin.Top - 20;
        if (CategoryLine.Margin.Top != y) CategoryLine.Margin = new Thickness(24, y, 0, 0);
    }

    /// <summary>The picture: flush and faded into the background as in the original, or (trial look) a rounded card clear of the text.</summary>
    private void ArrangePicture(bool card, double guideTop)
    {
        Picture.Feather = !card;
        Picture.Corner = card ? 12 : 0;
        // Below the window buttons and above the guide, 16:9.
        var (wide, high) = card ? PictureCard.Size(Service<SettingsStore>().Current.GuideRows, ActualHeight) : (PictureCard.FlushWidth, PictureCard.FlushHeight);
        Preview.Width = wide;
        Preview.Height = high;
        Preview.Margin = card ? new Thickness(0, 38, 14, 0) : new Thickness(0);
        Preview.Clip = card ? new System.Windows.Media.RectangleGeometry(new Rect(0, 0, Preview.Width, high), 12, 12) : null;
        LiveBadge.Margin = card ? new Thickness(0, 9, 9, 0) : new Thickness(0, 52, 45, 0);
        // The tabs run across the flush picture; the card sits clear of everything.
        TopShade.Visibility = card ? Visibility.Collapsed : Visibility.Visible;
        Hero.Width = card && ActualWidth > 0 ? Math.Clamp(ActualWidth - Preview.Width - 14 - 24 - 16, 360, 575) : 575;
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
        var paused = !Playback.IsOnDemand && Playback.State == PlayerState.Paused;
        var canPause = !Playback.IsOnDemand && Playback.Engine.CanPause;
        PauseIcon.Data = System.Windows.Media.Geometry.Parse(paused ? Icons.Play : canPause ? Icons.Pause : Icons.Stop);
        PauseButton.ToolTip = paused ? "Play" : canPause ? "Pause" : "Stop";
    }

    private void UpdateState()
    {
        UpdatePauseButton();
        if (_vm == null) return;
        var none = _vm.NoPlaylists;
        Welcome.Visibility = none ? Visibility.Visible : Visibility.Collapsed;
        Guide.Visibility = CategoryLine.Visibility = Hero.Visibility = none ? Visibility.Collapsed : Visibility.Visible;
        CategoryPill.Content = "◀ " + (_vm.SelectedCategory?.Name ?? "Categories");
        var hints = Service<SettingsStore>().Current.ShowNavHints;
        Hint.Text = (hints ? "Hold left for categories  |  Hold right to jump to top" : "") + (_vm.Loading ? (hints ? "  |  " : "") + "Loading…" : "");
        Empty.Text = none || _vm.Loading || _vm.Channels.Count > 0 ? "" : _vm.EmptyText;
        var kind = Playback.Current?.Kind;
        LiveBadge.Visibility = kind == PlaybackKind.Live ? Visibility.Visible : Visibility.Collapsed; // a film or an episode has its pill beside the clock
        Preview.Visibility = Playback.Current != null ? Visibility.Visible : Visibility.Collapsed;
    }

    private async Task LoadMarksAsync()
    {
        if (_vm == null) return;
        var (reminders, recordings) = await _vm.MarksAsync();
        Guide.Reminders.Clear();
        foreach (var r in reminders) Guide.Reminders.Add(r);
        Guide.Recordings = recordings;
        Guide.InvalidateVisual();
    }

    // ---- Hero ----------------------------------------------------------------------------------------------

    private (long?, long?) _heroShown;

    private void UpdateHero()
    {
        var channel = Guide.Channel;
        var programme = Guide.Programme;
        // With the pointer away no row is highlighted, so the panel shows what is playing rather than the last row the mouse crossed.
        if (Guide.PointerAway && _vm?.Channels.FirstOrDefault(c => c.IsPlaying) is { } playing)
        {
            channel = playing;
            programme = Guide.OnNow(playing);
        }
        var shown = (channel?.Id, programme?.Start);
        if (shown != _heroShown) { _heroShown = shown; Motion.Pulse(Hero); }
        HeroMeta.Children.Clear();
        if (channel == null) { HeroTitle.Text = ""; HeroText.Text = ""; HeroLogo.Address = null; LogoBox.Visibility = Visibility.Collapsed; ProgressTrack.Visibility = Visibility.Hidden; return; }

        LogoBox.Visibility = channel.Logo != null ? Visibility.Visible : Visibility.Collapsed;
        if (HeroLogo.Address != channel.Logo) HeroLogo.Address = channel.Logo;

        if (programme == null)
        {
            HeroTitle.Text = channel.Name;
            HeroMeta.Children.Add(Tv.Text(channel.Name, 13, FontWeights.SemiBold));
            HeroText.Text = "No guide information";
            ProgressTrack.Visibility = Visibility.Hidden;
            return;
        }

        var now = DateTimeOffset.UtcNow;
        var start = programme.StartTime.LocalDateTime;
        var minutes = Math.Max(1, (int)Math.Round((programme.StopTime - programme.StartTime).TotalMinutes));
        var length = minutes >= 60 ? $"{minutes / 60}h {minutes % 60}m" : $"{minutes}m";
        var verb = programme.StartTime > now ? "Starts at" : programme.StopTime <= now ? "Aired at" : "Started at";
        var day = start.Date == DateTime.Today ? "" : start.ToString(" ddd d/M");
        HeroTitle.Text = programme.Title;
        HeroText.Text = programme.Desc ?? "";
        HeroMeta.Children.Add(Tv.Text($"{length} · {verb} {start:HH:mm}{day} ·", 13, FontWeights.SemiBold).With(margin: new Thickness(0, 0, 7, 0)));
        foreach (var badge in Badges(channel.Name, programme))
            HeroMeta.Children.Add(Badge(badge));

        if (programme.IsOn(now))
        {
            ProgressTrack.Visibility = Visibility.Visible;
            ProgressFill.Width = 210 * Math.Clamp((now - programme.StartTime).TotalSeconds / Math.Max(1, (programme.StopTime - programme.StartTime).TotalSeconds), 0, 1);
        }
        else ProgressTrack.Visibility = Visibility.Hidden;
    }

    internal static IEnumerable<string> Badges(string channelName, Programme? programme)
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
            BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(3), Padding = new Thickness(4, 1, 4, 1), Margin = new Thickness(0, 0, 7, 0),
            VerticalAlignment = VerticalAlignment.Center, Child = Tv.Text(text, 10, FontWeights.SemiBold),
        };
        badge.SetResourceReference(Border.BorderBrushProperty, "TvMuted");
        return badge;
    }

    // ---- Actions -------------------------------------------------------------------------------------------

    private async Task OnActivatedAsync(ChannelItem channel, Programme? programme)
    {
        if (_vm == null) return;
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
        var item = await _vm!.ItemForAsync(channel, programme);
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
        _vm!.SelectedChannel = channel;
        await action();
        await LoadMarksAsync();
    }

    private async void ShowChannelMenu(ChannelItem channel, Programme? programme)
    {
        if (_vm == null) return;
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
            new MenuEntry("Guide time shift…", () => _ = AfterAsync(channel, async () => { await vm.GuideOffsetCommand.ExecuteAsync(channel); Guide.Reload(); })),
            new MenuEntry("Jump to now", Guide.ResetTime),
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

    /// <summary>Opens the category list, from the logo.</summary>
    public void ShowCategories() => OpenRail();

    private void OpenRail()
    {
        if (_vm == null) return;
        RailItems.Children.Clear();
        Button? current = null;
        string? provider = null;
        if (_vm.PlaylistOptions.Count > 0) RailItems.Children.Add(PlaylistDropDown());
        foreach (var category in _vm.Categories)
        {
            if (category.ProviderName != null && category.ProviderName != provider)
                RailItems.Children.Add(Tv.Muted(category.ProviderName, 11, FontWeights.SemiBold).With(margin: new Thickness(11, 8, 0, 4)));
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
            var button = Tv.Button("TvItem", row, () => { _vm.SelectedCategory = picked; CloseRail(); });
            button.Tag = picked;
            if (picked.Key == _vm.SelectedCategory?.Key) { current = button; button.SetResourceReference(BackgroundProperty, "TvWash"); }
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
                button.MouseRightButtonUp += (_, e) => { e.Handled = true; Menu(); };
                button.KeyDown += (_, e) => { if (e.Key is Key.Apps or Key.Delete) { e.Handled = true; Menu(); } };
            }
            RailItems.Children.Add(button);
        }
        // With the option on, Settings is not in the menu bar but here.
        if (Service<SettingsStore>().Current.SettingsInCategoryList)
        {
            var settingsButton = Tv.Button("TvItem", Tv.Row(Tv.Icon(Icons.Settings, 14), Tv.Text("Settings", 14).With(margin: new Thickness(9, 0, 0, 0))),
                () => { CloseRail(); Service<IPlayerHost>().Navigate("settings"); });
            settingsButton.Margin = new Thickness(0, 12, 0, 0);
            RailItems.Children.Add(settingsButton);
        }
        (Window.GetWindow(this) as ShellWindow)?.ShowNav(false);
        Rail.Visibility = Visibility.Visible;
        Tv.FocusLater(current ?? RailItems.Children.OfType<Button>().FirstOrDefault());
    }

    private void SaveRailOrder() =>
        _ = _vm!.ReorderCategoriesAsync(RailItems.Children.OfType<Button>().Select(b => b.Tag).OfType<CategoryItem>().Where(c => c.Category != null).ToList());

    /// <summary>"Playlist: All playlists" at the top of the list: all of them together, or one.</summary>
    private Button PlaylistDropDown()
    {
        var button = Tv.Button("TvPill", Tv.Text(PlaylistPick.Label(_vm!.PlaylistOptions), 13), () => TvMenu.Show("Playlist",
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
        await _vm!.ToggleCategoryLockAsync(category);
        OpenRail(); // shows the padlock
    }

    private async Task RenameAsync(CategoryItem category, TextBlock label)
    {
        await _vm!.RenameCategoryAsync(category);
        label.Text = category.Name;
        if (category.Key == _vm.SelectedCategory?.Key) CategoryPill.Content = "◀ " + category.Name;
    }

    /// <summary>Hides a category and leaves the panel open, so several can go one after another.</summary>
    private async Task HideAsync(CategoryItem category, Button line)
    {
        await _vm!.HideCategoryAsync(category);
        DropLine(line);
    }

    private void DropLine(Button line)
    {
        var at = RailItems.Children.IndexOf(line);
        if (at < 0) return;
        RailItems.Children.RemoveAt(at);
        Tv.FocusLater(RailItems.Children.OfType<Button>().ElementAtOrDefault(RailItems.Children.Cast<UIElement>().Take(at).Count(c => c is Button))
            ?? RailItems.Children.OfType<Button>().LastOrDefault());
    }

    private void CloseRail()
    {
        Rail.Visibility = Visibility.Collapsed;
        (Window.GetWindow(this) as ShellWindow)?.ShowNav(true);
        Tv.FocusLater(Guide);
    }

    // ---- Page -----------------------------------------------------------------------------------------------

    public bool HandleKey(Key key, ModifierKeys mods)
    {
        if (Rail.Visibility == Visibility.Visible)
        {
            if (key is Key.Right) { CloseRail(); return true; }
            if (key is Key.Left) { (Window.GetWindow(this) as ShellWindow)?.LeftOfPage(); return true; }
        }
        return false;
    }

    public void CloseCategories() { if (Rail.Visibility == Visibility.Visible) CloseRail(); }

    public bool HandleBack()
    {
        if (Rail.Visibility != Visibility.Visible) return false;
        CloseRail();
        return true;
    }

    public void FocusDefault()
    {
        if (_vm?.NoPlaylists == true) AddButton.Focus();
        else Guide.Focus();
    }

    public void Debug(string what)
    {
        switch (what)
        {
            case "rail": OpenRail(); break;
            case "catmenu": // the panel, with its first category right-clicked
                OpenRail();
                Dispatcher.BeginInvoke(() => RailItems.Children.OfType<Button>().FirstOrDefault(b => b.Tag is CategoryItem { Category: not null })
                    ?.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Right) { RoutedEvent = UIElement.MouseRightButtonUpEvent }), System.Windows.Threading.DispatcherPriority.Background);
                break;
            case "drag": Guide.Drag(-900, -300); break;
            case "carry": Guide.CarryBy(2); break;
            // the first category in the open panel goes two places down, as if dragged, and the panel is reopened
            case "shuffle" when RailItems.Children.OfType<Button>().FirstOrDefault(b => b.Tag is CategoryItem { Category: not null }) is { } line:
                var at = RailItems.Children.IndexOf(line);
                RailItems.Children.RemoveAt(at);
                RailItems.Children.Insert(at + 2, line);
                SaveRailOrder();
                break;
            case "closerail": CloseRail(); break;
            case "category" when _vm != null: _vm.SelectedCategory = _vm.Categories.FirstOrDefault(c => c.Category != null); break;
            case "allchannels" when _vm != null: _vm.SelectedCategory = _vm.Categories.FirstOrDefault(c => c.Key == "all"); break;
            case "guide": Guide.Focus(); break;
            case "wheel": Tv.TurnWheel(Guide, -360); break;
            case "menu" when Guide.Channel is { } c: ShowChannelMenu(c, Guide.Programme); break;
            case "play" when Guide.Channel is { } c: _ = OnActivatedAsync(c, Guide.Programme); break;
            case "full": Service<IPlayerHost>().ShowFull(); break;
        }
    }
}
