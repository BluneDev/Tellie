using Tellie.Core.Channels;
using Xunit;

namespace Tellie.Tests;

public class AutoCategoriesTests
{
    [Theory]
    [InlineData("Sports", "UK| SPORTS HD", true)]
    [InlineData("Kids", "Kids & Family", true)]
    [InlineData("Kids", "Kidnapped 24", false)]
    [InlineData("Entertainment", "US 24/7", true)]
    [InlineData("News", "Newcastle", false)]
    public void Categories_are_picked_by_the_start_of_a_word(string genre, string category, bool expected) =>
        Assert.Equal(expected, AutoCategories.Matches(genre, category));

    [Fact]
    public void Each_genre_is_written_with_a_capital() =>
        Assert.All(AutoCategories.Names, n => Assert.True(char.IsUpper(n[0]) && !n.StartsWith("All "), n));
}
