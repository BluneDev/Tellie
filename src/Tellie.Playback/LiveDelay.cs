namespace Tellie.Playback;

/// <summary>
/// Whether live TV has fallen behind, through pausing or winding back. It goes by what the viewer did, not by how much
/// is waiting to be played: providers send a few seconds in advance, which would otherwise look like being behind.
/// </summary>
public sealed class LiveDelay
{
    /// <summary>Closer than this counts as live.</summary>
    public static bool IsLive(TimeSpan behind) => behind < TimeSpan.FromSeconds(5);

    public bool Behind { get; private set; }
    public void Paused() => Behind = true;
    public void Moved(TimeSpan behind) => Behind = !IsLive(behind);
    public void Reset() => Behind = false;
}
