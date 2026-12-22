using Tellie.Core.Channels;
using Xunit;

namespace Tellie.Tests;

public class AutoCategoriesTests
{
    [Theory]
    [InlineData("All Sports", "UK| SPORTS HD", true)]
    [InlineData("All Kids", "Kids & Family", true)]
    [InlineData("All Kids", "Kidnapped 24", false)]
    [InlineData("All Entertainment", "US 24/7", true)]
    [InlineData("All News", "Newcastle", false)]
    public void Categories_are_picked_by_the_start_of_a_word(string genre, string category, bool expected) =>
        Assert.Equal(expected, AutoCategories.Matches(genre, category));

    [Fact]
    public void Each_genre_is_written_with_two_capitals() =>
        Assert.All(AutoCategories.Names, n => Assert.True(n.Split(' ').All(w => char.IsUpper(w[0])), n));
}
