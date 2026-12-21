using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Layout;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Tellie.App.Infrastructure;

namespace Tellie.App.Linux;

/// <summary>The Avalonia head's answer to the seams: the UI thread, and dialogs as small windows over the main window.</summary>
public sealed class AvaloniaUiBackend : IUiThread, IDialogHost
{
    /// <summary>Raised when a dialog window opens (tests answer it from here).</summary>
    public event Action<Window>? DialogOpened;

    public bool CheckAccess() => Dispatcher.UIThread.CheckAccess();
    public void Post(Action a) => Dispatcher.UIThread.Post(a);

    private static Window? Owner => (Application.Current?.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)?.MainWindow;

    /// <summary>The calls are synchronous, as in the WPF head. On the UI thread the wait keeps the window system running; from another thread it simply waits.</summary>
    private T Run<T>(Func<Task<T>> work)
    {
        if (!Dispatcher.UIThread.CheckAccess()) return Dispatcher.UIThread.InvokeAsync(work).GetAwaiter().GetResult();
        var task = work();
        var frame = new DispatcherFrame();
        task.ContinueWith(_ => frame.Continue = false, TaskScheduler.Default);
        Dispatcher.UIThread.PushFrame(frame);
        return task.GetAwaiter().GetResult();
    }

    private Task<object?> Show(string title, string message, IEnumerable<(string Text, object? Value)> buttons, Control? extra = null, Func<object?>? read = null)
    {
        var done = new TaskCompletionSource<object?>();
        var text = new TextBlock { Text = message, TextWrapping = Avalonia.Media.TextWrapping.Wrap, MaxWidth = 480 };
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right };
        var body = new StackPanel { Spacing = 14, Margin = new Thickness(20) };
        body.Children.Add(text);
        if (extra != null) body.Children.Add(extra);
        body.Children.Add(row);
        var w = new Window
        {
            Title = title, Content = body, SizeToContent = SizeToContent.WidthAndHeight, CanResize = false,
            WindowStartupLocation = Owner != null ? WindowStartupLocation.CenterOwner : WindowStartupLocation.CenterScreen,
        };
        w.Classes.Add("dialog");
        foreach (var (label, value) in buttons)
        {
            var b = new Button { Content = label, MinWidth = 90 };
            b.Click += (_, _) => { w.Tag = value is Func<object?> f ? f() : value; w.Close(); };
            row.Children.Add(b);
        }
        w.Closed += (_, _) => done.TrySetResult(w.Tag);
        w.Opened += (_, _) => { if (extra != null) extra.Focus(); else (row.Children.FirstOrDefault() as Control)?.Focus(); };
        DialogOpened?.Invoke(w);
        if (Owner != null) _ = w.ShowDialog(Owner); else w.Show();
        return done.Task;
    }



    public bool Confirm(string title, string message, string yes, string no) =>
        Run(() => Show(title, message, new (string, object?)[] { (yes, true), (no, false) })) is true;

    public void Message(string title, string message) =>
        Run(() => Show(title, message, new (string, object?)[] { ("OK", true) }));

    public string? Prompt(string title, string message, string initial, bool secret, string ok)
    {
        var box = new TextBox { Text = initial, MinWidth = 320, PasswordChar = secret ? '•' : '\0' };
        return Run(() => Show(title, message, new (string, object?)[] { (ok, (Func<object?>)(() => box.Text ?? "")), ("Cancel", null) }, box)) as string;
    }

    public string? PickFolder(string title, string? initial) => Run(async () =>
    {
        if (Owner == null) return null;
        var r = await Owner.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = title, AllowMultiple = false });
        return r.FirstOrDefault()?.TryGetLocalPath();
    });

    public string? OpenFile(string title, string filter) => Run(async () =>
    {
        if (Owner == null) return null;
        var r = await Owner.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { Title = title, AllowMultiple = false, FileTypeFilter = Types(filter) });
        return r.FirstOrDefault()?.TryGetLocalPath();
    });

    public string? SaveFile(string title, string filter, string fileName) => Run(async () =>
    {
        if (Owner == null) return null;
        var r = await Owner.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions { Title = title, SuggestedFileName = fileName, FileTypeChoices = Types(filter) });
        return r?.TryGetLocalPath();
    });

    /// <summary>"Playlists|*.m3u;*.m3u8|All files|*.*" (the WPF form the shared code uses) as picker file types.</summary>
    public static List<FilePickerFileType> Types(string filter)
    {
        var parts = filter.Split('|');
        var list = new List<FilePickerFileType>();
        for (var i = 0; i + 1 < parts.Length; i += 2)
            list.Add(new FilePickerFileType(parts[i]) { Patterns = parts[i + 1].Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries) });
        return list;
    }
}
