using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Tellie.App.Infrastructure;

namespace Tellie.App.Linux;

/// <summary>The Avalonia head's answer to the seams: the UI thread, and dialogs drawn inside the main window (file pickers are the system's own, as on Windows).</summary>
public sealed class AvaloniaUiBackend : IUiThread, IDialogHost
{
    /// <summary>Raised when a question opens (tests answer it from here).</summary>
    public event Action<Control>? DialogOpened;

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

    private Task<object?> Show(string title, string message, IEnumerable<(string Text, object? Value)> buttons, TextBox? box = null)
    {
        var done = new TaskCompletionSource<object?>();
        var body = new StackPanel();
        var heading = new TextBlock { Text = title, FontSize = 15, FontWeight = Avalonia.Media.FontWeight.SemiBold, TextWrapping = Avalonia.Media.TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 10) };
        if (message.Length > 0) heading.Classes.Add("ink-dim"); // with nothing under it, the heading is the question itself
        body.Children.Add(heading);
        if (message.Length > 0) body.Children.Add(new TextBlock { Text = message, FontSize = 13, TextWrapping = Avalonia.Media.TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 10) });
        if (box != null) body.Children.Add(box);
        // A question on its own is a narrow box with everything down its middle; one asking for text keeps the room to type.
        var asks = box == null;
        if (asks)
            foreach (var text in body.Children.OfType<TextBlock>()) text.TextAlignment = Avalonia.Media.TextAlignment.Center;
        var frame = new Border { Width = asks ? 300 : 420, Padding = new Thickness(20), CornerRadius = new CornerRadius(12), Child = body };
        frame.Bind(Border.BackgroundProperty, frame.GetResourceObservable("Menu"));

        object? answer = null;
        Overlay.Layer? layer = null;
        Button? first = null;
        foreach (var (label, value) in buttons)
        {
            var b = new Button { Content = label, Padding = new Thickness(14, 7), Margin = new Thickness(0, first == null ? 12 : 2, 0, 0), CornerRadius = new CornerRadius(8) };
            b.Classes.Add("tv"); b.Classes.Add("item");
            if (asks) (b.HorizontalAlignment, b.HorizontalContentAlignment) = (Avalonia.Layout.HorizontalAlignment.Stretch, Avalonia.Layout.HorizontalAlignment.Center);
            b.Click += (_, _) => { answer = value is Func<object?> f ? f() : value; layer?.Close(); };
            body.Children.Add(b);
            first ??= b;
        }
        layer = Overlay.Show(frame, closeOnOutsideClick: false);
        if (layer == null) return Task.FromResult<object?>(null);
        layer.Closed += () => done.TrySetResult(answer);
        if (box != null)
            box.KeyDown += (_, e) => { if (e.Key == Avalonia.Input.Key.Enter) { answer = box.Text ?? ""; e.Handled = true; layer.Close(); } };
        Overlay.FocusLater((Control?)box ?? first);
        DialogOpened?.Invoke(frame);
        return done.Task;
    }

    public bool Confirm(string title, string message, string yes, string no) =>
        Run(() => Show(title, message, new (string, object?)[] { (yes, true), (no, false) })) is true;

    public void Message(string title, string message) =>
        Run(() => Show(title, message, new (string, object?)[] { ("OK", true) }));

    public string? Prompt(string title, string message, string initial, bool secret, string ok)
    {
        var box = new TextBox { Text = initial, FontSize = 14, PasswordChar = secret ? '•' : '\0' };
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
