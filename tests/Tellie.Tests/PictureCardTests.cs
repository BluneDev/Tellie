using Tellie.Core.Settings;
using Xunit;

namespace Tellie.Tests;

public class PictureCardTests
{
    [Theory]
    [InlineData(7, 540, 336, 189)] // the default guide
    [InlineData(4, 540, 539, 303)] // fewer rows, a bigger picture
    [InlineData(15, 540, 334, 188)] // never pushed smaller than the guide allows
    public void The_box_is_the_height_left_above_the_guide_at_16_to_9(int rows, double screen, double width, double height) =>
        Assert.Equal((width, height), PictureCard.Size(rows, screen));
}
