using Tellie.Core.Settings;
using Xunit;

namespace Tellie.Tests;

public sealed class StartOnFavouriteDefaultTests
{
    private static string TempPath() => Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());

    [Fact]
    public void A_new_install_opens_on_the_first_favourite() => Assert.True(new SettingsStore(TempPath()).Current.StartOnFirstFavourite);

    [Fact] // every install saved "false" while the last channel was the default: all move over once
    public void The_old_saved_value_does_not_keep_the_last_channel()
    {
        var path = TempPath();
        File.WriteAllText(path, """{ "StartOnFirstFavourite": false }""");
        Assert.True(new SettingsStore(path).Current.StartOnFirstFavourite);
    }

    [Fact]
    public void Choosing_the_last_channel_again_is_kept()
    {
        var path = TempPath();
        new SettingsStore(path).Update(s => s.StartOnFirstFavourite = false);
        Assert.False(new SettingsStore(path).Current.StartOnFirstFavourite);
    }
}
