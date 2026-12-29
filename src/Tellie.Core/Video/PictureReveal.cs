namespace Tellie.Core.Video;

/// <summary>
/// When the playing picture takes up a new place (another page's preview, or a title's page), it fades in there instead of jumping.
/// The picture is a window of its own behind the app's, so it cannot be slid smoothly from one place to the other.
/// </summary>
public static class PictureReveal
{
    /// <param name="elsewhere">It is now another page's preview (or was not showing at all).</param>
    /// <param name="windowResized">The window changed size: the picture follows its edge, and must not blink all the way.</param>
    public static bool Needed(bool elsewhere, bool windowResized, double oldWidth, double oldHeight, double newWidth, double newHeight) =>
        elsewhere || !windowResized && (Math.Abs(newWidth - oldWidth) > 8 || Math.Abs(newHeight - oldHeight) > 8);

    /// <summary>How much of the picture is showing, 0 to 1, this far into a fade of <paramref name="milliseconds"/>: slow at both ends.</summary>
    public static double Shown(double elapsed, double milliseconds) =>
        elapsed >= milliseconds ? 1 : (1 - Math.Cos(Math.PI * Math.Max(0, elapsed) / milliseconds)) / 2;
}
