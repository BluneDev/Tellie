namespace Tellie.App.Infrastructure;

public static class AppPaths
{
    private static readonly string Local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
    private static readonly string? Custom = Environment.GetEnvironmentVariable("TELLIE_DATA") is { Length: > 0 } c ? c : null;

    public static readonly string Root = Custom ?? Path.Combine(Local, "Tellie");
    public static string Database => Path.Combine(Root, "tellie.db");
    public static string SettingsFile => Path.Combine(Root, "settings.json");
    public static string SafetyBackups => Path.Combine(Root, "backups");
    public static string LogDir => Path.Combine(Root, "logs");
    public static string LogoDir => Path.Combine(Root, "logos");
    public static string DefaultRecordings => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyVideos), "Tellie Recordings");
    public static string Snapshots => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "Tellie");

    public static void CarryOverOldData()
    {
        if (Custom == null) Tellie.Data.DataFolderCarryOver.Run(Path.Combine(Local, "ImdTv"), Root);
    }
}
