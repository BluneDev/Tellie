using Xunit;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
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
        var host = new Panel();
        var window = new Window { Content = host };
        Overlay.Attach(host);
        window.Show();
        backend.DialogOpened += w => Dispatcher.UIThread.Post(() =>
        {
            var buttons = ((StackPanel)((Border)w).Child!).Children.OfType<Button>().ToList();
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
        // The settings are shared by the run: a channel another test watched would start playing by itself here.
        services.GetRequiredService<SettingsStore>().Update(s => s.LastLiveChannelId = null);
        Overlay.CloseAll(); // one left open by another test takes the keys first
        var vm = services.GetRequiredService<ShellViewModel>();
        var w = new MainWindow(vm, services.GetRequiredService<PlayerService>(), services);
        w.Show();
        // Focus is shared by the whole run: left in an earlier test's text box, Back would mean "delete a character".
        w.Focusable = true;
        w.Focus();
        return (w, vm, services.GetRequiredService<SettingsStore>());
    }

    [AvaloniaFact]
    public void A_locked_app_shows_only_the_number_pad_until_the_pin_is_typed()
    {
        var services = LinuxServices.Build();
        var settings = services.GetRequiredService<SettingsStore>();
        settings.Update(s => { s.PinHash = Tellie.Core.Security.Pin.Hash("1234"); s.ParentalOn = true; s.LockApp = true; });
        try
        {
            var vm = services.GetRequiredService<ShellViewModel>();
            var w = new MainWindow(vm, services.GetRequiredService<PlayerService>(), services);
            w.Show();
            Dispatcher.UIThread.RunJobs();
            var cover = w.GetVisualDescendantsOf<LockCover>().Single();
            Assert.True(cover.IsEffectivelyVisible);
            void Press(Key key) { w.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = key }); Dispatcher.UIThread.RunJobs(); }
            foreach (var key in new[] { Key.D1, Key.D2, Key.D3, Key.D4 }) Press(key);
            Assert.True(vm.Lock.Locked);
            Assert.Equal("●●●●", vm.Lock.Dots);
            vm.Lock.Submit();
            Dispatcher.UIThread.RunJobs();
            Assert.False(vm.Lock.Locked);
            Assert.False(cover.IsEffectivelyVisible);
            w.Close();
        }
        finally { settings.Update(s => { s.PinHash = null; s.ParentalOn = false; s.LockApp = false; }); }
    }

    [AvaloniaFact]
    public void The_navigation_lists_every_page_and_choosing_one_selects_it()
    {
        var (w, vm, _) = Open();
        var buttons = w.GetVisualDescendantsOf<Button>().Where(b => b.Classes.Contains("nav")).ToList();
        Assert.Equal(vm.Pages.Count(p => p.Key != "home"), buttons.Count);
        Assert.Equal(new[] { "Live", "Movies", "Series", "SportsHub", "Recordings", "Settings", "Search" }, buttons.Select(b => ((NavItem)b.Tag!).Title)); // Home is off until asked for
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
        Assert.True(e.Handled, $"not handled: pop-up open {Overlay.IsOpen}, locked {vm.Lock.Locked}");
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

    [AvaloniaFact]
    public void A_held_Up_stops_on_the_first_channel_even_when_the_list_wraps()
    {
        var g = Make();
        g.WrapRows = true;
        var asked = 0;
        g.TopEdge += () => asked++;
        void Down(Key key) => g.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = key });
        Press(g, Key.Down);
        Down(Key.Up); Down(Key.Up); Down(Key.Up); // held: one press, then its repeats
        Assert.Equal(1, g.Channel!.Id);
        Assert.Equal(0, asked);
        g.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyUpEvent, Key = Key.Up });
        Press(g, Key.Up); // let go and press again for the menu
        Assert.Equal(1, asked);
    }
}

/// <summary>The guide as it is used: inside the window, which sees every key before the guide does.</summary>
public class GuideInTheWindowTests
{
    [AvaloniaFact]
    public async Task The_arrows_move_about_the_guide_in_the_window()
    {
        var services = LinuxServices.Build();
        var providers = services.GetRequiredService<Tellie.Data.ProviderRepository>();
        var id = await providers.SaveAsync(new Provider { Name = "Arrows " + Guid.NewGuid().ToString("N")[..6], Url = "http://h" });
        await services.GetRequiredService<Tellie.Data.CatalogueRepository>().SaveCatalogueAsync(id, new Tellie.Data.CatalogueData
            { Kinds = { Kind.Live }, Channels = Enumerable.Range(1, 5).Select(i => new Channel { ProviderId = id, RemoteId = "c" + i, Name = "Arrow " + i, StreamUrl = "http://h/" + i }).ToList() });
        var vm = services.GetRequiredService<ShellViewModel>();
        var window = new MainWindow(vm, services.GetRequiredService<PlayerService>(), services) { Width = 1280, Height = 720 };
        window.Show();
        try
        {
            vm.Selected = vm.Pages.First(p => p.Key == "live");
            var guide = ((LiveScreen)window.CurrentPage!).Guide;
            for (var i = 0; i < 400 && guide.Navigator.Channels.Count < 5; i++) { Dispatcher.UIThread.RunJobs(); await Task.Delay(10); }
            guide.Focus();
            Dispatcher.UIThread.RunJobs();
            void Press(Key key)
            {
                guide.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = key });
                guide.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyUpEvent, Key = key });
                Dispatcher.UIThread.RunJobs();
            }
            var start = guide.Navigator.Row;
            Press(Key.Down);
            Assert.Equal(start + 1, guide.Navigator.Row);
            Press(Key.Down);
            Assert.Equal(start + 2, guide.Navigator.Row);
            Press(Key.Up);
            Assert.Equal(start + 1, guide.Navigator.Row);
            var time = guide.Navigator.CursorTime;
            Press(Key.Right);
            Assert.True(guide.Navigator.CursorTime > time, "Right did not move the cursor on in time");
            Assert.True(guide.IsFocused);
        }
        finally
        {
            window.Close();
            await providers.DeleteAsync(id);
        }
    }
}

public class PlayerScreenTests
{
    private static (PlayerScreen Player, PlayerViewModel Vm) Open()
    {
        var services = LinuxServices.Build();
        var vm = services.GetRequiredService<PlayerViewModel>();
        var player = new PlayerScreen(vm, services);
        new Window { Content = player, Width = 960, Height = 540 }.Show();
        player.Activate();
        Dispatcher.UIThread.RunJobs();
        return (player, vm);
    }

    private static string AllText(Control c) => string.Join("|", c.GetVisualDescendantsOf<TextBlock>().Where(t => t.IsEffectivelyVisible).Select(t => t.Text));
    private static object? Lit(Control c) => TopLevel.GetTopLevel(c)!.FocusManager!.GetFocusedElement();

    private static bool Press(PlayerScreen player, Key key)
    {
        var used = player.HandleKey(key, KeyModifiers.None);
        Dispatcher.UIThread.RunJobs();
        return used;
    }

    [AvaloniaFact]
    public void The_controls_come_up_with_the_highlight_on_pause()
    {
        var (player, _) = Open();
        Assert.True(player.ControlsShown);
        Assert.Same(player.PlayButton, Lit(player));
        Assert.Contains("Nothing is playing", AllText(player));
    }

    [AvaloniaFact]
    public void Arrows_move_between_the_buttons()
    {
        var (player, _) = Open();
        Assert.True(Press(player, Key.Right));
        Assert.NotSame(player.PlayButton, Lit(player));
        Assert.True(Press(player, Key.Left));
        Assert.Same(player.PlayButton, Lit(player));
    }

    [AvaloniaFact]
    public void Back_puts_the_controls_away_and_a_second_back_leaves()
    {
        var (player, vm) = Open();
        vm.HasContent = true;
        var left = false; vm.CloseRequested += () => left = true;
        Press(player, Key.Escape);
        Assert.False(player.ControlsShown);
        Assert.False(left);
        Press(player, Key.Escape);
        Assert.True(left);
    }

    [AvaloniaFact]
    public void Enter_brings_the_controls_back()
    {
        var (player, vm) = Open();
        vm.HasContent = true;
        Press(player, Key.Escape);
        Assert.True(Press(player, Key.Enter));
        Assert.True(player.ControlsShown);
    }

    [AvaloniaFact]
    public void A_flashed_message_shows_and_goes_when_empty()
    {
        var (player, vm) = Open();
        vm.Message = "Muted"; Dispatcher.UIThread.RunJobs();
        Assert.Contains("Muted", AllText(player));
        vm.Message = ""; Dispatcher.UIThread.RunJobs();
        Assert.DoesNotContain("Muted", AllText(player));
    }

    [AvaloniaFact]
    public void Back_closes_the_volume_slider_before_anything_else()
    {
        var (player, vm) = Open();
        vm.HasContent = true;
        player.Peek(); Dispatcher.UIThread.RunJobs();
        Assert.True(player.VolumeOpen);
        Press(player, Key.Escape);
        Assert.False(player.VolumeOpen);
        Assert.True(player.ControlsShown);
    }

    [AvaloniaFact]
    public void The_scroll_wheel_changes_the_volume()
    {
        var (player, vm) = Open();
        vm.HasContent = true; vm.Volume = 50;
        var window = (Window)TopLevel.GetTopLevel(player)!;
        void Turn(double notches) { window.MouseWheel(new Point(480, 150), new Vector(0, notches)); Dispatcher.UIThread.RunJobs(); }
        Turn(1);
        Assert.Equal(55, vm.Volume);
        Turn(-0.5); // a touchpad sends parts of a notch
        Assert.Equal(55, vm.Volume);
        Turn(-0.5);
        Assert.Equal(50, vm.Volume);
    }

    [AvaloniaTheory]
    [InlineData(63, 1, 65)]   // the slider can leave it anywhere: a turn lands on the next 5%
    [InlineData(63, -1, 60)]
    [InlineData(65, -1, 60)]
    [InlineData(3, -1, 0)]
    [InlineData(148, 1, 150)]
    public void The_scroll_wheel_lands_on_steps_of_five(int from, double notches, int to)
    {
        var (player, vm) = Open();
        vm.HasContent = true; vm.Volume = from;
        var window = (Window)TopLevel.GetTopLevel(player)!;
        window.MouseWheel(new Point(480, 150), new Vector(0, notches)); Dispatcher.UIThread.RunJobs();
        Assert.Equal(to, vm.Volume);
    }

    [AvaloniaFact]
    public void P_asks_for_the_pop_out_window()
    {
        var (player, vm) = Open();
        vm.HasContent = true;
        var asked = false; player.PopOutRequested = () => asked = true;
        Assert.True(Press(player, Key.P));
        Assert.True(asked);
    }

    [AvaloniaFact]
    public void The_back_button_asks_to_leave()
    {
        var (player, vm) = Open();
        var left = false; vm.CloseRequested += () => left = true;
        player.BackButton.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Assert.True(left);
    }

    [AvaloniaFact]
    public void The_more_menu_has_the_same_choices_as_on_Windows()
    {
        var (player, _) = Open();
        var host = new Panel();
        var window = new Window { Content = host, Width = 960, Height = 540 };
        Overlay.Attach(host);
        window.Show();
        player.ShowMoreMenu();
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(new[] { "Subtitles", "Audio", "Picture shape", "Sleep timer", "Show stats" }, TvMenu.Rows.Select(r => ((MenuEntry)r.Tag!).Label));
        TvMenu.Close();
    }

    [AvaloniaFact]
    public void The_scoreboard_lists_scores_and_a_table_over_the_picture()
    {
        var (player, _) = Open();
        player.PeekScoreboard(); Dispatcher.UIThread.RunJobs();
        Assert.Contains("Northgate Rovers", AllText(player.ScorePanel));
        Assert.Contains("Pts", AllText(player.ScorePanel));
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
    public async Task Mark_watched_is_off_until_switched_on_and_takes_the_title_out_of_Continue_watching()
    {
        var services = LinuxServices.Build();
        var store = services.GetRequiredService<Tellie.Core.Settings.SettingsStore>();
        var providers = services.GetRequiredService<Tellie.Data.ProviderRepository>();
        var cat = services.GetRequiredService<Tellie.Data.CatalogueRepository>();
        var user = services.GetRequiredService<Tellie.Data.UserDataRepository>();
        var tag = Guid.NewGuid().ToString("N")[..6];
        var pid = await providers.SaveAsync(new Provider { Name = "P" + tag, Url = "http://h" });
        await cat.AddVodAsync(pid,
            new[] { new Category { RemoteId = "1", Name = "Halves", Kind = Kind.Movie } },
            new[] { new Movie { RemoteId = "m1", Name = "Half Seen " + tag, CategoryRemoteId = "1" } },
            Array.Empty<Series>());
        var film = (await cat.GetMoviesAsync(null, pid, Tellie.Data.CatalogueRepository.VodSortKey.Added)).Single();
        await user.SaveProgressAsync(new Progress { ProviderId = pid, Kind = Kind.Movie, ItemId = film.Id, PositionMs = 60_000, DurationMs = 600_000 });
        var vm = ActivatorUtilities.CreateInstance<VodViewModel>(services, Kind.Movie);
        await vm.ReloadAsync();
        var screen = new VodScreen(vm, services); // it reads the settings through these
        var window = new Window { Content = screen, Width = 1280, Height = 760 };
        window.Show();
        try
        {
            bool Continuing() => screen.GetVisualDescendantsOf<Button>().Any(b => (b.Tag as VodItem)?.Id == film.Id
                && Avalonia.VisualTree.VisualExtensions.GetVisualAncestors(b).OfType<Panel>().Any(p => p.Children.OfType<TextBlock>().Any(x => x.Text == "Continue watching")));
            Button? Mark() => screen.GetVisualDescendantsOf<Button>().FirstOrDefault(b => (b.Content as string) == "Mark watched");
            bool OnPage() => screen.GetVisualDescendantsOf<Button>().Any(b => (b.Content as string) is "★" or "☆");
            await Until(Continuing);

            await vm.Open(new VodItem(film, false));
            await Until(OnPage);
            Assert.Null(Mark()); // off unless asked for

            vm.CloseDetailCommand.Execute(null); Dispatcher.UIThread.RunJobs();
            store.Update(s => s.MarkWatchedButtons = true);
            await vm.Open(new VodItem(film, false));
            await Until(() => Mark() != null);
            Mark()!.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            await Until(() => screen.GetVisualDescendantsOf<Button>().Any(b => (b.Content as string) == "✓  Watched"));
            vm.CloseDetailCommand.Execute(null); Dispatcher.UIThread.RunJobs();
            await Until(() => !Continuing());
        }
        finally
        {
            store.Update(s => s.MarkWatchedButtons = false);
            window.Close();
            await providers.DeleteAsync(pid);
        }
    }

    [AvaloniaFact]
    public async Task Opening_a_movie_shows_its_story_and_a_play_button_and_closing_returns()
    {
        var (screen, vm, tag) = await OpenAsync(Kind.Movie);
        await Until(() => vm.Items.Any(i => i.Name.EndsWith(tag)));
        await vm.Open(vm.Items.First(i => i.Name.EndsWith(tag)));
        await Until(() => screen.GetVisualDescendantsOf<Button>().Any(b => (b.Content as string) == "▶  Play"));
        Assert.Contains("fight", AllText(screen), StringComparison.OrdinalIgnoreCase);
        vm.CloseDetailCommand.Execute(null);
        await Until(() => !screen.GetVisualDescendantsOf<Button>().Any(b => (b.Content as string) == "▶  Play"));
    }

    [AvaloniaFact]
    public async Task A_title_page_has_a_trailer_button_only_when_there_is_a_trailer()
    {
        const string link = "https://www.youtube.com/watch?v=dQw4w9WgXcQ";
        var (screen, vm, tag) = await OpenAsync(Kind.Movie);
        bool Button(string label) => screen.GetVisualDescendantsOf<Button>().Any(b => (b.Content as string) == label);
        await Until(() => vm.Items.Count(i => i.Name.EndsWith(tag)) == 2);
        var with = vm.Items.First(i => i.Name == "Big Fight " + tag);
        ((Movie)with.Model).Trailer = link;
        await vm.Open(with);
        await Until(() => Button("Trailer"));

        vm.CloseDetailCommand.Execute(null); Dispatcher.UIThread.RunJobs();
        await vm.Open(vm.Items.First(i => i.Name == "Night Tape " + tag));
        await Until(() => Button("▶  Play"));
        await Task.Delay(300); Dispatcher.UIThread.RunJobs();
        Assert.False(Button("Trailer")); // nor the last film's
        vm.CloseDetailCommand.Execute(null); Dispatcher.UIThread.RunJobs();
        ((Window)TopLevel.GetTopLevel(screen)!).Close();

        var (shows, series, mark) = await OpenAsync(Kind.Series);
        await Until(() => series.Items.Any(i => i.Name.EndsWith(mark)));
        var show = series.Items.First(i => i.Name.EndsWith(mark));
        ((Series)show.Model).Trailer = link;
        await series.Open(show);
        await Until(() => shows.GetVisualDescendantsOf<Button>().Any(b => (b.Content as string) == "Trailer"));
        ((Window)TopLevel.GetTopLevel(shows)!).Close();

        var providers = LinuxServices.Build().GetRequiredService<Tellie.Data.ProviderRepository>();
        foreach (var p in (await providers.ListAsync()).Where(p => p.Name == "P" + tag || p.Name == "P" + mark)) await providers.DeleteAsync(p.Id);
    }

    [AvaloniaFact]
    public async Task A_film_can_be_hidden_from_its_page_and_shown_again_from_Hidden()
    {
        var (screen, vm, tag) = await OpenAsync(Kind.Movie);
        var tape = "Night Tape " + tag;
        Button? Labelled(string label) => screen.GetVisualDescendantsOf<Button>().FirstOrDefault(b => (b.Content as string) == label);
        void Press(string label) => Labelled(label)!.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Avalonia.Controls.Button.ClickEvent));
        bool Listed() => vm.Items.Any(i => i.Name == tape);
        await Until(Listed);
        Assert.DoesNotContain(vm.Categories, c => c.Key == "hidden"); // nothing hidden, nothing to list

        await vm.Open(vm.Items.First(i => i.Name == tape));
        await Until(() => Labelled("Hide") != null);
        Press("Hide");
        await Until(() => !vm.DetailOpen && !Listed() && vm.Categories.Any(c => c.Key == "hidden"));
        Assert.Contains(vm.Items, i => i.Name == "Big Fight " + tag);

        vm.SelectedCategory = vm.Categories.First(c => c.Key == "hidden");
        await Until(() => Listed() && vm.Items.All(i => ((Movie)i.Model).Hidden));
        await vm.Open(vm.Items.First(i => i.Name == tape));
        await Until(() => Labelled("Show again") != null);
        Press("Show again");
        await Until(() => !vm.DetailOpen && !vm.Categories.Any(c => c.Key == "hidden") && vm.SelectedCategory?.Key == "all" && Listed());

        var host = new Panel();
        new Window { Content = host, Width = 960, Height = 540 }.Show();
        Overlay.Attach(host);
        Button? Poster() => screen.GetVisualDescendantsOf<Button>().FirstOrDefault(b => (b.Tag as VodItem)?.Name == tape);
        await Until(() => Poster() != null); // back in its row
        var poster = Poster()!;
        poster.RaiseEvent(new Avalonia.Input.KeyEventArgs { RoutedEvent = Avalonia.Input.InputElement.KeyDownEvent, Key = Avalonia.Input.Key.Apps });
        Dispatcher.UIThread.RunJobs();
        Assert.Contains(TvMenu.Rows, r => ((MenuEntry)r.Tag!).Label == "Hide");
        TvMenu.Close();

        ((Window)TopLevel.GetTopLevel(screen)!).Close();
        var providers = LinuxServices.Build().GetRequiredService<Tellie.Data.ProviderRepository>();
        foreach (var p in (await providers.ListAsync()).Where(p => p.Name == "P" + tag)) await providers.DeleteAsync(p.Id);
    }

    [AvaloniaFact]
    public async Task More_like_this_stays_put_while_the_movie_page_refreshes()
    {
        var (screen, vm, tag) = await OpenAsync(Kind.Movie);
        await Until(() => vm.Items.Any(i => i.Name.EndsWith(tag)));
        await vm.Open(vm.Items.First(i => i.Name.EndsWith(tag)));
        await Until(() => AllText(screen).Contains("More like this"));
        var row = screen.DetailBottom.Children.ToList();

        await vm.ToggleFavouriteCommand.ExecuteAsync(null);
        await Until(() => screen.GetVisualDescendantsOf<Button>().Any(b => (b.Content as string) == "★"));
        await Task.Delay(300); Dispatcher.UIThread.RunJobs();
        Assert.Equal(row, screen.DetailBottom.Children.ToList()); // the very same controls: nothing was taken away and redrawn

        // Left behind, the favourite and the window upset the tests that run after this one.
        await vm.ToggleFavouriteCommand.ExecuteAsync(null);
        vm.CloseDetailCommand.Execute(null); Dispatcher.UIThread.RunJobs();
        ((Window)TopLevel.GetTopLevel(screen)!).Close(); Dispatcher.UIThread.RunJobs();
        var providers = LinuxServices.Build().GetRequiredService<Tellie.Data.ProviderRepository>();
        await providers.DeleteAsync((await providers.ListAsync()).First(p => p.Name == "P" + tag).Id); // the tests share the database
    }

    [AvaloniaFact]
    public async Task A_movie_page_shows_who_is_in_it_in_place_of_more_like_this()
    {
        var (screen, vm, tag) = await OpenAsync(Kind.Movie);
        await Until(() => vm.Items.Any(i => i.Name.EndsWith(tag)));
        var item = vm.Items.First(i => i.Name.EndsWith(tag));
        ((Tellie.Core.Models.Movie)item.Model).Cast = "Ann Shore, Bo Lee";
        await vm.Open(item);
        await Until(() => AllText(screen).Contains("Bo Lee"));
        await Task.Delay(300); Dispatcher.UIThread.RunJobs();
        var text = AllText(screen);
        Assert.Contains("Ann Shore", text);
        Assert.Contains("AS", text);
        Assert.DoesNotContain("More like this", text);
        Assert.DoesNotContain("Cast:", text); // not said twice
        Assert.Equal(new[] { "Ann Shore", "Bo Lee" }, vm.People!.Select(p => p.Name));

        // As TMDB gives them: with a role under the name.
        var row = screen.CastRow(new[] { new Tellie.Core.Vod.CastMember("Cy Marsh", "Kit Vale") });
        screen.DetailBottom.Children.Clear();
        screen.DetailBottom.Children.Add(row);
        Dispatcher.UIThread.RunJobs();
        Assert.Contains("Kit Vale", AllText(screen));
        vm.CloseDetailCommand.Execute(null); Dispatcher.UIThread.RunJobs();
        ((Window)TopLevel.GetTopLevel(screen)!).Close(); Dispatcher.UIThread.RunJobs();
        var providers = LinuxServices.Build().GetRequiredService<Tellie.Data.ProviderRepository>();
        await providers.DeleteAsync((await providers.ListAsync()).First(p => p.Name == "P" + tag).Id); // the tests share the database
    }

    [AvaloniaFact]
    public async Task A_series_shows_its_seasons_and_episodes_once_opened()
    {
        var (screen, vm, tag) = await OpenAsync(Kind.Series);
        await Until(() => vm.Items.Any(i => i.Name.EndsWith(tag)));
        await Until(() => AllText(screen).Contains("Harbour Lights " + tag)); // drawn a moment after the list is read
        await vm.Open(vm.Items.First(i => i.Name.EndsWith(tag)));
        await Until(() => screen.GetVisualDescendantsOf<Button>().Any(b => (b.Content as string) == "◀ Back"));
    }

    [AvaloniaFact]
    public async Task Scrolling_to_the_end_of_a_long_category_brings_more_titles()
    {
        var services = LinuxServices.Build();
        var tag = Guid.NewGuid().ToString("N")[..6];
        var providers = services.GetRequiredService<Tellie.Data.ProviderRepository>();
        var pid = await providers.SaveAsync(new Provider { Name = "P" + tag, Url = "http://h" });
        await services.GetRequiredService<Tellie.Data.CatalogueRepository>().AddVodAsync(pid,
            new[] { new Category { RemoteId = "1", Name = "Long " + tag, Kind = Kind.Movie } },
            Enumerable.Range(0, 400).Select(i => new Movie { RemoteId = "m" + i, Name = $"Title {i:000} {tag}", CategoryRemoteId = "1" }).ToArray(),
            Array.Empty<Series>());
        var vm = ActivatorUtilities.CreateInstance<VodViewModel>(services, Kind.Movie);
        await vm.ReloadAsync();
        var screen = new VodScreen(vm);
        new Window { Content = screen, Width = 1280, Height = 760 }.Show();

        Button? all = null;
        await Until(() => (all = screen.GetVisualDescendantsOf<Button>().FirstOrDefault(b => ToolTip.GetTip(b) as string == "Show every title in Long " + tag)) != null);
        all!.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        ScrollViewer? grid = null;
        await Until(() => (grid = screen.GetVisualDescendantsOf<ScrollViewer>().FirstOrDefault(s => s.IsEffectivelyVisible && s.Content is WrapPanel)) != null
                          && grid.Extent.Height > grid.Viewport.Height);
        var first = vm.Items.Count;
        Assert.True(first < 400, "the whole category came at once, so there is nothing to check");

        grid!.Offset = new Avalonia.Vector(0, grid.Extent.Height); // as the wheel or a drag would, with no poster focused
        await Until(() => vm.Items.Count > first);
        await providers.DeleteAsync(pid); // the tests share the database: 400 titles would push other tests' off the first page
    }

    [AvaloniaFact]
    public async Task Posters_far_off_screen_let_their_pictures_go_and_take_them_back()
    {
        var services = LinuxServices.Build();
        var tag = Guid.NewGuid().ToString("N")[..6];
        var picture = Path.Combine(Path.GetTempPath(), $"poster-{tag}.png");
        using (var bitmap = new Avalonia.Media.Imaging.RenderTargetBitmap(new Avalonia.PixelSize(20, 30))) bitmap.Save(picture);
        var providers = services.GetRequiredService<Tellie.Data.ProviderRepository>();
        var pid = await providers.SaveAsync(new Provider { Name = "P" + tag, Url = "http://h" });
        await services.GetRequiredService<Tellie.Data.CatalogueRepository>().AddVodAsync(pid,
            new[] { new Category { RemoteId = "1", Name = "Tall " + tag, Kind = Kind.Movie } },
            Enumerable.Range(0, 140).Select(i => new Movie { RemoteId = "m" + i, Name = $"Tile {i:000} {tag}", CategoryRemoteId = "1", Poster = picture }).ToArray(),
            Array.Empty<Series>());
        var vm = ActivatorUtilities.CreateInstance<VodViewModel>(services, Kind.Movie);
        await vm.ReloadAsync();
        var screen = new VodScreen(vm);
        new Window { Content = screen, Width = 1280, Height = 760 }.Show();

        Button? all = null;
        await Until(() => (all = screen.GetVisualDescendantsOf<Button>().FirstOrDefault(b => ToolTip.GetTip(b) as string == "Show every title in Tall " + tag)) != null);
        all!.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        ScrollViewer? grid = null;
        await Until(() => (grid = screen.GetVisualDescendantsOf<ScrollViewer>().FirstOrDefault(s => s.IsEffectivelyVisible && s.Content is WrapPanel)) != null
                          && grid.Extent.Height > grid.Viewport.Height * 3);
        LogoImage First() => ((WrapPanel)grid!.Content!).Children[0].GetVisualDescendantsOf<LogoImage>().First();
        await Until(() => First().Source != null);

        grid!.Offset = new Avalonia.Vector(0, grid.Extent.Height);
        await Until(() => First().Source == null);
        grid.Offset = default;
        await Until(() => First().Source != null);

        await providers.DeleteAsync(pid);
        File.Delete(picture);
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
    public async Task The_settings_page_lists_competitions_to_follow()
    {
        var services = LinuxServices.Build();
        var vm = services.GetRequiredService<SportsViewModel>();
        var screen = new SportsScreen(vm);
        new Window { Content = screen, Width = 960, Height = 540 }.Show();
        Button Named(string label) => screen.GetVisualDescendantsOf<Button>().First(b => (b.Content as string) == label);
        void Click(string label) => Named(label).RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        await Until(() => screen.GetVisualDescendantsOf<Button>().Any(b => (b.Content as string) == "SportsHub settings"));
        foreach (var tab in new[] { "My Sport", "Games", "Standings" }) Assert.NotNull(Named(tab));
        Click("SportsHub settings");
        await Until(() => screen.GetVisualDescendantsOf<Button>().Any(b => (b.Content as string) == "My competitions"));
        Click("My competitions");
        await Until(() => AllText(screen).Contains(vm.Leagues[0].Name));
        Assert.True(screen.HandleBack()); // back to the home page
    }

    [AvaloniaFact]
    public async Task Games_are_full_width_lines_one_under_another_as_on_My_Sport()
    {
        var folder = Directory.CreateTempSubdirectory("tellie-games").FullName;
        File.WriteAllText(Path.Combine(folder, "games.json"), """
            {"events":[
              {"id":"g1","date":"2026-12-30T15:00Z","status":{"type":{"state":"in","shortDetail":"67'"}},"competitions":[{"competitors":[
                {"homeAway":"home","score":"2","team":{"id":"1","displayName":"Chelsea"}},{"homeAway":"away","score":"1","team":{"id":"2","displayName":"Villa"}}]}]},
              {"id":"g2","date":"2026-12-30T17:30Z","status":{"type":{"state":"pre","shortDetail":""}},"competitions":[{"competitors":[
                {"homeAway":"home","team":{"id":"3","displayName":"Leeds"}},{"homeAway":"away","team":{"id":"4","displayName":"Everton"}}]}]}
            ]}
            """);
        File.WriteAllText(Path.Combine(folder, "standings.json"), "{}");
        var vm = LinuxServices.Build().GetRequiredService<SportsViewModel>();
        vm.SampleFolder = folder;
        var screen = new SportsScreen(vm);
        var window = new Window { Content = screen, Width = 960, Height = 540 };
        window.Show();
        try
        {
            Button? Tagged(string tag) => screen.GetVisualDescendantsOf<Button>().FirstOrDefault(b => b.Tag as string == tag);
            await Until(() => screen.GetVisualDescendantsOf<Button>().Any(b => (b.Content as string) == "Games"));
            screen.GetVisualDescendantsOf<Button>().First(b => (b.Content as string) == "Games").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            await Until(() => Tagged("gameg1")?.Bounds.Width > 0 && Tagged("gameg2")?.Bounds.Width > 0);
            var live = Tagged("gameg1")!;
            var later = Tagged("gameg2")!;
            Assert.True(live.Bounds.Width > 800, $"a line is {live.Bounds.Width} wide");
            var first = Avalonia.VisualExtensions.TranslatePoint(live, default, screen)!.Value;
            var second = Avalonia.VisualExtensions.TranslatePoint(later, default, screen)!.Value;
            Assert.Equal(first.X, second.X);
            Assert.True(second.Y > first.Y);
            var words = string.Join("|", live.GetVisualDescendantsOf<TextBlock>().Select(t => t.Text));
            foreach (var expected in new[] { "67'", "Chelsea", "2 – 1", "Villa" }) Assert.Contains(expected, words);
        }
        finally
        {
            window.Close();
        }
    }
}

public class SearchClearsTests
{
    [AvaloniaFact]
    public async Task What_was_typed_in_a_search_box_is_gone_once_you_move_to_another_page()
    {
        var services = LinuxServices.Build();
        var vm = services.GetRequiredService<ShellViewModel>();
        var window = new MainWindow(vm, services.GetRequiredService<PlayerService>(), services) { Width = 960, Height = 540 };
        window.Show();
        try
        {
            async Task Go(string key)
            {
                vm.Selected = vm.Pages.First(p => p.Key == key);
                for (var i = 0; i < 5; i++) { Dispatcher.UIThread.RunJobs(); await Task.Delay(20); }
            }
            foreach (var key in new[] { "movies", "series", "search" })
            {
                await Go(key);
                var box = Assert.IsAssignableFrom<Control>(window.CurrentPage).GetVisualDescendantsOf<TextBox>().First();
                box.Text = "abc";
                Dispatcher.UIThread.RunJobs();
                await Go("live");
                await Go(key);
                Assert.True(string.IsNullOrEmpty(box.Text), $"the {key} box still says {box.Text}");
            }

            // Find a team, in SportsHub, too.
            await Go("sports");
            var sports = Assert.IsType<SportsScreen>(window.CurrentPage);
            var find = sports.GetVisualDescendantsOf<Button>().First(b => b.GetVisualDescendantsOf<TextBlock>().Any(t => t.Text == "Find a team"));
            find.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            TextBox? Teams() => sports.GetVisualDescendantsOf<TextBox>().FirstOrDefault(b => b.Tag as string == "teamsearch");
            for (var i = 0; i < 20 && Teams() == null; i++) { Dispatcher.UIThread.RunJobs(); await Task.Delay(20); }
            Teams()!.Text = "abc";
            Dispatcher.UIThread.RunJobs();
            await Go("live");
            await Go("sports");
            Assert.True(string.IsNullOrEmpty(Teams()?.Text), $"Find a team still says {Teams()?.Text}");
        }
        finally
        {
            window.Close();
        }
    }
}

public class SportsLineTests
{
    private static GameItem Item(Tellie.Core.Sports.GameState s) => new(new("1", "soccer/eng.1", "Premier League", DateTimeOffset.UtcNow, s, "",
        new("1", "Chelsea", "CHE", "2", null, false), new("2", "Villa", "AVL", "1", null, false), Array.Empty<string>(), null), false, Array.Empty<Channel>(), false, false);

    [Fact]
    public void Scores_show_only_once_a_game_has_started()
    {
        Assert.Equal("v", SportsScreen.Score(Item(Tellie.Core.Sports.GameState.Pre)));
        Assert.Equal("2 – 1", SportsScreen.Score(Item(Tellie.Core.Sports.GameState.Post)));
    }
}

public class SearchScreenTests
{
    private static (SearchScreen Screen, SearchViewModel Vm) Open()
    {
        var services = LinuxServices.Build();
        var vm = services.GetRequiredService<SearchViewModel>();
        var screen = new SearchScreen(vm);
        new Window { Content = screen, Width = 960, Height = 540 }.Show();
        return (screen, vm);
    }

    private static string AllText(Control c) => string.Join("|", c.GetVisualDescendantsOf<TextBlock>().Where(t => t.IsVisible).Select(t => t.Text));

    [AvaloniaFact]
    public void Typing_sets_the_query_and_back_clears_it()
    {
        var (screen, vm) = Open();
        var box = screen.GetVisualDescendantsOf<TextBox>().First();
        box.Text = "harbour";
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("harbour", vm.Query);
        Assert.True(screen.HandleBack());
        Dispatcher.UIThread.RunJobs(); // the box reports its change afterwards
        Assert.Equal("", vm.Query);
        Assert.False(screen.HandleBack());
    }

    [AvaloniaFact]
    public void Results_are_shown_as_tiles_under_their_kind()
    {
        var (screen, vm) = Open();
        screen.GetVisualDescendantsOf<TextBox>().First().Text = "harbour";
        vm.Results.Add(new SearchResult { Group = "Channels", Title = "Harbour News 24", Detail = "Channel 1", Badge = "LIVE", Target = new Channel() });
        vm.Results.Add(new SearchResult { Group = "Movies", Title = "Harbour Lights", Detail = "2020", Badge = "MOVIE", Target = new Movie() });
        Dispatcher.UIThread.RunJobs();
        var text = AllText(screen);
        Assert.Contains("Harbour News 24", text);
        Assert.Contains("Channel 1", text);
        Assert.Contains("Harbour Lights", text);
        Assert.Contains("No series found", text);
    }

    [AvaloniaFact]
    public void The_filter_offers_the_four_kinds()
    {
        var (screen, vm) = Open();
        var host = new Panel();
        new Window { Content = host, Width = 960, Height = 540 }.Show();
        Overlay.Attach(host);
        screen.GetVisualDescendantsOf<Button>().First(b => b.Content as string == "Filter ▾").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(4, TvMenu.Rows.Count);
        TvMenu.Rows[0].RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Assert.False(vm.IncludeChannels);
    }
}

public class RecordingsScreenTests
{
    private static (RecordingsScreen Screen, RecordingsViewModel Vm) Open()
    {
        var services = LinuxServices.Build();
        var vm = services.GetRequiredService<RecordingsViewModel>();
        var screen = new RecordingsScreen(vm);
        new Window { Content = screen, Width = 960, Height = 540 }.Show();
        return (screen, vm);
    }

    private static string AllText(Control c) => string.Join("|", c.GetVisualDescendantsOf<TextBlock>().Where(t => t.IsVisible).Select(t => t.Text));

    private static RecordingItem Item(string title, RecStatus status) =>
        new(new Recording { Title = title, ChannelName = "Coastline One", Status = status, ScheduledStart = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), ScheduledEnd = DateTimeOffset.UtcNow.AddHours(1).ToUnixTimeMilliseconds() });

    [AvaloniaFact]
    public void Recordings_are_listed_with_their_state()
    {
        var (screen, vm) = Open();
        vm.Items.Clear();
        vm.Items.Add(Item("Coast Tonight", RecStatus.Recording));
        vm.Items.Add(Item("Quiz Night", RecStatus.Scheduled));
        Dispatcher.UIThread.RunJobs();
        var text = AllText(screen);
        Assert.Contains("Coast Tonight", text);
        Assert.Contains("Quiz Night", text);
        Assert.Contains("Recording · ends", text);
        Assert.Contains("Scheduled", text);
    }

    [AvaloniaFact]
    public void With_none_it_says_so()
    {
        var (screen, vm) = Open();
        vm.Items.Clear(); vm.IsEmpty = true;
        Dispatcher.UIThread.RunJobs();
        Assert.Contains("Nothing recorded or scheduled yet", AllText(screen));
    }

    [AvaloniaFact]
    public void The_menu_depends_on_the_state()
    {
        Assert.Equal(new[] { "Stop recording", "Delete" }, RecordingsScreen.MenuFor(Item("Coast Tonight", RecStatus.Recording)));
        Assert.Equal(new[] { "Cancel recording" }, RecordingsScreen.MenuFor(Item("Quiz Night", RecStatus.Scheduled)));
        Assert.Equal(new[] { "Delete" }, RecordingsScreen.MenuFor(Item("Old", RecStatus.Failed)));
    }
}

public class SettingsScreenTests
{
    private static (SettingsScreen Screen, SettingsViewModel Vm, PlaylistsViewModel Lists, ShellViewModel Shell) Open()
    {
        var services = LinuxServices.Build();
        var vm = services.GetRequiredService<SettingsViewModel>();
        var screen = new SettingsScreen(vm, services);
        new Window { Content = screen, Width = 960, Height = 540 }.Show();
        Dispatcher.UIThread.RunJobs();
        return (screen, vm, services.GetRequiredService<PlaylistsViewModel>(), services.GetRequiredService<ShellViewModel>());
    }

    private static Button Row(SettingsScreen screen, string tag) => screen.GetVisualDescendantsOf<Button>().First(b => b.Tag as string == tag);

    [AvaloniaFact]
    public void Tmdb_has_a_settings_section_of_its_own()
    {
        var (screen, _, _, _) = Open();
        screen.Show("tmdb"); Dispatcher.UIThread.RunJobs();
        Assert.True(Shows(screen, "Your TMDB Key"));
        screen.Show("channels"); Dispatcher.UIThread.RunJobs();
        Assert.False(Shows(screen, "Your TMDB Key"));
    }

    private static void Click(Button b)
    {
        b.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Dispatcher.UIThread.RunJobs();
    }

    private static bool Shows(SettingsScreen screen, string text) => screen.GetVisualDescendantsOf<TextBlock>().Any(t => t.Text == text);

    [AvaloniaFact]
    public void A_switch_row_flips_the_setting()
    {
        var (screen, vm, _, _) = Open();
        screen.Show("appearance"); Dispatcher.UIThread.RunJobs();
        var before = vm.Clock24h;
        Click(Row(screen, "24-Hour Clock"));
        Assert.Equal(!before, vm.Clock24h);
        Click(Row(screen, "24-Hour Clock")); // redrawn with the new value
        Assert.Equal(before, vm.Clock24h);
    }

    [AvaloniaFact]
    public void A_choice_row_offers_its_values_in_a_menu()
    {
        var (screen, vm, _, _) = Open();
        var host = new Panel();
        new Window { Content = host, Width = 960, Height = 540 }.Show();
        Overlay.Attach(host);
        screen.Show("parental"); Dispatcher.UIThread.RunJobs();
        Click(Row(screen, "Age Limit"));
        Assert.Contains(TvMenu.Rows, r => ((MenuEntry)r.Tag!).Label == "15");
        Click(TvMenu.Rows.First(r => ((MenuEntry)r.Tag!).Label == "15"));
        Assert.Equal(15, vm.AgeLimit);
        vm.AgeLimit = 18;
    }

    [AvaloniaFact]
    public void Every_group_has_rows_and_back_leaves_a_page_inside_one()
    {
        var (screen, _, _, _) = Open();
        foreach (var key in new[] { "playlists", "channels", "live", "guide", "vod", "sports", "recording", "picture", "appearance", "remote", "parental", "app", "backup", "sync", "about" })
        {
            screen.Show(key);
            Dispatcher.UIThread.RunJobs();
            Assert.NotEmpty(screen.GetVisualDescendantsOf<Button>().Where(b => b.Classes.Contains("row")));
        }
        screen.Show("appearance"); Dispatcher.UIThread.RunJobs();
        Click(Row(screen, "themes"));
        Assert.True(Shows(screen, "Theme"));
        Assert.True(screen.HandleBack());
        Dispatcher.UIThread.RunJobs();
        Assert.NotNull(Row(screen, "themes"));
    }

    [AvaloniaFact]
    public void Each_group_of_settings_sits_in_a_box_of_its_own()
    {
        var (screen, _, _, _) = Open();
        screen.Show("channels"); Dispatcher.UIThread.RunJobs();
        Border Box(string tag) => Avalonia.VisualTree.VisualExtensions.GetVisualAncestors(Row(screen, tag)).OfType<Border>().First(b => b.Classes.Contains("group"));
        Assert.Same(Box("categories"), Box("moviecategories"));
        Assert.NotSame(Box("categories"), Box("hidden"));
        Assert.Contains(Box("hidden").GetVisualDescendantsOf<TextBlock>(), t => t.Text == "Channels");
        // Back from a page inside a group still finds the row it was opened from, now that it is inside a box.
        Click(Row(screen, "hidden"));
        Assert.True(screen.HandleBack());
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("hidden", (TopLevel.GetTopLevel(screen)!.FocusManager!.GetFocusedElement() as Control)?.Tag);
    }

    [AvaloniaFact]
    public void Add_playlist_opens_a_form_that_follows_the_kind_of_source()
    {
        var (screen, _, lists, _) = Open();
        screen.Show("playlists"); Dispatcher.UIThread.RunJobs();
        Click(Row(screen, "Add Playlist"));
        Assert.True(Shows(screen, "Server address"));
        lists.SourceType = Tellie.Core.Models.ProviderType.Stalker;
        Dispatcher.UIThread.RunJobs();
        Assert.True(Shows(screen, "MAC address of your box, like 00:1A:79:12:34:56"));
        lists.SourceType = Tellie.Core.Models.ProviderType.M3u;
        Dispatcher.UIThread.RunJobs();
        Assert.NotNull(Row(screen, "file"));
    }

    [AvaloniaFact]
    public async Task Saving_without_an_address_says_what_is_missing()
    {
        var (screen, _, lists, _) = Open();
        lists.NewCommand.Execute(null);
        await lists.SaveCommand.ExecuteAsync(null);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("Enter the server address.", lists.FormError);
        Assert.True(Shows(screen, "Enter the server address."));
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

public class KeepPlayingTests
{
    /// <summary>A server that takes the call and never answers, so a film stays "opening" for as long as the test wants.</summary>
    private sealed class Silent : IDisposable
    {
        private readonly System.Net.Sockets.TcpListener _listener = new(System.Net.IPAddress.Loopback, 0);
        public Silent() => _listener.Start();
        public string Url => $"http://127.0.0.1:{((System.Net.IPEndPoint)_listener.LocalEndpoint).Port}/film.mp4";
        public void Dispose() => _listener.Stop();
    }

    private static async Task<(MainWindow Window, ShellViewModel Vm, Tellie.App.Services.PlaybackService Playback)> WatchingAFilm(Silent server, bool keep)
    {
        var services = LinuxServices.Build();
        services.GetRequiredService<SettingsStore>().Update(s => s.KeepPlayingVod = keep);
        var providers = services.GetRequiredService<Tellie.Data.ProviderRepository>();
        var id = await providers.SaveAsync(new Provider { Name = "Films " + Guid.NewGuid().ToString("N")[..6], Url = "http://h" });
        var vm = services.GetRequiredService<ShellViewModel>();
        var window = new MainWindow(vm, services.GetRequiredService<PlayerService>(), services) { Width = 960, Height = 540 };
        window.Show();
        var playback = services.GetRequiredService<Tellie.App.Services.PlaybackService>();
        Assert.True(await playback.PlayMovieAsync(new Movie { Id = 1, ProviderId = id, RemoteId = "m1", Name = "The Long Film", StreamUrl = server.Url }, resume: false));
        vm.ShowFull();
        Dispatcher.UIThread.RunJobs();
        return (window, vm, playback);
    }

    [AvaloniaFact]
    public async Task Leaving_a_film_keeps_it_playing_with_a_stop_button()
    {
        using var server = new Silent();
        var (window, vm, playback) = await WatchingAFilm(server, keep: true);
        vm.Selected = vm.Pages.First(p => p.Key == "movies");
        vm.ShowFull(); Dispatcher.UIThread.RunJobs();
        vm.Player.CloseCommand.Execute(null); Dispatcher.UIThread.RunJobs();
        Assert.Equal("The Long Film", playback.Current?.Title);
        Assert.NotNull(window.StopButton);
        Assert.True(window.StopButton!.IsVisible);
        // One dark pill holds the way back and the stop, as on the Live picture.
        var pair = Assert.IsType<StackPanel>(window.StopButton.Parent);
        Assert.Equal(2, pair.Children.OfType<Button>().Count());
        Assert.IsType<Border>(pair.Parent);
        var movies = Assert.IsType<VodScreen>(window.CurrentPage);
        Assert.True(movies.PreviewShown); // and the picture is top right on the page
        Assert.False(movies.PreviewBadgeShown); // the menu has the stop here, so the picture has no second one

        var vod = Assert.IsType<VodViewModel>(movies.ViewModel);
        await vod.Open(new VodItem(new Movie { Id = 2, Name = "Another Film", Plot = "A story." }, false));
        Dispatcher.UIThread.RunJobs();
        Assert.True(movies.PreviewBadgeShown); // the title page has no menu, so the picture keeps its own
        vod.CloseDetailCommand.Execute(null); Dispatcher.UIThread.RunJobs();
        Assert.False(movies.PreviewBadgeShown);

        // On Live it stays in the same place, beside the clock, and the picture there has no second one.
        vm.Selected = vm.Pages.First(p => p.Key == "live"); Dispatcher.UIThread.RunJobs();
        var live = Assert.IsType<LiveScreen>(window.CurrentPage);
        Assert.True(window.StopButton.IsVisible);
        Assert.False(live.BadgeShown);
        vm.Selected = vm.Pages.First(p => p.Key == "movies"); Dispatcher.UIThread.RunJobs();

        window.StopButton.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Dispatcher.UIThread.RunJobs();
        Assert.Null(playback.Current);
        Assert.False(window.StopButton.IsVisible);
        Assert.False(movies.PreviewShown);
        window.Close();
    }

    [AvaloniaFact]
    public async Task A_titles_own_page_shows_its_cover_art_while_the_film_plays_on()
    {
        using var server = new Silent();
        var (window, vm, playback) = await WatchingAFilm(server, keep: true);
        try
        {
            vm.Selected = vm.Pages.First(p => p.Key == "movies");
            vm.ShowFull(); Dispatcher.UIThread.RunJobs();
            vm.Player.CloseCommand.Execute(null); Dispatcher.UIThread.RunJobs();
            var movies = Assert.IsType<VodScreen>(window.CurrentPage);
            Assert.True(movies.PictureShown); // among the posters it is still seen

            var vod = Assert.IsType<VodViewModel>(movies.ViewModel);
            var other = new VodItem(new Movie { Id = 2, Name = "Another Film", Plot = "A story." }, false);
            await vod.Open(other); Dispatcher.UIThread.RunJobs();
            Assert.False(movies.PictureShown);
            Assert.True(movies.CoverShown);
            Assert.True(movies.PreviewBadgeShown);                 // the way back to it, and the stop
            Assert.Equal("The Long Film", playback.Current?.Title); // still playing, so still heard

            vod.CloseDetailCommand.Execute(null); Dispatcher.UIThread.RunJobs();
            Assert.True(movies.PictureShown);
        }
        finally
        {
            playback.Stop(); window.Close();
        }
    }

    [AvaloniaFact]
    public async Task Favourite_and_download_are_icons_that_say_what_they_do_on_hover()
    {
        using var server = new Silent();
        var (window, vm, playback) = await WatchingAFilm(server, keep: true);
        try
        {
            vm.Selected = vm.Pages.First(p => p.Key == "movies");
            vm.ShowFull(); Dispatcher.UIThread.RunJobs();
            vm.Player.CloseCommand.Execute(null); Dispatcher.UIThread.RunJobs();
            var movies = Assert.IsType<VodScreen>(window.CurrentPage);
            var vod = Assert.IsType<VodViewModel>(movies.ViewModel);
            await vod.Open(new VodItem(new Movie { Id = 77, Name = "Iconic", Plot = "A story.", StreamUrl = "http://127.0.0.1:9/a.mp4" }, false));
            for (var i = 0; i < 20; i++) { Dispatcher.UIThread.RunJobs(); await Task.Delay(30); }
            var tips = movies.DetailHead.GetVisualDescendantsOf<Button>().ToDictionary(b => (string)b.Content!, b => ToolTip.GetTip(b) as string);
            Assert.Equal("Add to favourites", tips["☆"]);
            Assert.Equal("Download", tips["⤓"]);
        }
        finally
        {
            playback.Stop(); window.Close();
        }
    }

    [AvaloniaFact]
    public async Task Settings_can_put_the_video_back_on_a_titles_own_page()
    {
        var store = LinuxServices.Build().GetRequiredService<SettingsStore>();
        store.Update(s => s.TitlePageVideo = true); // before the window is made, so it reads it
        using var server = new Silent();
        var (window, vm, playback) = await WatchingAFilm(server, keep: true);
        try
        {
            vm.Selected = vm.Pages.First(p => p.Key == "movies");
            vm.ShowFull(); Dispatcher.UIThread.RunJobs();
            vm.Player.CloseCommand.Execute(null); Dispatcher.UIThread.RunJobs();
            var movies = Assert.IsType<VodScreen>(window.CurrentPage);
            var vod = Assert.IsType<VodViewModel>(movies.ViewModel);
            await vod.Open(new VodItem(new Movie { Id = 2, Name = "Another Film", Plot = "A story." }, false)); Dispatcher.UIThread.RunJobs();
            Assert.True(movies.PictureShown);
            Assert.False(movies.CoverShown);
        }
        finally
        {
            LinuxServices.Build().GetRequiredService<SettingsStore>().Update(s => s.TitlePageVideo = false);
            playback.Stop(); window.Close();
        }
    }

    [AvaloniaFact]
    public async Task The_player_has_no_stop_button_beside_back_for_a_film_only_for_live_TV()
    {
        using var server = new Silent();
        var (window, vm, playback) = await WatchingAFilm(server, keep: true);
        try
        {
            for (var i = 0; i < 10; i++) { Dispatcher.UIThread.RunJobs(); await Task.Delay(30); }
            var player = window.GetVisualDescendantsOf<PlayerScreen>().Single();
            bool Has(string tip) => player.GetVisualDescendantsOf<Button>().Any(b => (ToolTip.GetTip(b) as string)?.StartsWith(tip) == true);
            Assert.True(Has("Back "));
            Assert.False(Has("Stop"), "a film's controls have a stop button");

            await playback.PlayChannelAsync(new Channel { Id = 1, ProviderId = playback.Current!.ProviderId, Name = "News", StreamUrl = server.Url });
            for (var i = 0; i < 10; i++) { Dispatcher.UIThread.RunJobs(); await Task.Delay(30); }
            Assert.True(Has("Stop")); // live TV keeps its own
        }
        finally
        {
            playback.Stop(); window.Close();
        }
    }

    [AvaloniaFact]
    public async Task In_the_normal_view_the_size_and_sort_buttons_stay_off_the_picture_of_what_is_playing()
    {
        using var server = new Silent();
        var (window, vm, playback) = await WatchingAFilm(server, keep: true);
        try
        {
            vm.Selected = vm.Pages.First(p => p.Key == "movies");
            vm.ShowFull(); Dispatcher.UIThread.RunJobs();
            vm.Player.CloseCommand.Execute(null); Dispatcher.UIThread.RunJobs();
            var movies = Assert.IsType<VodScreen>(window.CurrentPage);
            for (var i = 0; i < 20; i++) { Dispatcher.UIThread.RunJobs(); await Task.Delay(30); }
            Assert.True(movies.PreviewShown);
            Assert.Equal((530.0, 300.0), (movies.PreviewBox.Width, movies.PreviewBox.Height));
            Assert.Equal(new Avalonia.Thickness(0), movies.PreviewBox.Margin); // where Live TV has it
            Avalonia.Rect On(Control c) => new(Avalonia.VisualExtensions.TranslatePoint(c, default, window)!.Value, c.Bounds.Size);
            var picture = On(movies.PreviewBox);
            var pills = movies.Pills.GetVisualDescendantsOf<Button>().ToList();
            Assert.Equal(3, pills.Count);
            foreach (var pill in pills)
            {
                Assert.False(On(pill).Intersects(picture), $"{pill.Content} is over the picture");
                var hit = Avalonia.Input.InputExtensions.InputHitTest(window, On(pill).Center) as Avalonia.Visual;
                Assert.True(hit == pill || (hit != null && Avalonia.VisualTree.VisualExtensions.GetVisualAncestors(hit).Contains(pill)), $"a click on {pill.Content} lands on {hit?.GetType().Name} instead");
            }
            playback.Stop(); Dispatcher.UIThread.RunJobs();
            Assert.Equal(new Avalonia.Thickness(0, 66, 50, 0), movies.Pills.Margin); // and go back up once nothing plays
            Assert.Equal(Avalonia.Layout.HorizontalAlignment.Right, movies.Pills.HorizontalAlignment);
            vm.Selected = vm.Pages.First(p => p.Key == "live");
            for (var i = 0; i < 10; i++) { Dispatcher.UIThread.RunJobs(); await Task.Delay(30); }
            var live = Assert.IsType<LiveScreen>(window.CurrentPage);
            Assert.Equal((530.0, 300.0), (live.PreviewBox.Width, live.PreviewBox.Height)); // the same on Live TV
        }
        finally
        {
            playback.Stop(); window.Close();
        }
    }

    [AvaloniaFact]
    public async Task With_video_on_a_titles_own_page_it_is_as_big_as_Live_TVs()
    {
        var store = LinuxServices.Build().GetRequiredService<SettingsStore>();
        store.Update(s => s.TitlePageVideo = true);
        using var server = new Silent();
        var (window, vm, playback) = await WatchingAFilm(server, keep: true);
        try
        {
            vm.Selected = vm.Pages.First(p => p.Key == "movies");
            vm.ShowFull(); Dispatcher.UIThread.RunJobs();
            vm.Player.CloseCommand.Execute(null); Dispatcher.UIThread.RunJobs();
            var movies = Assert.IsType<VodScreen>(window.CurrentPage);
            var vod = Assert.IsType<VodViewModel>(movies.ViewModel);
            await vod.Open(new VodItem(new Movie { Id = 3, Name = "Another Film", Plot = "A story.", StreamUrl = "http://127.0.0.1:9/a.mp4" }, false));
            for (var i = 0; i < 20; i++) { Dispatcher.UIThread.RunJobs(); await Task.Delay(30); }
            Assert.Equal((530.0, 300.0), (movies.PreviewBox.Width, movies.PreviewBox.Height));
            Assert.Equal(new Avalonia.Thickness(0), movies.PreviewBox.Margin); // where Live TV has it
            var boxLeft = Avalonia.VisualExtensions.TranslatePoint(movies.PreviewBox, default, movies)!.Value.X;
            var buttons = movies.DetailHead.GetVisualDescendantsOf<Button>().ToList();
            Assert.True(buttons.Count >= 3);
            foreach (var b in buttons)
                Assert.True(Avalonia.VisualExtensions.TranslatePoint(b, new Avalonia.Point(b.Bounds.Width, 0), movies)!.Value.X <= boxLeft, $"{b.Content} is behind the picture");

            vod.CloseDetailCommand.Execute(null); // back among the posters, the same size
            for (var i = 0; i < 10; i++) { Dispatcher.UIThread.RunJobs(); await Task.Delay(30); }
            Assert.Equal((530.0, 300.0), (movies.PreviewBox.Width, movies.PreviewBox.Height));
            Assert.Equal(new Avalonia.Thickness(0), movies.PreviewBox.Margin); // where Live TV has it
        }
        finally
        {
            store.Update(s => s.TitlePageVideo = false);
            playback.Stop(); window.Close();
        }
    }

    [AvaloniaFact]
    public async Task In_the_alternative_view_a_film_plays_on_in_the_same_box_as_live_TV()
    {
        var store = LinuxServices.Build().GetRequiredService<SettingsStore>();
        store.Update(s => (s.ModernLayout, s.GuideRows, s.TitlePageVideo) = (true, 4, true)); // four guide rows make the box its widest
        using var server = new Silent();
        // Posters on the page, as anyone with a playlist has: the rows are what lay over the buttons.
        var services = LinuxServices.Build();
        var providers = services.GetRequiredService<Tellie.Data.ProviderRepository>();
        var shelf = await providers.SaveAsync(new Provider { Name = "Shelf " + Guid.NewGuid().ToString("N")[..6], Url = "http://h" });
        await services.GetRequiredService<Tellie.Data.CatalogueRepository>().AddVodAsync(shelf,
            new[] { new Category { RemoteId = "1", Name = "Shelf", Kind = Kind.Movie } },
            Enumerable.Range(0, 12).Select(i => new Movie { RemoteId = "s" + i, Name = $"Shelved {i}", CategoryRemoteId = "1" }).ToArray(),
            Array.Empty<Series>());
        var (window, vm, playback) = await WatchingAFilm(server, keep: true);
        try
        {
            vm.Selected = vm.Pages.First(p => p.Key == "movies");
            vm.ShowFull(); Dispatcher.UIThread.RunJobs();
            vm.Player.CloseCommand.Execute(null); Dispatcher.UIThread.RunJobs();
            var movies = Assert.IsType<VodScreen>(window.CurrentPage);
            Assert.True(movies.PreviewShown);
            for (var i = 0; i < 20; i++) { Dispatcher.UIThread.RunJobs(); await Task.Delay(30); }
            var (width, height) = Tellie.Core.Settings.PictureCard.Size(store.Current.GuideRows, movies.Bounds.Height);
            Assert.Equal((width, height), (movies.PreviewBox.Width, movies.PreviewBox.Height));
            Assert.Equal(new Avalonia.Thickness(0, 38, 14, 0), movies.PreviewBox.Margin);
            Assert.True(movies.Pills.Margin.Top >= 38 + height, "Size, Sort and Category are under the picture, not behind it");
            var pills = movies.Pills.GetVisualDescendantsOf<Button>().ToList();
            Assert.Equal(3, pills.Count);
            foreach (var pill in pills)
            {
                var middle = Avalonia.VisualExtensions.TranslatePoint(pill, new Avalonia.Point(pill.Bounds.Width / 2, pill.Bounds.Height / 2), window)!.Value;
                var hit = Avalonia.Input.InputExtensions.InputHitTest(window, middle) as Avalonia.Visual;
                Assert.True(hit == pill || (hit != null && Avalonia.VisualTree.VisualExtensions.GetVisualAncestors(hit).Contains(pill)), $"a click on {pill.Content} lands on {hit?.GetType().Name} instead");
            }

            // A title's own page: its buttons must not end up behind the box either.
            var vod = Assert.IsType<VodViewModel>(movies.ViewModel);
            await vod.Open(new VodItem(new Movie { Id = 3, Name = "Another Film", Plot = "A story.", StreamUrl = "http://127.0.0.1:9/a.mp4" }, false));
            for (var i = 0; i < 20; i++) { Dispatcher.UIThread.RunJobs(); await Task.Delay(30); }
            var buttons = movies.DetailHead.GetVisualDescendantsOf<Button>().ToList();
            Assert.True(buttons.Count >= 3);
            var boxLeft = Avalonia.VisualExtensions.TranslatePoint(movies.PreviewBox, default, movies)!.Value.X;
            foreach (var b in buttons)
                Assert.True(Avalonia.VisualExtensions.TranslatePoint(b, new Avalonia.Point(b.Bounds.Width, 0), movies)!.Value.X <= boxLeft, $"{b.Content} is behind the picture");

            // Live TV's is the same box, so the picture stays where it is from page to page.
            vm.Selected = vm.Pages.First(p => p.Key == "live");
            for (var i = 0; i < 10; i++) { Dispatcher.UIThread.RunJobs(); await Task.Delay(30); }
            var live = Assert.IsType<LiveScreen>(window.CurrentPage);
            Assert.Equal((width, height), (live.PreviewBox.Width, live.PreviewBox.Height));
        }
        finally
        {
            store.Update(s => (s.ModernLayout, s.GuideRows, s.TitlePageVideo) = (false, 7, false));
            playback.Stop(); window.Close();
            await providers.DeleteAsync(shelf); // the tests share the database
        }
    }

    [AvaloniaFact]
    public async Task With_the_setting_off_leaving_a_film_stops_it()
    {
        using var server = new Silent();
        var (window, vm, playback) = await WatchingAFilm(server, keep: false);
        try
        {
            vm.Player.CloseCommand.Execute(null); Dispatcher.UIThread.RunJobs();
            Assert.Null(playback.Current);
        }
        finally
        {
            LinuxServices.Build().GetRequiredService<SettingsStore>().Update(s => s.KeepPlayingVod = true);
            playback.Stop(); window.Close();
        }
    }
}
