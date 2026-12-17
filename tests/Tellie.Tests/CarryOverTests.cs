using Tellie.Data;
using Xunit;

namespace Tellie.Tests;

public class CarryOverTests
{
    [Fact]
    public void Copies_old_data_once_and_leaves_the_old_folder_alone()
    {
        var root = Path.Combine(Path.GetTempPath(), "tellie-carry-" + Guid.NewGuid().ToString("N"));
        var old = Path.Combine(root, "old");
        var now = Path.Combine(root, "new");
        Directory.CreateDirectory(old);
        File.WriteAllText(Path.Combine(old, "imdtv.db"), "database");
        File.WriteAllText(Path.Combine(old, "settings.json"), "settings");
        try
        {
            Assert.True(DataFolderCarryOver.Run(old, now));
            Assert.Equal("database", File.ReadAllText(Path.Combine(now, "tellie.db")));
            Assert.Equal("settings", File.ReadAllText(Path.Combine(now, "settings.json")));
            Assert.Equal("database", File.ReadAllText(Path.Combine(old, "imdtv.db")));

            File.WriteAllText(Path.Combine(now, "tellie.db"), "newer");
            Assert.False(DataFolderCarryOver.Run(old, now));
            Assert.Equal("newer", File.ReadAllText(Path.Combine(now, "tellie.db")));

            Assert.False(DataFolderCarryOver.Run(Path.Combine(root, "nothing-here"), Path.Combine(root, "other")));
            Assert.False(Directory.Exists(Path.Combine(root, "other")));
        }
        finally { Directory.Delete(root, recursive: true); }
    }
}
