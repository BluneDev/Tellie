using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Headless;
using Tellie.App.Linux;

[assembly: AvaloniaTestApplication(typeof(Tellie.Linux.Tests.TestAppBuilder))]
// One screen thread for the whole run, as the app has. With one per test, a clock left running by an earlier test's window
// updated it on a background thread, which took the whole test run down.
[assembly: Avalonia.Headless.AvaloniaTestIsolation(Avalonia.Headless.AvaloniaTestIsolationLevel.PerAssembly)]

namespace Tellie.Linux.Tests;

public static class TestAppBuilder
{
    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<global::Tellie.App.Linux.App>().UseSkia().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
        // As the app does: view models on other threads must hand their changes to the UI thread.
        .AfterSetup(_ => { Tellie.App.Infrastructure.Ui.Backend = new AvaloniaUiBackend(); Motion.Enabled = false; }); // nothing half faded when a test looks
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
