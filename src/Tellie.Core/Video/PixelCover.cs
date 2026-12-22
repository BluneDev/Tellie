namespace Tellie.Core.Video;

/// <summary>Where the window the picture is drawn in goes, in whole screen pixels.</summary>
public static class PixelCover
{
    private const double Noise = 0.01; // an edge this close to a whole pixel is on it

    /// <summary>
    /// Every pixel the given edges touch. Rounding to the nearest pixel could leave the video window short of a part-covered one,
    /// and the programs behind Tellie then showed through it as a thin line down the edge of the picture.
    /// </summary>
    public static (int X, int Y, int Width, int Height) Around(double left, double top, double right, double bottom)
    {
        int x = (int)Math.Floor(left + Noise), y = (int)Math.Floor(top + Noise);
        return (x, y, Math.Max(2, (int)Math.Ceiling(right - Noise) - x), Math.Max(2, (int)Math.Ceiling(bottom - Noise) - y));
    }
}
