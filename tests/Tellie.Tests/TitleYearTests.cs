using Tellie.Core.Models;
using Xunit;

namespace Tellie.Tests;

public class TitleYearTests
{
    [Theory]
    [InlineData(1999, "Old (2025)", 1999)]          // the playlist's own year wins
    [InlineData(null, "D+ - The Simpsons (1989) (US)", 1989)]
    [InlineData(0, "Film (2025)", 2025)]
    [InlineData(null, "Film (3025)", null)]          // not a plausible year
    [InlineData(null, "Blade Runner 2049", null)]    // a number that is part of the name, not in brackets
    [InlineData(null, "", null)]
    public void The_year_comes_from_the_playlist_or_failing_that_the_name(int? year, string name, int? expected) =>
        Assert.Equal(expected, TitleYear.Resolve(year, name));
}
