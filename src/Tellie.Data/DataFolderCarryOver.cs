namespace Tellie.Data;

/// <summary>Earlier builds kept their data under another name. This brings it across on the first start under the new one.</summary>
public static class DataFolderCarryOver
{
    /// <summary>Copies settings and the database if the new folder has no database yet. The old folder is never changed.</summary>
    public static bool Run(string oldFolder, string newFolder)
    {
        if (!File.Exists(Path.Combine(oldFolder, "imdtv.db")) || File.Exists(Path.Combine(newFolder, "tellie.db"))) return false;
        Directory.CreateDirectory(newFolder);
        // The database goes last: its appearing is what marks the job as done, so an interrupted copy is retried.
        foreach (var (from, to) in new[] { ("settings.json", "settings.json"), ("imdtv.db-wal", "tellie.db-wal"), ("imdtv.db-shm", "tellie.db-shm"), ("imdtv.db", "tellie.db") })
            if (File.Exists(Path.Combine(oldFolder, from))) File.Copy(Path.Combine(oldFolder, from), Path.Combine(newFolder, to), overwrite: true);
        return true;
    }
}
