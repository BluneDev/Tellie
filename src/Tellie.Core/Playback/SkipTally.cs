namespace Tellie.Core.Playback;

/// <summary>
/// What quick presses of back or forward come to, in seconds, for the message over the picture: 10, 20, 30. A press the other
/// way, or one after the message has gone, starts again.
/// </summary>
public sealed class SkipTally(Func<DateTimeOffset> now, TimeSpan window)
{
    private DateTimeOffset _last;
    private int _total;

    /// <param name="seconds">This press's step; negative is back.</param>
    public int Add(int seconds)
    {
        var at = now();
        _total = at - _last <= window && Math.Sign(_total) == Math.Sign(seconds) ? _total + seconds : seconds;
        _last = at;
        return _total;
    }
}
