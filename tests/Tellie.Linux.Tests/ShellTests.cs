using Xunit;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;
using Microsoft.Extensions.DependencyInjection;
using Tellie.App.Infrastructure;
using Tellie.App.Linux;
using Tellie.App.ViewModels;
using Tellie.Core.Models;
using Tellie.Core.Settings;
using Tellie.Playback;

namespace Tellie.Linux.Tests;

public class BackendTests
{
    [AvaloniaFact]
    public async Task Post_from_another_thread_runs_on_the_ui_thread()
    {
        var backend = new AvaloniaUiBackend();
        var ran = new TaskCompletionSource<bool>();
        await Task.Run(() => backend.Post(() => ran.SetResult(Dispatcher.UIThread.CheckAccess())));
        while (!ran.Task.IsCompleted) { Dispatcher.UIThread.RunJobs(); await Task.Delay(5); }
        Assert.True(await ran.Task);
        Assert.False(await Task.Run(backend.CheckAccess));
    }

    [AvaloniaFact]
    public async Task Confirm_from_another_thread_returns_the_answer_without_blocking_the_ui()
    {
        var backend = new AvaloniaUiBackend();
        backend.DialogOpened += w => Dispatcher.UIThread.Post(() =>
        {
            var buttons = ((w.Content as StackPanel)!.Children.OfType<StackPanel>().Last()).Children.OfType<Button>().ToList();
            Assert.Equal(new[] { "Yes", "No" }, buttons.Select(b => (string)b.Content!));
            buttons[0].RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        });
        var answer = Task.Run(() => backend.Confirm("Delete", "Really?", "Yes", "No"));
        while (!answer.IsCompleted) { Dispatcher.UIThread.RunJobs(); await Task.Delay(5); }
        Assert.True(await answer);
    }

    [Fact]
    public void Picker_filters_in_the_windows_form_become_file_types()
    {
        var t = AvaloniaUiBackend.Types("Playlists|*.m3u;*.m3u8|All files|*.*");
        Assert.Equal(2, t.Count);
        Assert.Equal("Playlists", t[0].Name);
        Assert.Equal(new[] { "*.m3u", "*.m3u8" }, t[0].Patterns);
    }
}

public class ShellWindowTests
{
    private static (MainWindow Window, ShellViewModel Vm, SettingsStore Settings) Open()
    {
        var services = LinuxServices.Build();
        var vm = services.GetRequiredService<ShellViewModel>();
        var w = new MainWindow(vm, services.GetRequiredService<PlayerService>(), services);
        w.Show();
        return (w, vm, services.GetRequiredService<SettingsStore>());
    }

    [AvaloniaFact]
    public void The_navigation_lists_every_page_and_choosing_one_selects_it()
    {
        var (w, vm, _) = Open();
        var buttons = w.GetVisualDescendantsOf<Button>().Where(b => b.Classes.Contains("nav")).ToList();
        Assert.Equal(vm.Pages.Count, buttons.Count);
        Assert.Equal(new[] { "Live", "Movies", "Series", "SportsHub", "Recordings", "Settings", "Search" }, buttons.Select(b => ((NavItem)b.Tag!).Title));
        buttons[2].RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Assert.Equal("series", vm.Selected!.Key);
        Assert.Contains("selected", buttons[2].Classes);
        Assert.DoesNotContain("selected", buttons[0].Classes);
    }

    [AvaloniaFact]
    public void Changing_the_theme_updates_the_open_window()
    {
        var (w, _, settings) = Open();
        var app = Avalonia.Application.Current!;
        ThemeApplier.Apply(app, new AppSettings { Theme = ThemeId.CelestialPlus });
        Assert.Equal(Color.Parse("#08121A"), ((ISolidColorBrush)app.Resources["Bg"]!).Color);
        ThemeApplier.Apply(app, new AppSettings { Theme = ThemeId.Teletext });
        Assert.Equal(Color.Parse("#000000"), ((ISolidColorBrush)app.Resources["Bg"]!).Color);
        Assert.NotNull(w);
    }

    [AvaloniaFact]
    public void Full_screen_in_the_player_makes_the_window_full_screen_and_leaving_puts_it_back()
    {
        var (w, vm, _) = Open();
        vm.ShowFull();
        vm.Player.ToggleFullscreenCommand.Execute(null);
        Assert.Equal(WindowState.FullScreen, w.WindowState);
        vm.Player.ToggleFullscreenCommand.Execute(null);
        Assert.Equal(WindowState.Normal, w.WindowState);
    }

    [AvaloniaFact]
    public void Back_from_a_full_screen_picture_leaves_full_screen_too()
    {
        var (w, vm, _) = Open();
        vm.ShowFull();
        vm.Player.ToggleFullscreenCommand.Execute(null);
        vm.Player.CloseCommand.Execute(null);
        Assert.Equal(WindowState.Normal, w.WindowState);
    }

    [AvaloniaFact]
    public void A_key_the_player_does_not_know_is_left_for_the_focus_system()
    {
        var (w, vm, _) = Open();
        vm.ShowFull();
        var e = new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.F12 };
        w.RaiseEvent(e);
        Assert.False(e.Handled);
    }


    [AvaloniaTheory]
    [InlineData(Key.Escape)]
    [InlineData(Key.Back)]
    [InlineData(Key.BrowserBack)]
    public void Escape_or_back_closes_the_player(Key key)
    {
        var (w, vm, _) = Open();
        vm.ShowFull();
        Assert.Equal(PlayerMode.Full, vm.Mode);
        var e = new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = key };
        w.RaiseEvent(e);
        Assert.True(e.Handled);
        Assert.Equal(PlayerMode.Hidden, vm.Mode);
    }
    [AvaloniaFact]
    public void The_window_opens_whether_or_not_video_could_load()
    {
        var (w, _, _) = Open();
        Assert.True(w.VideoAvailable || w.VideoMessage.StartsWith("Playback is not available"));
    }
}

public class KeyMapTests
{
    [Theory]
    [InlineData(Key.Left, UiKey.Left)]
    [InlineData(Key.Enter, UiKey.Enter)]
    [InlineData(Key.Escape, UiKey.Escape)]
    [InlineData(Key.D5, UiKey.D5)]
    [InlineData(Key.NumPad7, UiKey.NumPad7)]
    [InlineData(Key.OemOpenBrackets, UiKey.OemOpenBrackets)]
    [InlineData(Key.Tab, UiKey.Other)]
    public void Keys_map_to_the_shared_names(Key k, UiKey expected) => Assert.Equal(expected, KeyMap.ToUi(k));

    [Fact]
    public void Modifiers_map()
    {
        Assert.Equal(UiModifiers.Control | UiModifiers.Shift, KeyMap.ToUi(KeyModifiers.Control | KeyModifiers.Shift));
        Assert.Equal(UiModifiers.Windows, KeyMap.ToUi(KeyModifiers.Meta));
    }
}

internal static class VisualExtensions
{
    public static IEnumerable<T> GetVisualDescendantsOf<T>(this Avalonia.Visual v) where T : Avalonia.Visual =>
        Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(v).OfType<T>();
}

public class GuideControlTests
{
    private static long Ms(DateTime t) => new DateTimeOffset(t).ToUnixTimeMilliseconds();

    private static GuideControl Make()
    {
        var g = new GuideControl();
        var channels = Enumerable.Range(1, 4).Select(i => new Tellie.App.ViewModels.ChannelItem(new Tellie.Core.Models.Channel { Id = i, Name = "Ch" + i }, false)).ToList();
        g.SetChannels(channels);
        var now = DateTime.Now;
        foreach (var c in channels)
            g.Navigator.SetProgrammes(c.Id, new List<Tellie.Core.Models.Programme>
            {
                new() { Start = Ms(now.AddMinutes(-20)), Stop = Ms(now.AddMinutes(40)), Title = "Now" },
                new() { Start = Ms(now.AddMinutes(40)), Stop = Ms(now.AddMinutes(100)), Title = "Next" },
            });
        var w = new Window { Content = g, Width = 1280, Height = 500 };
        w.Show();
        g.Focus();
        return g;
    }

    private static void Press(GuideControl g, Key key)
    {
        g.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = key });
        g.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyUpEvent, Key = key });
    }

    [AvaloniaFact]
    public void Arrow_keys_move_the_cursor_through_channels_and_programmes()
    {
        var g = Make();
        Assert.Equal("Now", g.Programme!.Title);
        Press(g, Key.Down);
        Assert.Equal(2, g.Channel!.Id);
        Press(g, Key.Right);
        Assert.Equal("Next", g.Programme!.Title);
    }

    [AvaloniaFact]
    public void Left_on_what_is_on_now_asks_for_the_category_list()
    {
        var g = Make();
        var asked = 0;
        g.LeftEdge += () => asked++;
        Press(g, Key.Left);
        Assert.Equal(1, asked);
    }

    [AvaloniaFact]
    public void Enter_activates_the_selected_channel_and_programme()
    {
        var g = Make();
        Tellie.App.ViewModels.ChannelItem? channel = null; Tellie.Core.Models.Programme? programme = null;
        g.Activated += (c, p) => { channel = c; programme = p; };
        Press(g, Key.Down);
        Press(g, Key.Enter);
        Assert.Equal(2, channel!.Id);
        Assert.Equal("Now", programme!.Title);
    }

    [AvaloniaFact]
    public void Up_on_the_first_row_asks_for_the_navigation_bar()
    {
        var g = Make();
        var asked = 0;
        g.TopEdge += () => asked++;
        Press(g, Key.Up);
        Assert.Equal(1, asked);
    }
}

public class SettingsScreenTests
{
    private static (SettingsScreen Screen, SettingsViewModel Vm, PlaylistsViewModel Lists, ShellViewModel Shell) Open()
    {
        var services = LinuxServices.Build();
        var vm = services.GetRequiredService<SettingsViewModel>();
        var screen = new SettingsScreen(vm, services);
        new Window { Content = screen, Width = 1280, Height = 760 }.Show();
        return (screen, vm, services.GetRequiredService<PlaylistsViewModel>(), services.GetRequiredService<ShellViewModel>());
    }

    private static void Press(Control c, Key key) =>
        c.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = key });

    [AvaloniaFact]
    public void A_switch_flips_and_a_number_steps_within_its_limits()
    {
        var (_, vm, _, _) = Open();
        var toggle = new SettingRowControl(vm, new SettingRow(SettingKind.Toggle, "Clock", nameof(SettingsViewModel.ShowClock)));
        var before = vm.ShowClock;
        Press(toggle, Key.Enter);
        Assert.Equal(!before, vm.ShowClock);
        Press(toggle, Key.Space);
        Assert.Equal(before, vm.ShowClock);

        var number = new SettingRowControl(vm, new SettingRow(SettingKind.Number, "Skip", nameof(SettingsViewModel.SkipSeconds), Min: 5, Max: 120, Step: 5));
        vm.SkipSeconds = 10;
        Press(number, Key.Right); Assert.Equal(15, vm.SkipSeconds);
        Press(number, Key.Left); Press(number, Key.Left); Press(number, Key.Left); Assert.Equal(5, vm.SkipSeconds);
    }

    [AvaloniaFact]
    public void A_choice_goes_to_the_next_value_with_right_and_back_with_left()
    {
        var (_, vm, _, _) = Open();
        var row = new SettingRowControl(vm, new SettingRow(SettingKind.Choice, "Sort", nameof(SettingsViewModel.VodSort)));
        var start = vm.VodSort;
        Press(row, Key.Right);
        Assert.NotEqual(start, vm.VodSort);
        Press(row, Key.Left);
        Assert.Equal(start, vm.VodSort);
    }

    [AvaloniaFact]
    public void Choosing_a_group_shows_its_rows()
    {
        var (screen, _, _, _) = Open();
        screen.Show("live");
        var rows = screen.GetVisualDescendantsOf<SettingRowControl>().ToList();
        Assert.Equal(SettingsPages.Groups.First(g => g.Key == "live").Rows.Count, rows.Count);
        Assert.Equal("live", screen.Group);
    }

    [AvaloniaFact]
    public void Add_a_source_opens_a_form_that_follows_the_kind_of_source()
    {
        var (screen, _, lists, _) = Open();
        screen.Show("playlists");
        lists.NewCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();
        Assert.True(screen.GetVisualDescendantsOf<TextBox>().Any(b => b.Watermark == "http://server:port"));
        lists.SourceType = Tellie.Core.Models.ProviderType.Stalker;
        Dispatcher.UIThread.RunJobs();
        Assert.Contains(screen.GetVisualDescendantsOf<TextBox>(), b => b.Watermark == "00:1A:79:12:34:56");
        lists.SourceType = Tellie.Core.Models.ProviderType.M3u;
        Dispatcher.UIThread.RunJobs();
        Assert.Contains(screen.GetVisualDescendantsOf<Button>(), b => (b.Content as string) == "Choose a file…");
    }

    [AvaloniaFact]
    public async Task Saving_without_an_address_says_what_is_missing()
    {
        var (screen, _, lists, _) = Open();
        lists.NewCommand.Execute(null);
        await lists.SaveCommand.ExecuteAsync(null);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("Enter the server address.", lists.FormError);
        Assert.Contains(screen.GetVisualDescendantsOf<TextBlock>(), t => t.Text == "Enter the server address.");
    }

    [AvaloniaFact]
    public void A_request_for_the_playlists_opens_the_add_form_when_there_are_none()
    {
        var (screen, _, lists, shell) = Open();
        lists.Items.Clear();
        shell.SettingsRequest = "playlists";
        var shown = screen.GetType().GetMethod("TakeRequest", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.Invoke(screen, null);
        Assert.Equal(true, shown);
        Assert.True(lists.FormOpen);
        Assert.Equal("playlists", screen.Group);
    }
}

public class PlayerBarTests
{
    private static (PlayerBar Bar, PlayerViewModel Vm) Open()
    {
        var services = LinuxServices.Build();
        var vm = services.GetRequiredService<PlayerViewModel>();
        var bar = new PlayerBar(vm);
        new Window { Content = bar, Width = 1200, Height = 200 }.Show();
        return (bar, vm);
    }

    private static string AllText(Control c) => string.Join("|", c.GetVisualDescendantsOf<TextBlock>().Where(t => t.IsVisible).Select(t => t.Text));

    [AvaloniaFact]
    public void The_bar_shows_what_is_playing_and_follows_changes()
    {
        var (bar, vm) = Open();
        vm.Title = "Harbour News 24"; vm.NowLine = "Business Tide";
        Dispatcher.UIThread.RunJobs();
        Assert.Contains("Harbour News 24", AllText(bar));
        Assert.Contains("Business Tide", AllText(bar));
        vm.Title = "Coastline One";
        Dispatcher.UIThread.RunJobs();
        Assert.Contains("Coastline One", AllText(bar));
    }

    [AvaloniaFact]
    public void The_seek_bar_and_times_appear_only_for_something_that_can_be_sought()
    {
        var (bar, vm) = Open();
        vm.CanSeek = false; Dispatcher.UIThread.RunJobs();
        Assert.False(bar.SeekBar.IsVisible);
        vm.CanSeek = true; vm.PositionMs = 725_000; vm.LengthMs = 5_400_000;
        Dispatcher.UIThread.RunJobs();
        Assert.True(bar.SeekBar.IsVisible);
        Assert.Contains("12:05", AllText(bar));
        Assert.Contains("1:30:00", AllText(bar));
    }

    [AvaloniaFact]
    public void The_play_button_says_what_it_will_do()
    {
        var (bar, vm) = Open();
        vm.IsPaused = false; Dispatcher.UIThread.RunJobs();
        Assert.Equal("Pause", bar.PlayButton.Content);
        vm.IsPaused = true; Dispatcher.UIThread.RunJobs();
        Assert.Equal("Play", bar.PlayButton.Content);
    }

    [AvaloniaFact]
    public void A_flashed_message_shows_and_goes_when_empty()
    {
        var (bar, vm) = Open();
        vm.Message = "Muted"; Dispatcher.UIThread.RunJobs();
        Assert.Contains("Muted", AllText(bar));
        vm.Message = ""; Dispatcher.UIThread.RunJobs();
        Assert.DoesNotContain("Muted", AllText(bar));
    }

    [AvaloniaFact]
    public void The_back_button_asks_to_leave()
    {
        var (bar, vm) = Open();
        var left = false; vm.CloseRequested += () => left = true;
        bar.BackButton.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Assert.True(left);
    }

    [AvaloniaFact]
    public void Live_television_has_a_live_marker_and_no_seek_bar()
    {
        var (bar, vm) = Open();
        vm.IsLive = true; vm.CanSeek = false; Dispatcher.UIThread.RunJobs();
        Assert.Contains("LIVE", AllText(bar));
        Assert.False(bar.SeekBar.IsVisible);
    }
}

public class VodScreenTests
{
    private static async Task<(VodScreen Screen, VodViewModel Vm, string Tag)> OpenAsync(Kind kind)
    {
        var services = LinuxServices.Build();
        var providers = services.GetRequiredService<Tellie.Data.ProviderRepository>();
        var cat = services.GetRequiredService<Tellie.Data.CatalogueRepository>();
        var tag = Guid.NewGuid().ToString("N")[..6];
        var pid = await providers.SaveAsync(new Provider { Name = "P" + tag, Url = "http://h" });
        await cat.AddVodAsync(pid,
            new[] { new Category { RemoteId = "1", Name = "Action", Kind = Kind.Movie }, new Category { RemoteId = "2", Name = "Drama", Kind = Kind.Series } },
            new[] { new Movie { RemoteId = "m1", Name = "Big Fight " + tag, CategoryRemoteId = "1", Plot = "Two people fight." }, new Movie { RemoteId = "m2", Name = "Night Tape " + tag, CategoryRemoteId = "1", Plot = "A tape." } },
            new[] { new Series { RemoteId = "s1", Name = "Harbour Lights " + tag, CategoryRemoteId = "2", Plot = "A town by the sea." } });
        var vm = ActivatorUtilities.CreateInstance<VodViewModel>(services, kind);
        await vm.ReloadAsync();
        var screen = new VodScreen(vm);
        new Window { Content = screen, Width = 1280, Height = 760 }.Show();
        return (screen, vm, tag);
    }

    private static async Task Until(Func<bool> done)
    {
        for (var i = 0; i < 100 && !done(); i++) { Dispatcher.UIThread.RunJobs(); await Task.Delay(30); }
        Dispatcher.UIThread.RunJobs();
        Assert.True(done(), "timed out");
    }

    private static string AllText(Control c) => string.Join("|", c.GetVisualDescendantsOf<TextBlock>().Where(t => t.IsVisible).Select(t => t.Text));

    [AvaloniaFact]
    public async Task Movies_list_their_categories_and_titles()
    {
        var (screen, vm, tag) = await OpenAsync(Kind.Movie);
        await Until(() => AllText(screen).Contains("Big Fight " + tag));
        Assert.Contains("Action", AllText(screen));
        Assert.Contains("Night Tape " + tag, AllText(screen));
    }

    [AvaloniaFact]
    public async Task Opening_a_movie_shows_its_story_and_a_play_button_and_closing_returns()
    {
        var (screen, vm, tag) = await OpenAsync(Kind.Movie);
        await Until(() => vm.Items.Any(i => i.Name.EndsWith(tag)));
        await vm.Open(vm.Items.First(i => i.Name.EndsWith(tag)));
        await Until(() => screen.GetVisualDescendantsOf<Button>().Any(b => (b.Content as string) == "Play"));
        Assert.Contains("fight", AllText(screen), StringComparison.OrdinalIgnoreCase);
        vm.CloseDetailCommand.Execute(null);
        await Until(() => !screen.GetVisualDescendantsOf<Button>().Any(b => (b.Content as string) == "Play"));
    }

    [AvaloniaFact]
    public async Task A_series_shows_its_seasons_and_episodes_once_opened()
    {
        var (screen, vm, tag) = await OpenAsync(Kind.Series);
        await Until(() => vm.Items.Any(i => i.Name.EndsWith(tag)));
        Assert.Contains("Harbour Lights " + tag, AllText(screen));
        await vm.Open(vm.Items.First(i => i.Name.EndsWith(tag)));
        await Until(() => screen.GetVisualDescendantsOf<Button>().Any(b => (b.Content as string) == "Back"));
    }

    [AvaloniaFact]
    public async Task The_filter_box_narrows_the_titles()
    {
        var (screen, vm, tag) = await OpenAsync(Kind.Movie);
        await Until(() => vm.Items.Any(i => i.Name.EndsWith(tag)));
        var box = screen.GetVisualDescendantsOf<TextBox>().First();
        box.Text = "Night Tape " + tag;
        await Until(() => vm.Items.Count == 1);
        Assert.Equal("Night Tape " + tag, vm.Items[0].Name);
    }
}

public class SearchScreenTests
{
    private static (SearchScreen Screen, SearchViewModel Vm) Open()
    {
        var services = LinuxServices.Build();
        var vm = services.GetRequiredService<SearchViewModel>();
        var screen = new SearchScreen(vm);
        new Window { Content = screen, Width = 1200, Height = 700 }.Show();
        return (screen, vm);
    }

    private static string AllText(Control c) => string.Join("|", c.GetVisualDescendantsOf<TextBlock>().Where(t => t.IsVisible).Select(t => t.Text));

    [AvaloniaFact]
    public void Typing_sets_the_query()
    {
        var (screen, vm) = Open();
        screen.GetVisualDescendantsOf<TextBox>().First().Text = "harbour";
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("harbour", vm.Query);
    }

    [AvaloniaFact]
    public void Results_are_listed_with_their_group_and_detail()
    {
        var (screen, vm) = Open();
        vm.Results.Add(new SearchResult { Group = "Channels", Title = "Harbour News 24", Detail = "Channel 1", Badge = "LIVE", Target = new Channel() });
        vm.Results.Add(new SearchResult { Group = "Movies", Title = "Harbour Lights", Detail = "2020", Badge = "MOVIE", Target = new Movie() });
        Dispatcher.UIThread.RunJobs();
        var text = AllText(screen);
        Assert.Contains("Harbour News 24", text);
        Assert.Contains("Channel 1", text);
        Assert.Contains("Movies", text);
    }

    [AvaloniaFact]
    public void The_four_kinds_can_be_switched_off_and_on()
    {
        var (screen, vm) = Open();
        var boxes = screen.GetVisualDescendantsOf<CheckBox>().ToList();
        Assert.Equal(4, boxes.Count);
        boxes[0].IsChecked = false;
        Assert.False(vm.IncludeChannels);
    }

    [AvaloniaFact]
    public void The_summary_shows()
    {
        var (screen, vm) = Open();
        vm.Summary = "3 results";
        Dispatcher.UIThread.RunJobs();
        Assert.Contains("3 results", AllText(screen));
    }
}

public class RecordingsScreenTests
{
    private static (RecordingsScreen Screen, RecordingsViewModel Vm) Open()
    {
        var services = LinuxServices.Build();
        var vm = services.GetRequiredService<RecordingsViewModel>();
        var screen = new RecordingsScreen(vm);
        new Window { Content = screen, Width = 1200, Height = 700 }.Show();
        return (screen, vm);
    }

    private static string AllText(Control c) => string.Join("|", c.GetVisualDescendantsOf<TextBlock>().Where(t => t.IsVisible).Select(t => t.Text));

    private static RecordingItem Item(string title, RecStatus status) =>
        new(new Recording { Title = title, ChannelName = "Coastline One", Status = status, ScheduledStart = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), ScheduledEnd = DateTimeOffset.UtcNow.AddHours(1).ToUnixTimeMilliseconds() });

    [AvaloniaFact]
    public void Recordings_are_listed_under_their_group()
    {
        var (screen, vm) = Open();
        vm.Items.Clear();
        vm.Items.Add(Item("Coast Tonight", RecStatus.Recording));
        vm.Items.Add(Item("Quiz Night", RecStatus.Scheduled));
        Dispatcher.UIThread.RunJobs();
        var text = AllText(screen);
        Assert.Contains("Coast Tonight", text);
        Assert.Contains("Quiz Night", text);
        Assert.Contains("Recording now", text);
        Assert.Contains("Scheduled", text);
    }

    [AvaloniaFact]
    public void With_none_it_says_so()
    {
        var (screen, vm) = Open();
        vm.Items.Clear(); vm.IsEmpty = true;
        Dispatcher.UIThread.RunJobs();
        Assert.Contains("No recordings", AllText(screen));
    }

    [AvaloniaFact]
    public void A_running_recording_offers_stop_and_delete_in_its_menu()
    {
        var (screen, vm) = Open();
        vm.Items.Clear();
        var item = Item("Coast Tonight", RecStatus.Recording);
        Assert.Equal(new[] { "Stop recording", "Remove" }, RecordingsScreen.MenuFor(item));
        Assert.Equal(new[] { "Remove" }, RecordingsScreen.MenuFor(Item("Quiz Night", RecStatus.Scheduled)));
        Assert.Contains("Show in the folder", RecordingsScreen.MenuFor(Item("Old", RecStatus.Done)));
    }
}

public class SportsScreenTests
{
    private static string AllText(Control c) => string.Join("|", c.GetVisualDescendantsOf<TextBlock>().Where(t => t.IsVisible).Select(t => t.Text));

    private static async Task Until(Func<bool> done)
    {
        for (var i = 0; i < 100 && !done(); i++) { Dispatcher.UIThread.RunJobs(); await Task.Delay(30); }
        Dispatcher.UIThread.RunJobs();
        Assert.True(done(), "timed out");
    }

    [AvaloniaFact]
    public async Task Following_lists_competitions_and_toggling_one_follows_it()
    {
        var services = LinuxServices.Build();
        var vm = services.GetRequiredService<SportsViewModel>();
        var screen = new SportsScreen(vm);
        new Window { Content = screen, Width = 1280, Height = 760 }.Show();
        var tabs = screen.GetVisualDescendantsOf<Button>().ToList();
        Assert.Equal(new[] { "Home", "Games", "Fixtures", "Tables", "Following" }, tabs.Take(5).Select(b => (string)b.Content!));
        tabs.First(b => (string)b.Content! == "Following").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        await Until(() => AllText(screen).Contains("Competitions in"));
        var league = vm.Leagues[0];
        Assert.Contains(league.Name, AllText(screen));
        var before = vm.IsFavouriteLeague(league);
        vm.ToggleFavouriteLeagueCommand.Execute(league);
        Assert.NotEqual(before, vm.IsFavouriteLeague(league));
        vm.ToggleFavouriteLeagueCommand.Execute(league);
    }

    [Fact]
    public void A_game_with_no_channel_says_so()
    {
        var g = new Tellie.Core.Sports.Game("1", "soccer/eng.1", "Premier League", DateTimeOffset.UtcNow.AddDays(-1), Tellie.Core.Sports.GameState.Post, "FT",
            new("1", "A", "A", "1", null, true), new("2", "B", "B", "0", null, false), Array.Empty<string>(), null);
        var item = new GameItem(g, false, Array.Empty<Channel>(), false, false);
        Assert.Equal(new[] { "No channel of yours shows this game" }, SportsScreen.MenuFor(item));
    }
}

public class ProgrammeMenuTests
{
    private static Tellie.Core.Models.Programme P(int startMin, int stopMin) =>
        new() { Title = "T", Start = DateTimeOffset.UtcNow.AddMinutes(startMin).ToUnixTimeMilliseconds(), Stop = DateTimeOffset.UtcNow.AddMinutes(stopMin).ToUnixTimeMilliseconds() };

    [Fact]
    public void A_programme_to_come_offers_a_reminder_and_recording()
    {
        var o = LiveScreen.MenuFor(P(30, 60), false, Tellie.Core.Recording.GuideMark.None, DateTimeOffset.UtcNow);
        Assert.Equal(new[] { "Remind me when it starts", "Record this programme" }, o);
    }

    [Fact]
    public void A_programme_with_a_reminder_offers_to_remove_it_and_one_on_now_can_be_watched()
    {
        Assert.Contains("Remove the reminder", LiveScreen.MenuFor(P(30, 60), true, Tellie.Core.Recording.GuideMark.None, DateTimeOffset.UtcNow));
        Assert.Equal("Watch now", LiveScreen.MenuFor(P(-10, 20), false, Tellie.Core.Recording.GuideMark.None, DateTimeOffset.UtcNow)[0]);
        Assert.Equal(new[] { "Play from catch-up", "Save from catch-up" }, LiveScreen.MenuFor(P(-60, -30), false, Tellie.Core.Recording.GuideMark.None, DateTimeOffset.UtcNow));
    }
}

public class SportsLineTests
{
    private static GameItem Item(Tellie.Core.Sports.GameState s) => new(new("1", "soccer/eng.1", "Premier League", DateTimeOffset.UtcNow, s, "",
        new("1", "Chelsea", "CHE", "2", null, false), new("2", "Villa", "AVL", "1", null, false), Array.Empty<string>(), null), false, Array.Empty<Channel>(), false, false);

    [Fact]
    public void Scores_show_only_once_a_game_has_started()
    {
        Assert.Equal("Chelsea  v  Villa", SportsScreen.Line(Item(Tellie.Core.Sports.GameState.Pre)));
        Assert.Equal("Chelsea  2  v  1  Villa", SportsScreen.Line(Item(Tellie.Core.Sports.GameState.Post)));
    }
}
