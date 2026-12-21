namespace Tellie.App.Infrastructure;

/// <summary>The thread the screens run on. Each head (WPF, Avalonia) supplies one.</summary>
public interface IUiThread
{
    bool CheckAccess();
    void Post(Action a);
}

/// <summary>Runs work on the UI thread. With no head installed (tests, tools) the work runs where it is called.</summary>
public static class Ui
{
    public static IUiThread? Backend { get; set; }

    public static void Post(Action a)
    {
        var b = Backend;
        if (b == null || b.CheckAccess()) a(); else b.Post(a);
    }

    public static Task RunAsync(Action a)
    {
        var b = Backend;
        if (b == null || b.CheckAccess()) { a(); return Task.CompletedTask; }
        var done = new TaskCompletionSource();
        b.Post(() => { try { a(); done.SetResult(); } catch (Exception ex) { done.SetException(ex); } });
        return done.Task;
    }
}
