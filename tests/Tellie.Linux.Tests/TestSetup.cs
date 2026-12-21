using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Headless;
using Tellie.App.Linux;

[assembly: AvaloniaTestApplication(typeof(Tellie.Linux.Tests.TestAppBuilder))]

namespace Tellie.Linux.Tests;

public static class TestAppBuilder
{
    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<global::Tellie.App.Linux.App>().UseHeadless(new AvaloniaHeadlessPlatformOptions());
}

/// <summary>Every test run gets its own data folder, so nothing touches a real Tellie's settings or database.</summary>
internal static class DataFolder
{
    public static readonly string Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "tellie-linux-tests-" + Guid.NewGuid().ToString("N"));

    [ModuleInitializer]
    public static void Init()
    {
        Directory.CreateDirectory(Path);
        Environment.SetEnvironmentVariable("TELLIE_DATA", Path);
        Environment.SetEnvironmentVariable("TELLIE_SILENT", "1");
    }
}
