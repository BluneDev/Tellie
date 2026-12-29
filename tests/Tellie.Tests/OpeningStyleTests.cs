using Tellie.Core.Backup;
using Tellie.Core.Settings;
using Xunit;

namespace Tellie.Tests;

public class OpeningStyleTests
{
    [Fact]
    public void The_opening_animation_is_Switch_on_until_another_is_picked()
        => Assert.Equal(OpeningStyle.SwitchOn, new AppSettings().OpeningStyle);

    [Fact]
    public void The_opening_sound_is_off_until_turned_on_and_is_then_Swell()
    {
        Assert.False(new AppSettings().OpeningSoundOn);
        Assert.Equal(OpeningSound.Swell, new AppSettings().OpeningTune);
    }

    [Fact]
    public void A_backup_carries_the_sound_and_whether_it_is_on()
    {
        var file = new BackupFile { Settings = new AppSettings { OpeningSoundOn = true, OpeningTune = OpeningSound.OldTv } };
        var read = BackupFile.Decode(BackupFile.Encode(file)).Settings;
        Assert.True(read.OpeningSoundOn);
        Assert.Equal(OpeningSound.OldTv, read.OpeningTune);
        var android = BackupFile.Decode("""{ "version": 1, "settings": { "openingTune": "OLD_TV" } }""");
        Assert.Equal(OpeningSound.OldTv, android.Settings.OpeningTune);
    }

    [Fact] // a copy on the owner's PC saved an on/off switch under this name for an evening
    public void The_earlier_sound_switch_is_passed_over()
        => Assert.False(BackupFile.Decode("""{ "version": 1, "settings": { "openingSound": true } }""").Settings.OpeningSoundOn);

    [Fact]
    public void A_backup_carries_the_picked_animation()
    {
        var file = new BackupFile { Settings = new AppSettings { OpeningStyle = OpeningStyle.Neon } };
        Assert.Equal(OpeningStyle.Neon, BackupFile.Decode(BackupFile.Encode(file)).Settings.OpeningStyle);
    }

    [Fact]
    public void A_backup_reads_the_names_the_Android_app_writes()
    {
        var read = BackupFile.Decode("""{ "version": 1, "settings": { "openingStyle": "SWITCH_ON" } }""");
        Assert.Equal(OpeningStyle.SwitchOn, read.Settings.OpeningStyle);
        Assert.Equal(OpeningStyle.Comet, BackupFile.Decode("""{ "version": 1, "settings": { "openingStyle": "COMET" } }""").Settings.OpeningStyle);
    }
}
