using Tellie.Core.Settings;
using Xunit;

namespace Tellie.Tests;

public class SettingsChoiceTests
{
    [Theory]
    [InlineData(0)] [InlineData(6)] [InlineData(12)] [InlineData(24)] [InlineData(48)] [InlineData(72)] [InlineData(168)]
    public void Every_playlist_update_choice_on_the_settings_screen_is_kept(int hours) =>
        Assert.Equal(hours, new AppSettings { PlaylistUpdateHours = hours }.Clamped().PlaylistUpdateHours);

    [Theory]
    [InlineData(0)] [InlineData(6)] [InlineData(12)] [InlineData(24)] [InlineData(48)] [InlineData(72)]
    public void Every_guide_update_choice_on_the_settings_screen_is_kept(int hours) =>
        Assert.Equal(hours, new AppSettings { EpgUpdateIntervalHours = hours }.Clamped().EpgUpdateIntervalHours);
}
