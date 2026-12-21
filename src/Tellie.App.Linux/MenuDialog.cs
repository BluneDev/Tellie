using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Threading;

namespace Tellie.App.Linux;

/// <summary>A short list of choices in a small window: the menu for a playlist, a programme. Enter or a click picks, Escape leaves.</summary>
public static class MenuDialog
{
    public static Window? Current { get; private set; }

    /// <summary>Raised when a menu opens (tests answer it from here).</summary>
    public static event Action<Window, ListBox>? Opened;

    public static async Task<int?> ShowAsync(string title, IReadOnlyList<string> options)
    {
        var owner = (Application.Current?.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)?.MainWindow;
        var list = new ListBox { ItemsSource = options, SelectedIndex = 0, MinWidth = 280, MaxHeight = 420, Background = Avalonia.Media.Brushes.Transparent };
        var panel = new StackPanel { Margin = new Thickness(16), Spacing = 10 };
        panel.Children.Add(new TextBlock { Text = title, FontSize = 18, FontWeight = Avalonia.Media.FontWeight.SemiBold, TextTrimming = Avalonia.Media.TextTrimming.CharacterEllipsis, MaxWidth = 420 });
        panel.Children.Add(list);
        var w = new Window { Title = title, Content = panel, SizeToContent = SizeToContent.WidthAndHeight, CanResize = false, WindowStartupLocation = owner != null ? WindowStartupLocation.CenterOwner : WindowStartupLocation.CenterScreen };
        w.Classes.Add("dialog");
        int? picked = null;
        void Pick() { picked = list.SelectedIndex >= 0 ? list.SelectedIndex : null; w.Close(); }
        list.KeyDown += (_, e) => { if (e.Key == Key.Enter) { Pick(); e.Handled = true; } };
        list.DoubleTapped += (_, _) => Pick();
        w.KeyDown += (_, e) => { if (e.Key == Key.Escape) { w.Close(); e.Handled = true; } };
        var closed = new TaskCompletionSource();
        w.Closed += (_, _) => { Current = null; closed.TrySetResult(); };
        w.Opened += (_, _) => Dispatcher.UIThread.Post(() => (list.ContainerFromIndex(0) as Control ?? list).Focus());
        Current = w;
        Opened?.Invoke(w, list);
        if (owner != null) _ = w.ShowDialog(owner); else w.Show();
        await closed.Task;
        return picked;
    }
}
