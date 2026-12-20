namespace Tellie.Core.Input;

public static class ListStep
{
    /// <summary>The index after moving <paramref name="delta"/> places: round the ends when <paramref name="wrap"/>, stopped at them when not.</summary>
    public static int Move(int index, int delta, int count, bool wrap)
    {
        if (count <= 0) return 0;
        var next = index + delta;
        return wrap ? ((next % count) + count) % count : Math.Clamp(next, 0, count - 1);
    }
}
