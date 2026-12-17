using Velopack;

namespace Tellie.App;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        // Must come first: the installer and updater start the app to do their own work, and it has to answer and leave
        // before any window appears. It also installs an update downloaded last time. Started normally, it just returns.
        VelopackApp.Build().Run();

        var app = new App();
        app.InitializeComponent();
        app.Run();
    }
}
