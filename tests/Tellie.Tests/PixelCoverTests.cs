using Tellie.Core.Video;
using Xunit;

namespace Tellie.Tests;

/// <summary>
/// Tellie's window is see-through where the picture is, with the video in a window behind it. At 150% scaling an edge can fall
/// part-way through a screen pixel; that pixel is then partly see-through, and the video window has to be under all of it.
/// </summary>
public class PixelCoverTests
{
    [Theory]
    [InlineData(81.6, 57.0, 1221.4, 693.0, 81, 57, 1141, 636)]          // part pixels: out to the whole pixel on both sides
    [InlineData(100.5, 50.5, 739.5, 409.5, 100, 50, 640, 360)]
    [InlineData(-1000.4, -197.0, -360.6, 163.0, -1001, -197, 641, 360)] // a screen to the left of the main one
    [InlineData(99.9999999, 50.0000001, 740.0000001, 409.9999999, 100, 50, 640, 360)] // only arithmetic noise: nothing added
    public void The_video_window_is_under_every_pixel_the_picture_shows_through(double left, double top, double right, double bottom, int x, int y, int width, int height) =>
        Assert.Equal((x, y, width, height), PixelCover.Around(left, top, right, bottom));
}
