using Tellie.App.ViewModels;

namespace Tellie.Tests;

public class DefaultPlaylistNameTests
{
    [Theory]
    [InlineData("http://tv.example.com:8080/get.php", "tv.example.com")]
    [InlineData("/home/me/lists/Sport.m3u", "Sport")]
    [InlineData("C:\\Lists\\Evening.m3u8", "Evening")]
    [InlineData("file:///home/me/news.m3u", "news")]
    [InlineData("", "Playlist")]
    [InlineData("   ", "Playlist")]
    public void A_source_with_no_name_is_named_from_its_address_or_file(string url, string expected) =>
        Assert.Equal(expected, PlaylistsViewModel.DefaultName(url));
}
