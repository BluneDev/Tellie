namespace Tellie.Core.Playback;

/// <summary>Counts down to a time, then says so once. The clock is passed in so it tests without waiting.</summary>
public sealed class SleepTimer
{
    private readonly Func<DateTimeOffset> _clock;
    private DateTimeOffset? _at;
    private bool _warned;

    public SleepTimer(Func<DateTimeOffset> clock) => _clock = clock;

    public void Start(TimeSpan after) { _at = _clock() + after; _warned = false; }
    public void Cancel() => _at = null;
    public TimeSpan? Remaining => _at is { } at ? (at - _clock() is { } left && left > TimeSpan.Zero ? left : TimeSpan.Zero) : null;

    /// <summary>True exactly once, in the last minute before the time.</summary>
    public bool Warn()
    {
        if (_warned || Remaining is not { } left || left <= TimeSpan.Zero || left > TimeSpan.FromMinutes(1)) return false;
        return _warned = true;
    }

    /// <summary>True exactly once, when the time has been reached.</summary>
    public bool Poll()
    {
        if (_at is not { } at || _clock() < at) return false;
        _at = null;
        return true;
    }
}
