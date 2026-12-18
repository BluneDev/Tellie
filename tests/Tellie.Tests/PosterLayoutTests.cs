using Tellie.Core.Settings;
using Xunit;

namespace Tellie.Tests;

public class PosterLayoutTests
{
    [Fact]
    public void Large_is_the_size_posters_have_always_been()
    {
        var large = PosterLayout.For(PosterSize.Large);
        Assert.Equal((110d, 165d), (large.Width, large.Height));
        Assert.Equal((124d, 189d, 205d), (large.CellWidth, large.CellHeight, large.RowHeight));
    }

    [Theory]
    [InlineData(PosterSize.Large, 7)]
    [InlineData(PosterSize.Medium, 8)]
    [InlineData(PosterSize.Small, 10)]
    public void Smaller_posters_fit_more_across(PosterSize size, int across)
    {
        var layout = PosterLayout.For(size);
        Assert.Equal(across, layout.Columns);
        Assert.True(layout.Columns * layout.CellWidth <= PosterLayout.GridWidth);
    }

    [Theory]
    [InlineData(PosterSize.Large)]
    [InlineData(PosterSize.Medium)]
    [InlineData(PosterSize.Small)]
    public void Every_size_keeps_the_poster_shape(PosterSize size) =>
        Assert.Equal(1.5, PosterLayout.For(size).Height / PosterLayout.For(size).Width, 3);

    [Fact]
    public void Posters_start_large() => Assert.Equal(PosterSize.Large, new AppSettings().PosterSize);
}
