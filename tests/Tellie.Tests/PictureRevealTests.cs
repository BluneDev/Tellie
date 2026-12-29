using Tellie.Core.Video;

namespace Tellie.Tests;

/// <summary>When the playing picture takes a new place on the screen it fades in there, rather than jumping. In the same place it stays put.</summary>
public class PictureRevealTests
{
    private static readonly (double X, double Y, double Width, double Height) Corner = (430, 0, 530, 300);

    [Fact] public void Appearing_fades_in() => Assert.True(PictureReveal.Needed(appearing: true, windowResized: false, Corner, Corner));
    [Fact] public void Changing_page_leaves_a_picture_in_the_same_place_alone() => Assert.False(PictureReveal.Needed(false, false, Corner, Corner));
    [Fact] public void A_picture_that_grows_fades_in() => Assert.True(PictureReveal.Needed(false, false, (640, 0, 320, 180), Corner));
    [Fact] public void A_picture_that_moves_fades_in() => Assert.True(PictureReveal.Needed(false, false, (430, 60, 530, 300), Corner));
    [Fact] public void Resizing_the_window_does_not_make_the_picture_blink() => Assert.False(PictureReveal.Needed(false, true, (640, 0, 320, 180), Corner));
    [Fact] public void A_nudge_of_a_few_pixels_is_left_alone() => Assert.False(PictureReveal.Needed(false, false, (433, 2, 527, 298), Corner));

    [Fact]
    public void The_picture_comes_in_gently_and_ends_fully_shown()
    {
        Assert.Equal(0, PictureReveal.Shown(0, 600));
        Assert.Equal(0.5, PictureReveal.Shown(300, 600), 3);
        Assert.Equal(1, PictureReveal.Shown(600, 600));
        Assert.Equal(1, PictureReveal.Shown(5000, 600));
        Assert.True(PictureReveal.Shown(60, 600) < 0.05, "it should start slowly");
    }
}
