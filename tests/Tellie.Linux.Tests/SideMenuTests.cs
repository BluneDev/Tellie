using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Microsoft.Extensions.DependencyInjection;
using Tellie.App.Linux;
using Tellie.App.ViewModels;
using Tellie.Core.Settings;
using Tellie.Playback;
using Xunit;

namespace Tellie.Linux.Tests;

/// <summary>
/// Every headless window shares one keyboard focus, and other classes' async tests would take it between two key presses.
/// </summary>
[CollectionDefinition("focus", DisableParallelization = true)]
public class FocusCollection;

/// <summary>The Alternative UI's menu: out of sight until asked for, then it slides out over the page.</summary>
[Collection("focus")]
public class SideMenuTests
{
    private static async Task Settle()
    {
        for (var i = 0; i < 10; i++) { Dispatcher.UIThread.RunJobs(); await Task.Delay(20); }
    }

    private static async Task With(bool alternative, Func<MainWindow, ShellViewModel, Task> test)
    {
        var services = LinuxServices.Build();
        var store = services.GetRequiredService<SettingsStore>();
        store.Update(s => (s.LastLiveChannelId, s.ModernLayout) = (null, alternative));
        Overlay.CloseAll();
        var vm = services.GetRequiredService<ShellViewModel>();
        var w = new MainWindow(vm, services.GetRequiredService<PlayerService>(), services);
        try
        {
            w.Show();
            w.Focusable = true;
            w.Focus();
            vm.Selected = vm.Pages.First(p => p.Key == "live");
            await Settle(); // the guide loads
            w.CurrentPage!.FocusDefault(); // back from whatever took the focus in that pause
            await Run();
            await test(w, vm);
        }
        finally
        {
            store.Update(s => s.ModernLayout = false);
            w.Close();
        }
    }

    private static Control Named(MainWindow w, string name) => w.FindControl<Control>(name)!;

    /// <summary>What a key or a click queued, run without waiting: in a pause, windows other tests left open move the focus.</summary>
    private static Task Run()
    {
        for (var i = 0; i < 3; i++) Dispatcher.UIThread.RunJobs();
        return Task.CompletedTask;
    }

    private static async Task Press(MainWindow w, Key key)
    {
        var on = w.FocusManager!.GetFocusedElement() as Control ?? w;
        on.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = key, Source = on });
        on.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyUpEvent, Key = key, Source = on });
        await Run();
    }

    private static string? FocusedPage(MainWindow w) => (w.FocusManager!.GetFocusedElement() as Button)?.Tag is NavItem item ? item.Key : null;

    private static Task Click(MainWindow w, string pageKey)
    {
        var button = w.GetVisualDescendantsOf<Button>().Single(b => b.Tag is NavItem item && item.Key == pageKey);
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        return Run();
    }

    [AvaloniaFact]
    public Task The_menu_is_away_until_asked_for_and_the_page_has_the_whole_width() => With(true, (w, _) =>
    {
        Assert.False(Named(w, "Nav").IsVisible);
        Assert.Equal(new Thickness(0), Named(w, "PageHost").Margin);
        Assert.True(Named(w, "MenuHandle").IsVisible, "the mouse needs a way in");
        return Task.CompletedTask;
    });

    [AvaloniaFact]
    public Task The_classic_look_keeps_its_tabs_on_screen() => With(false, async (w, _) =>
    {
        Assert.True(Named(w, "Nav").IsVisible);
        Assert.False(Named(w, "MenuHandle").IsVisible);
        await Press(w, Key.Escape); // to the tabs, as before
        Assert.Equal("live", FocusedPage(w));
        Assert.True(Named(w, "Nav").IsVisible);
    });

    [AvaloniaFact]
    public Task Back_on_a_page_slides_the_menu_out_on_the_current_page_and_Back_again_puts_it_away() => With(true, async (w, _) =>
    {
        var before = w.FocusManager!.GetFocusedElement();
        await Press(w, Key.Escape);
        Assert.True(Named(w, "Nav").IsVisible);
        Assert.Equal("live", FocusedPage(w));
        await Press(w, Key.Escape);
        Assert.False(Named(w, "Nav").IsVisible);
        Assert.Same(before, w.FocusManager!.GetFocusedElement());
    });

    [AvaloniaFact]
    public Task Right_puts_the_menu_away_and_returns_to_where_the_highlight_was() => With(true, async (w, _) =>
    {
        var before = w.FocusManager!.GetFocusedElement();
        await Press(w, Key.Escape);
        await Press(w, Key.Right);
        Assert.False(Named(w, "Nav").IsVisible);
        Assert.Same(before, w.FocusManager!.GetFocusedElement());
    });

    [AvaloniaFact]
    public Task Up_and_down_move_through_the_menu_and_choosing_a_page_puts_it_away() => With(true, async (w, vm) =>
    {
        await Press(w, Key.Escape);
        await Press(w, Key.Down);
        Assert.Equal("movies", FocusedPage(w));
        await Press(w, Key.Left); // nothing further left
        Assert.Equal("movies", FocusedPage(w));
        await Click(w, "movies");
        Assert.Equal("movies", vm.Selected!.Key);
        Assert.False(Named(w, "Nav").IsVisible);
        Assert.Null(FocusedPage(w));
    });

    [AvaloniaFact]
    public Task Back_in_the_menu_on_another_page_goes_to_live_TV() => With(true, async (w, vm) =>
    {
        await Press(w, Key.Escape);
        await Click(w, "movies");
        await Press(w, Key.Escape); // the menu
        await Press(w, Key.Escape); // and home
        Assert.Equal("live", vm.Selected!.Key);
        Assert.False(Named(w, "Nav").IsVisible);
    });

    [AvaloniaFact]
    public Task Left_in_the_category_list_goes_on_to_the_menu_and_Right_comes_back_to_the_list() => With(true, async (w, _) =>
    {
        var live = Assert.IsType<LiveScreen>(w.CurrentPage);
        live.ShowCategories();
        await Run();
        var inList = w.FocusManager!.GetFocusedElement();
        await Press(w, Key.Left);
        Assert.True(Named(w, "Nav").IsVisible);
        Assert.Equal("live", FocusedPage(w));
        await Press(w, Key.Right);
        Assert.False(Named(w, "Nav").IsVisible);
        Assert.Same(inList, w.FocusManager!.GetFocusedElement());
    });

    [AvaloniaFact]
    public Task The_mouse_may_rest_anywhere_in_the_menu_and_leaving_it_closes_it() => With(true, async (w, _) =>
    {
        ((Button)Named(w, "MenuHandle")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await Run();
        var nav = Named(w, "Nav");
        var line = w.GetVisualDescendantsOf<Button>().Single(b => b.Tag is NavItem { Key: "live" });
        var on = line.TranslatePoint(new Point(line.Bounds.Width / 2, line.Bounds.Height / 2), w)!.Value;
        w.MouseMove(on);
        await Run();
        w.MouseMove(new Point(on.X, w.Bounds.Height - 12)); // the empty stretch below the menu's lines
        await Run();
        Assert.True(nav.IsVisible, "closed in a gap");
        w.MouseMove(new Point(w.Bounds.Width - 100, w.Bounds.Height / 2));
        await Run();
        Assert.False(nav.IsVisible);
    });

    [AvaloniaFact]
    public Task A_click_on_the_handle_opens_the_menu_and_a_click_beside_it_closes_it() => With(true, async (w, _) =>
    {
        ((Button)Named(w, "MenuHandle")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await Run();
        Assert.True(Named(w, "Nav").IsVisible);
        Assert.False(Named(w, "MenuHandle").IsVisible);
        ((Button)Named(w, "MenuScrim")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await Run();
        Assert.False(Named(w, "Nav").IsVisible);
        Assert.True(Named(w, "MenuHandle").IsVisible);
    });

    [AvaloniaFact]
    public Task The_logo_in_the_menu_puts_it_away_and_shows_the_categories() => With(true, async (w, _) =>
    {
        await Press(w, Key.Escape);
        w.OpenCategories();
        await Run();
        Assert.False(Named(w, "Nav").IsVisible);
        Assert.Equal("Tellie.App.ViewModels.CategoryItem", (w.FocusManager!.GetFocusedElement() as Button)?.Tag?.GetType().FullName);
    });
}
