using Tellie.Core.Settings;
using Xunit;

namespace Tellie.Tests;

public class PictureCardTests
{
    [Theory]
    [InlineData(7, 540, 308, 173)] // a third of the height at most, so there is room under it
    [InlineData(4, 540, 308, 173)] // fewer guide rows no longer make it bigger
    [InlineData(15, 540, 308, 173)]
    [InlineData(15, 800, 334, 188)] // nor is it ever taller than the guide leaves
    [InlineData(6, 548, 311, 175)]
    [InlineData(7, 400, 267, 150)] // never too small to be worth showing
    public void The_box_is_one_modest_size_on_every_page(int rows, double screen, double width, double height) =>
        Assert.Equal((width, height), PictureCard.Size(rows, screen));

    [Theory]
    [InlineData(261, 96)] // the size it was drawn for
    [InlineData(180, 66)] // on a smaller picture it takes the same share, not most of it
    public void The_dark_strip_along_the_top_of_the_picture_grows_and_shrinks_with_it(double picture, double strip) =>
        Assert.Equal(strip, PictureCard.ShadeHeight(picture));

    [Theory]
    [InlineData(173, 247)]
    [InlineData(150, 224)]
    [InlineData(80, 188)] // never higher than the posters usually start
    public void The_posters_start_below_the_buttons_under_the_box(double height, double top) =>
        Assert.Equal(top, PictureCard.ListTop(height));

    [Fact] // Live TV, Movies, Series and a title's page show the picture at one size, and the posters start under it
    public void The_flush_picture_is_one_size_everywhere() =>
        Assert.Equal((530d, 300d, 300d), (PictureCard.FlushWidth, PictureCard.FlushHeight, PictureCard.VodListTop));
}
