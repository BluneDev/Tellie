using Tellie.Core.Channels;
using Xunit;

namespace Tellie.Tests;

public class AutoCategoriesTests
{
    [Theory]
    [InlineData("All sports", "UK| SPORTS HD", true)]
    [InlineData("All kids", "Kids & Family", true)]
    [InlineData("All kids", "Kidnapped 24", false)]
    [InlineData("All entertainment", "US 24/7", true)]
    [InlineData("All news", "Newcastle", false)]
    public void Categories_are_picked_by_the_start_of_a_word(string genre, string category, bool expected) =>
        Assert.Equal(expected, AutoCategories.Matches(genre, category));
}
