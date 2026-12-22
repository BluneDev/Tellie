using Tellie.Core.Settings;
using Xunit;

namespace Tellie.Tests;

public sealed class HomePageDefaultTests
{
    private static SettingsStore Load(string? json)
    {
        var path = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
        if (json != null) File.WriteAllText(path, json);
        return new SettingsStore(path);
    }

    [Fact]
    public void Home_is_off_until_asked_for() => Assert.False(Load(null).Current.TabShown("home"));

    [Fact] // settings saved while Home was on by default must not keep it on
    public void The_old_saved_value_does_not_switch_it_on() => Assert.False(Load("""{ "HomePage": true }""").Current.TabShown("home"));

    [Fact]
    public void Switching_it_on_is_kept()
    {
        var path = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
        new SettingsStore(path).Update(s => s.HomePage = true);
        Assert.True(new SettingsStore(path).Current.TabShown("home"));
    }
}
