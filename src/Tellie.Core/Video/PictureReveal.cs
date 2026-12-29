namespace Tellie.Core.Video;

/// <summary>
/// When the playing picture appears, or takes up a new place or size, it fades in there instead of jumping: it is a window of its
/// own behind the app's, so it cannot be slid smoothly from one place to the other. Changing to a page that shows it in the same
/// place leaves it alone.
/// </summary>
public static class PictureReveal
{
    /// <param name="appearing">The picture was not on screen before.</param>
    /// <param name="windowResized">The window changed size: the picture follows its edge, and must not blink all the way.</param>
    public static bool Needed(bool appearing, bool windowResized, (double X, double Y, double Width, double Height) was,
        (double X, double Y, double Width, double Height) now) =>
        appearing || !windowResized && (Math.Abs(now.X - was.X) > 8 || Math.Abs(now.Y - was.Y) > 8 ||
            Math.Abs(now.Width - was.Width) > 8 || Math.Abs(now.Height - was.Height) > 8);

    /// <summary>How much of the picture is showing, 0 to 1, this far into a fade of <paramref name="milliseconds"/>: slow at both ends.</summary>
    public static double Shown(double elapsed, double milliseconds) =>
        elapsed >= milliseconds ? 1 : (1 - Math.Cos(Math.PI * Math.Max(0, elapsed) / milliseconds)) / 2;
}
