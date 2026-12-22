using Tellie.Playback;
using Xunit;

namespace Tellie.Tests;

public class VideoShapeTests
{
    [Theory]
    [InlineData(1920, 1088, 1920, 1080)] // padding the decoder adds under a 1080p picture
    [InlineData(1920, 1090, 1920, 1080)] // and what software decoding adds, which drew thin bars down the sides
    [InlineData(1920, 1080, 1920, 1080)]
    [InlineData(1920, 1200, 1728, 1080)] // a genuinely taller picture is only scaled
    [InlineData(3840, 2160, 1920, 1080)]
    [InlineData(720, 576, 720, 576)]
    public void The_frame_kept_is_the_picture_without_the_decoders_padding(int width, int height, int keptWidth, int keptHeight) =>
        Assert.Equal((keptWidth, keptHeight), VideoFrameBuffer.Kept(width, height));

    [Theory]
    [InlineData(null, 16.0 / 9, 1902, 1080, 16.0 / 9)] // the stream's shape, not the frame's
    [InlineData(null, 16.0 / 9, 720, 576, 16.0 / 9)]   // an anamorphic SD channel
    [InlineData(null, null, 720, 576, 1.25)]           // until the stream says
    [InlineData("4:3", 16.0 / 9, 1920, 1080, 4.0 / 3)]
    [InlineData("16:9", 4.0 / 3, 720, 576, 16.0 / 9)]
    [InlineData("stretch", 4.0 / 3, 720, 576, 2.0)]    // the space it is drawn in
    public void The_picture_is_drawn_in_the_shape_chosen_or_the_streams_own(string? chosen, double? source, int width, int height, double shape) =>
        Assert.Equal(shape, PictureShape.Of(chosen, source, width, height, area: 2.0), 6);
}
