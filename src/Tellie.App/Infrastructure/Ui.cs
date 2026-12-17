using System.Windows;
using System.Windows.Threading;

namespace Tellie.App.Infrastructure;

public static class Ui
{
    public static Dispatcher Dispatcher => Application.Current.Dispatcher;
    public static void Post(Action a) { if (Dispatcher.CheckAccess()) a(); else Dispatcher.BeginInvoke(a); }
    public static Task RunAsync(Action a) => Dispatcher.CheckAccess() ? Run(a) : Dispatcher.InvokeAsync(a).Task;
    private static Task Run(Action a) { a(); return Task.CompletedTask; }
}
