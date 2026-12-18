using Tellie.Core.Models;
using Xunit;

namespace Tellie.Tests;

public class ReminderTimingTests
{
    private const long Start = 10_000_000;
    private static long Before(int minutes) => Start - minutes * 60_000;

    private static Reminder Game => new() { ChannelId = 0, ProgrammeStart = Start };
    private static Reminder Programme => new() { ChannelId = 7, ProgrammeStart = Start };

    [Theory]
    [InlineData(15, 16, false)]
    [InlineData(15, 15, true)]
    [InlineData(60, 59, true)]
    [InlineData(5, 6, false)]
    public void A_game_reminder_comes_as_early_as_chosen(int chosen, int minutesBefore, bool due) =>
        Assert.Equal(due, ReminderTiming.IsDue(Game, Before(minutesBefore), chosen));

    [Theory]
    [InlineData(3, false)]
    [InlineData(2, true)]
    public void A_programme_reminder_still_comes_two_minutes_early(int minutesBefore, bool due) =>
        Assert.Equal(due, ReminderTiming.IsDue(Programme, Before(minutesBefore), 15));
}
