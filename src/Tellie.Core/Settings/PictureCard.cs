namespace Tellie.Core.Settings;

/// <summary>The Alternative UI's rounded picture, top right: the same box on Live, Movies and Series.</summary>
public static class PictureCard
{
    public const double Top = 38, Right = 14, Corner = 12, RowPitch = 38;

    /// <summary>Where the TV guide starts: under the rows wanted, leaving room for the heading and at least four rows.</summary>
    public static double GuideTop(int guideRows, double screenHeight)
    {
        var height = screenHeight > 0 ? screenHeight : 540;
        return Math.Clamp(height - 12 - 25 - guideRows * RowPitch, 236, Math.Max(236, height - 12 - 25 - 4 * RowPitch));
    }

    /// <summary>The box: what is left above the guide, 16:9.</summary>
    public static (double Width, double Height) Size(int guideRows, double screenHeight)
    {
        var high = Math.Max(150, GuideTop(guideRows, screenHeight) - 48);
        return (Math.Round(high * 16 / 9), high);
    }
}
