using Tellie.Core.Channels;
using Xunit;

namespace Tellie.Tests;

public class AutoCategoriesTests
{
    [Theory]
    [InlineData("Sports", "UK: Skysports Main Event", "Sports", true)]
    [InlineData("Sports", "Sky One", "UK | SPORT HD", true)]
    [InlineData("News", "BBC News HD", null, true)]
    [InlineData("News", "Newstead TV", null, false)]
    [InlineData("Kids", "Nick Jr", null, true)]
    [InlineData("Kids", "Nickolas TV", null, false)]
    [InlineData("Movies", "Cinéma Classic", null, true)]
    public void Channels_are_picked_by_whole_words(string group, string channel, string? category, bool expected) =>
        Assert.Equal(expected, AutoCategories.Matches(group, channel, category));
}
