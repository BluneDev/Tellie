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

    /// <summary>The normal view's picture, flush top right and faded into the page. Smaller on Movies and Series, to leave the page its room.</summary>
    public const double FlushWidth = 320, FlushHeight = 180;
    public const double LiveFlushWidth = 530, LiveFlushHeight = 300;
    /// <summary>While something plays on, the rows of posters start here and the flush picture stands on that line.</summary>
    public const double VodListTop = 240, VodFlushTop = VodListTop - FlushHeight;

    /// <summary>
    /// The box, 16:9: no taller than about a third of the screen, nor than what the guide leaves. It is the same on Live TV,
    /// Movies and Series, so the picture stays put from page to page, with room under it for the rows of posters.
    /// </summary>
    public static (double Width, double Height) Size(int guideRows, double screenHeight)
    {
        var room = Math.Round((screenHeight > 0 ? screenHeight : 540) * 0.32);
        var high = Math.Max(150, Math.Min(GuideTop(guideRows, screenHeight) - 48, room));
        return (Math.Round(high * 16 / 9), high);
    }

    /// <summary>The normal view's picture is darkened along its top, so the tabs and clock can be read over it.</summary>
    public static double ShadeHeight(double pictureHeight) => Math.Round(pictureHeight * 96 / 261);

    public const double PillsGap = 8;
    /// <summary>Normal view while something plays: the buttons' height on the left, under the text (which ends by 188) and above the rows (240).</summary>
    public const double PillsBesideTop = 208;

    /// <summary>
    /// Where the posters start under a box <paramref name="height"/> high: below the Size, Sort and Category buttons that sit under
    /// it. Starting level with them, the rows lay over the buttons and took their clicks.
    /// </summary>
    public static double ListTop(double height) => Math.Max(188, Top + height + PillsGap + 28);
}
