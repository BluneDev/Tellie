using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Tellie.App.Controls;

/// <summary>One line of a menu. <see cref="Sub"/> opens another level (the "›" entries).</summary>
public sealed record MenuEntry(string Label, Action? Run = null, Func<IReadOnlyList<MenuEntry>>? Sub = null, bool Ticked = false, bool Current = false);

/// <summary>The original's centred menu over a dimmed screen, used instead of drop-down context menus.</summary>
public static class TvMenu
{
    private static Grid? _host;
    private static readonly Stack<(string Title, IReadOnlyList<MenuEntry> Items)> Levels = new();
    private static IInputElement? _returnFocus;

    public static bool IsOpen => Levels.Count > 0;

    public static void Attach(Grid host) => _host = host;

    public static void Show(string title, IReadOnlyList<MenuEntry> items)
    {
        if (_host == null || items.Count == 0) return;
        if (!IsOpen) _returnFocus = Keyboard.FocusedElement;
        Levels.Clear();
        Levels.Push((title, items));
        Build();
    }

    public static void Close()
    {
        if (!IsOpen) return;
        Levels.Clear();
        _host!.Children.Clear();
        _host.Visibility = Visibility.Collapsed;
        (_returnFocus as UIElement)?.Focus();
    }

    private static void Back()
    {
        if (Levels.Count > 1) { Levels.Pop(); Build(); }
        else Close();
    }

    public static bool HandleKey(Key key)
    {
        if (!IsOpen) return false;
        var focused = Keyboard.FocusedElement as Button;
        switch (key)
        {
            case Key.Escape: case Key.Back: case Key.BrowserBack: Back(); return true;
            case Key.Left: if (Levels.Count > 1) Back(); return true;
            case Key.Up: focused?.MoveFocus(new TraversalRequest(FocusNavigationDirection.Previous)); return true;
            case Key.Down: focused?.MoveFocus(new TraversalRequest(FocusNavigationDirection.Next)); return true;
            case Key.Right: if (focused?.Tag is MenuEntry { Sub: not null } e) Pick(e); return true;
            case Key.Enter: case Key.Tab: return false;
            default: return true; // nothing behind the menu reacts
        }
    }

    private static void Pick(MenuEntry entry)
    {
        if (entry.Sub != null)
        {
            var sub = entry.Sub();
            if (sub.Count == 0) return;
            Levels.Push((entry.Label, sub));
            Build();
            return;
        }
        Close();
        entry.Run?.Invoke();
    }

    private static void Build()
    {
        var host = _host!;
        var (title, items) = Levels.Peek();
        host.Children.Clear();
        host.Visibility = Visibility.Visible;

        var dim = new Border { Background = new SolidColorBrush(Color.FromArgb(0x99, 0, 0, 0)) };
        dim.MouseLeftButtonDown += (_, _) => Close();
        dim.MouseRightButtonDown += (_, _) => Close();
        Motion.SetAppear(dim, true);
        host.Children.Add(dim);

        var list = new StackPanel();
        Button? first = null;
        foreach (var item in items)
        {
            var row = new DockPanel();
            if (item.Sub != null) { var arrow = Tv.Text("›", 18); DockPanel.SetDock(arrow, Dock.Right); row.Children.Add(arrow); }
            row.Children.Add(Tv.Text((item.Ticked ? "✓  " : "") + item.Label, 15).With(v: VerticalAlignment.Center));
            var button = new Button { Content = row, Tag = item, Padding = new Thickness(14, 7, 14, 7), Margin = new Thickness(0, 0, 0, 2), MinHeight = 34 };
            button.SetResourceReference(FrameworkElement.StyleProperty, "TvItem");
            button.Padding = new Thickness(14, 7, 14, 7);
            Tv.SetRadius(button, new CornerRadius(8));
            button.Click += (s, _) => Pick((MenuEntry)((Button)s).Tag);
            list.Children.Add(button);
            if (first == null || item.Current) first = button;
        }

        var heading = Tv.Muted(title, 15, FontWeights.SemiBold);
        heading.Margin = new Thickness(0, 0, 0, 10);
        heading.TextWrapping = TextWrapping.Wrap;
        var panel = new StackPanel();
        panel.Children.Add(heading);
        var scroll = new ScrollViewer { Content = list, MaxHeight = Math.Max(120, host.ActualHeight > 0 ? host.ActualHeight - 140 : 400) };
        scroll.SetResourceReference(FrameworkElement.StyleProperty, "TvScroll");
        KeyboardNavigation.SetDirectionalNavigation(list, KeyboardNavigationMode.Cycle);
        KeyboardNavigation.SetTabNavigation(list, KeyboardNavigationMode.Cycle);
        panel.Children.Add(scroll);

        var frame = Tv.Box("TvMenu", 12, panel);
        frame.Width = 420; frame.Padding = new Thickness(20);
        frame.HorizontalAlignment = HorizontalAlignment.Center; frame.VerticalAlignment = VerticalAlignment.Center;
        Motion.SetFromY(frame, 18);
        Motion.SetAppear(frame, true);
        host.Children.Add(frame);
        Tv.FocusLater(first);
    }
}
