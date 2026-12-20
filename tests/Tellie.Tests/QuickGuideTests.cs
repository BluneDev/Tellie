using Tellie.Core.Channels;
using Tellie.Core.Models;

namespace Tellie.Tests;

public sealed class QuickGuideTests
{
    private static List<Channel> Channels(int n) => Enumerable.Range(1, n).Select(i => new Channel { Id = i, Name = "Ch" + i, Number = i }).ToList();
    private static readonly Func<long, (Programme?, Programme?)> NoGuide = _ => (null, null);

    [Fact]
    public void Rows_are_centred_on_the_current_channel()
    {
        var rows = QuickGuideRows.Build(Channels(20), NoGuide, selectedChannelId: 10, window: 5);
        Assert.Equal(new long[] { 8, 9, 10, 11, 12 }, rows.Select(r => r.Channel.Id));
    }

    [Fact]
    public void The_window_is_filled_from_the_other_side_at_the_ends()
    {
        Assert.Equal(new long[] { 1, 2, 3, 4, 5 }, QuickGuideRows.Build(Channels(20), NoGuide, 1, 5).Select(r => r.Channel.Id));
        Assert.Equal(new long[] { 16, 17, 18, 19, 20 }, QuickGuideRows.Build(Channels(20), NoGuide, 20, 5).Select(r => r.Channel.Id));
    }

    [Fact] public void A_short_list_is_shown_whole() => Assert.Equal(3, QuickGuideRows.Build(Channels(3), NoGuide, 2, 9).Count);
    [Fact] public void A_channel_with_no_guide_shows_empty_titles() { var r = QuickGuideRows.Build(Channels(3), NoGuide, 2, 3)[0]; Assert.Equal("", r.NowTitle); Assert.Equal("", r.NextTitle); }
    [Fact] public void The_current_channel_is_marked() => Assert.Equal(new[] { false, true, false }, QuickGuideRows.Build(Channels(3), NoGuide, 2, 3).Select(r => r.IsCurrent));
    [Fact] public void A_channel_not_in_the_list_starts_from_the_top() => Assert.Equal(1, QuickGuideRows.Build(Channels(10), NoGuide, 999, 4)[0].Channel.Id);
    [Fact] public void Now_and_next_titles_come_from_the_guide() { var rows = QuickGuideRows.Build(Channels(2), _ => (new Programme { Title = "News" }, new Programme { Title = "Film" }), 1, 2); Assert.Equal(("News", "Film"), (rows[0].NowTitle, rows[0].NextTitle)); }
    [Fact] public void An_empty_list_gives_no_rows() => Assert.Empty(QuickGuideRows.Build(new List<Channel>(), NoGuide, 1, 5));
}
