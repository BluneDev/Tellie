using Tellie.Core.Video;

namespace Tellie.Tests;

/// <summary>When the playing picture takes a new place on the screen it fades in there, rather than jumping.</summary>
public class PictureRevealTests
{
    [Fact] public void Another_pages_picture_fades_in() => Assert.True(PictureReveal.Needed(elsewhere: true, windowResized: false, 530, 300, 320, 180));
    [Fact] public void Another_pages_picture_fades_in_even_at_the_same_size() => Assert.True(PictureReveal.Needed(true, false, 320, 180, 320, 180));
    [Fact] public void A_picture_that_grows_on_its_page_fades_in() => Assert.True(PictureReveal.Needed(false, false, 320, 180, 530, 300));
    [Fact] public void Resizing_the_window_does_not_make_the_picture_blink() => Assert.False(PictureReveal.Needed(false, true, 320, 180, 530, 300));
    [Fact] public void A_nudge_of_a_few_pixels_is_left_alone() => Assert.False(PictureReveal.Needed(false, false, 530, 300, 533, 298));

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
