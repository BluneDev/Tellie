namespace Tellie.Core.Models;

/// <summary>When a reminder should pop up.</summary>
public static class ReminderTiming
{
    private const int ProgrammeMinutes = 2; // a programme picked from the guide: enough to change channel

    /// <param name="gameMinutes">How early the viewer wants to hear about a game. A game's reminder names no channel.</param>
    public static bool IsDue(Reminder r, long now, int gameMinutes) =>
        r.ProgrammeStart - now <= (r.ChannelId == 0 ? gameMinutes : ProgrammeMinutes) * 60_000L;
}
