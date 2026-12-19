namespace Tellie.Playback;

/// <summary>Where a jump of back or forward ten seconds lands.</summary>
public static class SeekMath
{
    /// <summary>
    /// The position to go to: <paramref name="delta"/> from <paramref name="from"/>, never before the start and, when the length
    /// is known, never past the end. A length not known yet (0, or -1 for a stream that does not say) is no reason to go to the start.
    /// </summary>
    public static long Target(long from, long delta, long length)
    {
        var to = Math.Max(0, from + delta);
        return length > 500 ? Math.Min(to, length - 500) : to;
    }
}
