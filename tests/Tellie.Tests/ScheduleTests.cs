using Tellie.Core.Channels;
using Tellie.Core.Models;
using Xunit;

namespace Tellie.Tests;

/// <summary>Some providers list several programmes over the same time. The guide shows one at a time.</summary>
public class ScheduleTests
{
    private static long At(int hour, int minute = 0) => new DateTimeOffset(2026, 12, 17, hour, minute, 0, TimeSpan.Zero).ToUnixTimeMilliseconds();
    private static Programme P(long id, string title, long start, long stop) => new() { Id = id, Title = title, Start = start, Stop = stop };
    private static (string, long, long)[] Shape(IEnumerable<Programme> list) => list.Select(p => (p.Title, p.Start, p.Stop)).ToArray();

    [Fact]
    public void Shorter_entries_show_over_a_long_one_which_fills_the_rest()
    {
        var list = Schedule.WithoutOverlaps(new[]
        {
            P(1, "Cup, all afternoon", At(13), At(18)),
            P(2, "Officials", At(13), At(13, 30)),
            P(3, "Highlights", At(13, 30), At(14)),
        });
        Assert.Equal(new[] { ("Officials", At(13), At(13, 30)), ("Highlights", At(13, 30), At(14)), ("Cup, all afternoon", At(14), At(18)) }, Shape(list));
    }

    [Fact]
    public void Of_two_entries_for_the_same_time_the_later_listed_one_is_shown()
    {
        var list = Schedule.WithoutOverlaps(new[] { P(1, "Team vs TBC", At(14), At(18)), P(2, "Team vs Sundowns", At(14), At(18)) });
        Assert.Equal(new[] { ("Team vs Sundowns", At(14), At(18)) }, Shape(list));
    }

    [Fact]
    public void A_programme_that_runs_into_the_next_is_cut_at_the_next_ones_start()
    {
        var list = Schedule.WithoutOverlaps(new[] { P(1, "Film", At(12), At(13, 5)), P(2, "News", At(13), At(14)) });
        Assert.Equal(new[] { ("Film", At(12), At(13)), ("News", At(13), At(14)) }, Shape(list));
    }

    [Fact]
    public void A_tidy_schedule_is_left_alone_gaps_and_all()
    {
        var list = Schedule.WithoutOverlaps(new[] { P(1, "A", At(9), At(10)), P(2, "B", At(10), At(11)), P(3, "C", At(12), At(13)) });
        Assert.Equal(new[] { ("A", At(9), At(10)), ("B", At(10), At(11)), ("C", At(12), At(13)) }, Shape(list));
    }
}
