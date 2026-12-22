using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;

namespace Tellie.App.Linux;

/// <summary>One line of a menu. <see cref="Sub"/> opens another level (the "›" entries).</summary>
public sealed record MenuEntry(string Label, Action? Run = null, Func<IReadOnlyList<MenuEntry>>? Sub = null, bool Ticked = false, bool Current = false);

/// <summary>The centred menu over a dimmed screen, as <c>TvMenu</c> draws it on Windows.</summary>
public static class TvMenu
{
    private static Overlay.Layer? _layer;
    private static readonly Stack<(string Title, IReadOnlyList<MenuEntry> Items)> Levels = new();

    public static bool IsOpen => _layer != null;
    /// <summary>The rows now showing (tests press them).</summary>
    public static IReadOnlyList<Button> Rows { get; private set; } = Array.Empty<Button>();

    public static Overlay.Layer? Show(string title, IReadOnlyList<MenuEntry> items)
    {
        if (items.Count == 0) return null;
        Close();
        Levels.Clear();
        Levels.Push((title, items));
        var body = new ContentControl { Focusable = false };
        var frame = new Border { Width = 420, Padding = new Thickness(20), CornerRadius = new CornerRadius(12), Child = body };
        frame.Bind(Border.BackgroundProperty, frame.GetResourceObservable("Menu"));
        _layer = Overlay.Show(frame, key =>
        {
            if (key is Key.Escape or Key.Back or Key.BrowserBack or Key.Left && Levels.Count > 1) { Levels.Pop(); Build(body); return true; }
            if (key == Key.Left) return true;
            if (key == Key.Right)
            {
                if (Rows.FirstOrDefault(r => r.IsFocused)?.Tag is MenuEntry { Sub: not null } e) Pick(body, e);
                return true;
            }
            return false;
        });
        if (_layer == null) return null;
        _layer.Closed += () => { _layer = null; Levels.Clear(); Rows = Array.Empty<Button>(); };
        Build(body);
        return _layer;
    }

    public static void Close() => _layer?.Close();

    private static void Pick(ContentControl body, MenuEntry entry)
    {
        if (entry.Sub != null)
        {
            var sub = entry.Sub();
            if (sub.Count == 0) return;
            Levels.Push((entry.Label, sub));
            Build(body);
            return;
        }
        Close();
        entry.Run?.Invoke();
    }

    private static void Build(ContentControl body)
    {
        var (title, items) = Levels.Peek();
        var list = new StackPanel { Spacing = 2 };
        var rows = new List<Button>();
        Button? first = null;
        foreach (var item in items)
        {
            var row = new DockPanel();
            if (item.Sub != null) { var arrow = new TextBlock { Text = "›", FontSize = 18, VerticalAlignment = VerticalAlignment.Center }; DockPanel.SetDock(arrow, Dock.Right); row.Children.Add(arrow); }
            row.Children.Add(new TextBlock { Text = (item.Ticked ? "✓  " : "") + item.Label, FontSize = 15, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis });
            var button = new Button { Content = row, Tag = item, Padding = new Thickness(14, 7), Margin = new Thickness(0), MinHeight = 34, CornerRadius = new CornerRadius(8) };
            button.Classes.Add("tv"); button.Classes.Add("item");
            button.Click += (s, _) => Pick(body, (MenuEntry)((Button)s!).Tag!);
            rows.Add(button);
            list.Children.Add(button);
            if (first == null || item.Current) first = button;
        }
        Rows = rows;
        var heading = new TextBlock { Text = title, FontSize = 15, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 10) };
        heading.Classes.Add("ink-dim");
        body.Content = new StackPanel { Children = { heading, new ScrollViewer { Content = list, MaxHeight = 390 } } };
        Overlay.FocusLater(first);
    }
}

/// <summary>A list of choices where the caller waits for the one picked; null when left.</summary>
public static class MenuDialog
{
    public static Task<int?> ShowAsync(string title, IReadOnlyList<string> options)
    {
        var done = new TaskCompletionSource<int?>();
        int? picked = null;
        var layer = TvMenu.Show(title, options.Select((o, i) => new MenuEntry(o, () => picked = i)).ToList());
        if (layer == null) return Task.FromResult<int?>(null);
        // Closing comes before the row's own action, so the answer is read after both.
        layer.Closed += () => Avalonia.Threading.Dispatcher.UIThread.Post(() => done.TrySetResult(picked));
        return done.Task;
    }
}
