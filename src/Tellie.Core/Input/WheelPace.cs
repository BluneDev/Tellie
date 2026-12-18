namespace Tellie.Core.Input;

/// <summary>
/// Turns mouse wheel movement into rows of posters. A row fills much of the screen, so however fast the wheel spins, or
/// however far a touchpad swipe carries, it moves one row at a time with a short pause between rows.
/// </summary>
public sealed class WheelPace
{
    private const int Notch = 120; // one click of an ordinary wheel
    private const long Gap = 250;  // milliseconds between rows: long enough to see each one arrive

    private int _wheel, _way;
    private long _movedAt;

    /// <summary>One row towards the top (1), towards the bottom (-1), or none yet (0).</summary>
    public int Rows(int delta, long nowMs)
    {
        var way = Math.Sign(delta);
        if (way == 0) return 0;
        if (way != _way) (_wheel, _way, _movedAt) = (0, way, nowMs - Gap); // turning back answers at once
        if (nowMs - _movedAt < Gap) return 0; // and what arrives during the pause is not saved up

        _wheel += delta;
        if (Math.Abs(_wheel) < Notch) return 0; // a touchpad sends a notch in small pieces
        _wheel = 0;
        _movedAt = nowMs;
        return way;
    }
}
