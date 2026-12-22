namespace Tellie.Core;

/// <summary>
/// Notices a live picture that has stopped while the channel plays on: frames stop arriving on a stream that has video.
/// </summary>
public sealed class PictureWatch(TimeSpan limit)
{
    private int _frames = -1;
    private TimeSpan _since;

    public void Reset() => _frames = -1;

    /// <summary>True once <paramref name="shownFrames"/> has not moved for the limit; then it starts counting again.</summary>
    public bool Stopped(int shownFrames, bool hasVideo, TimeSpan now)
    {
        if (!hasVideo) { Reset(); return false; }
        if (shownFrames != _frames) { _frames = shownFrames; _since = now; return false; }
        if (now - _since < limit) return false;
        _since = now;
        return true;
    }
}
