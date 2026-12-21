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
