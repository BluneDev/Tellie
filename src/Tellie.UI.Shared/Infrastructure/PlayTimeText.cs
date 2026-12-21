namespace Tellie.App.Infrastructure;

/// <summary>Times on the player's bar.</summary>
public static class PlayTimeText
{
    /// <summary>"12:05", or "1:30:00" from an hour up.</summary>
    public static string Format(long ms)
    {
        var t = TimeSpan.FromMilliseconds(Math.Max(0, ms));
        return t.TotalHours >= 1 ? $"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}" : $"{t.Minutes}:{t.Seconds:00}";
    }

    /// <summary>A place on the seek bar (0 to 1) as a time within the length.</summary>
    public static long AtFraction(double fraction, long lengthMs) => (long)(Math.Clamp(fraction, 0, 1) * Math.Max(0, lengthMs));
}
