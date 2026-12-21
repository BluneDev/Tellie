using Tellie.App.Infrastructure;
using Tellie.App.ViewModels;
using Tellie.Core.Models;

namespace Tellie.Tests;

public class GuideNavigatorTests
{
    private static readonly DateTime Now = new(2026, 12, 21, 15, 10, 0, DateTimeKind.Local);
    private static long Ms(DateTime t) => new DateTimeOffset(t).ToUnixTimeMilliseconds();
    private static Programme P(DateTime start, int minutes, string title = "x") => new() { Start = Ms(start), Stop = Ms(start.AddMinutes(minutes)), Title = title };
    private static ChannelItem Ch(long id, bool catchUp = false) => new(new Channel { Id = id, Name = "Ch" + id, ArchiveDays = catchUp ? 3 : null }, false);

    private static GuideNavigator Make(int channels = 5, bool catchUp = false)
    {
        var n = new GuideNavigator(() => Now) { VisibleRows = 3, VisibleMinutes = 150 };
        n.SetChannels(Enumerable.Range(1, channels).Select(i => Ch(i, catchUp)).ToList());
        // Each channel: 14:30-15:30 (on now), 15:30-16:30, 16:30-17:00.
        foreach (var c in n.Channels)
            n.SetProgrammes(c.Id, new List<Programme> { P(Now.Date.AddHours(14.5), 60, "A"), P(Now.Date.AddHours(15.5), 60, "B"), P(Now.Date.AddHours(16.5), 30, "C") });
        return n;
    }

    [Fact]
    public void Starts_on_the_first_channel_at_the_current_time()
    {
        var n = Make();
        Assert.Equal(0, n.Row);
        Assert.Equal("A", n.Programme!.Title);
        Assert.Equal(new DateTime(2026, 12, 21, 15, 0, 0), n.WindowStart);
    }

    [Fact]
    public void Down_moves_one_row_and_stops_at_the_end()
    {
        var n = Make(3);
        n.MoveRow(1); n.MoveRow(1); n.MoveRow(1);
        Assert.Equal(2, n.Row);
    }

    [Fact]
    public void A_single_step_past_the_end_wraps_when_asked()
    {
        var n = Make(3); n.WrapRows = true;
        n.MoveRow(-1);
        Assert.Equal(2, n.Row);
        n.MoveRow(1);
        Assert.Equal(0, n.Row);
    }

    [Fact]
    public void A_page_stops_at_the_end_even_when_wrapping()
    {
        var n = Make(5); n.WrapRows = true;
        n.MoveRow(100);
        Assert.Equal(4, n.Row);
    }

    [Fact]
    public void Moving_down_scrolls_the_list_to_keep_the_row_in_view()
    {
        var n = Make(6);
        n.MoveRow(1); n.MoveRow(1); n.MoveRow(1); n.MoveRow(1);
        Assert.Equal(4, n.Row);
        Assert.Equal(2, n.Top); // rows 2..4 shown
    }

    [Fact]
    public void Right_goes_to_the_next_programme()
    {
        var n = Make();
        Assert.Equal(TimeResult.Moved, n.MoveTime(+1));
        Assert.Equal("B", n.Programme!.Title);
        n.MoveTime(+1);
        Assert.Equal("C", n.Programme!.Title);
    }

    [Fact]
    public void Left_on_what_is_on_now_asks_for_the_category_list()
    {
        var n = Make();
        Assert.Equal(TimeResult.LeftEdge, n.MoveTime(-1));
        Assert.Equal("A", n.Programme!.Title);
    }

    [Fact]
    public void Left_goes_back_into_the_past_on_a_channel_with_catch_up()
    {
        var n = Make(catchUp: true);
        n.SetProgrammes(1, new List<Programme> { P(Now.Date.AddHours(13.5), 60, "Z"), P(Now.Date.AddHours(14.5), 60, "A") });
        Assert.Equal(TimeResult.Moved, n.MoveTime(-1));
        Assert.Equal("Z", n.Programme!.Title);
    }

    [Fact]
    public void The_cursor_time_never_passes_seven_days_ahead()
    {
        var n = new GuideNavigator(() => Now) { VisibleRows = 3, VisibleMinutes = 150 };
        n.SetChannels(new List<ChannelItem> { Ch(1) });
        for (var i = 0; i < 400; i++) n.MoveTime(+1);
        Assert.True(n.CursorTime <= Now.AddDays(7));
    }

    [Fact]
    public void Moving_right_past_the_window_slides_it_along()
    {
        var n = Make(); n.VisibleMinutes = 90; // a narrow window, so the second step is near its right edge
        n.MoveTime(+1); n.MoveTime(+1);
        Assert.True(n.WindowStart > new DateTime(2026, 12, 21, 15, 0, 0));
        Assert.True(n.CursorTime >= n.WindowStart);
    }

    [Fact]
    public void The_same_channels_again_leave_the_cursor_where_it_is()
    {
        var n = Make();
        n.MoveRow(2); n.MoveTime(+1);
        var time = n.CursorTime;
        n.SetChannels(n.Channels.ToList());
        Assert.Equal(2, n.Row);
        Assert.Equal(time, n.CursorTime);
    }

    [Fact]
    public void A_new_list_keeps_the_same_channel_selected_when_it_is_still_there()
    {
        var n = Make(5);
        n.MoveRow(3);
        n.SetChannels(new List<ChannelItem> { Ch(9), Ch(4), Ch(2) });
        Assert.Equal(4, n.Channel!.Id);
    }

    [Fact]
    public void A_channel_with_no_guide_data_has_no_programme()
    {
        var n = new GuideNavigator(() => Now) { VisibleRows = 3, VisibleMinutes = 150 };
        n.SetChannels(new List<ChannelItem> { Ch(1) });
        Assert.Null(n.Programme);
        Assert.False(n.HasProgrammes(1));
    }
}
