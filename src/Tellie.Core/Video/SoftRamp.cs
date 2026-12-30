namespace Tellie.Core.Video;

/// <summary>
/// The stops of a fade that starts and finishes gently. A straight two-stop gradient changes at one rate and then stops dead, and
/// the eye draws a line at each of those corners.
/// </summary>
public static class SoftRamp
{
    private const int Steps = 32; // close enough together that the straight runs between them do not show

    /// <summary>The preview picture fades in over this much of its width from the left...</summary>
    public const double Side = 0.55;
    /// <summary>...and fades out from this far down to its foot.</summary>
    public const double Foot = 0.52;

    /// <param name="alphaFrom">Opacity (on any scale) at <paramref name="from"/>; it reaches <paramref name="alphaTo"/> at <paramref name="to"/>.</param>
    public static (double At, double Alpha)[] Stops(double from, double to, double alphaFrom, double alphaTo)
    {
        var stops = new (double At, double Alpha)[Steps + 1];
        for (var i = 0; i <= Steps; i++)
        {
            var t = (double)i / Steps;
            var eased = t * t * (3 - 2 * t); // flat at both ends, without crowding the change into the middle
            stops[i] = (from + (to - from) * t, alphaFrom + (alphaTo - alphaFrom) * eased);
        }
        (stops[0].At, stops[Steps].At) = (from, to);
        return stops;
    }
}
