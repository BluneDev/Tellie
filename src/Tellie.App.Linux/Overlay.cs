using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Input;
using Avalonia.LogicalTree;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace Tellie.App.Linux;

/// <summary>
/// The layer menus and questions are drawn on, inside the main window: nothing opens a window of its own.
/// Each layer dims what is under it, takes the keys, and gives the focus back when it goes. Sized like the Windows
/// menus, on a canvas of at least 960x540 scaled to the window.
/// </summary>
public static class Overlay
{
    public sealed class Layer
    {
        internal Grid Root = null!;
        internal IInputElement? ReturnFocus;
        /// <summary>Raised once, however the layer is closed.</summary>
        public event Action? Closed;
        internal void RaiseClosed() { var c = Closed; Closed = null; c?.Invoke(); }
        public Control Content { get; internal set; } = null!;
        public void Close() => Overlay.Close(this);
    }

    private static Window? Main => (Application.Current?.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)?.MainWindow;

    /// <summary>The window to draw in: the main one, or the one given (tests make their own).</summary>
    public static Panel? Host => (Main as MainWindow)?.OverlayHost ?? _attached;
    private static Panel? _attached;
    public static void Attach(Panel host) => _attached = host;

    private static readonly List<Layer> Layers = new();
    public static bool IsOpen => Layers.Count > 0;
    public static Layer? Top => Layers.Count > 0 ? Layers[^1] : null;

    /// <summary>Shows content over a dimmed window. <paramref name="keys"/> sees each key first; Escape closes what it leaves.</summary>
    public static Layer? Show(Control content, Func<Key, bool>? keys = null, bool closeOnOutsideClick = true)
    {
        var host = Host;
        if (host == null) return null;
        var layer = new Layer { Content = content, ReturnFocus = TopLevel.GetTopLevel(host)?.FocusManager?.GetFocusedElement() };
        var dim = new Border { Background = new SolidColorBrush(Color.FromArgb(0x99, 0, 0, 0)) };
        if (closeOnOutsideClick) dim.PointerPressed += (_, e) => { Close(layer); e.Handled = true; };

        content.HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Center;
        content.VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center;
        var scale = new ScaleTransform();
        var canvas = new LayoutTransformControl { LayoutTransform = scale, Child = content };
        var root = layer.Root = new Grid { Children = { dim, canvas } };
        root.SizeChanged += (_, e) => scale.ScaleX = scale.ScaleY = Math.Max(1, Math.Min(e.NewSize.Width / 960, e.NewSize.Height / 540));
        root.KeyDown += (_, e) =>
        {
            if (keys?.Invoke(e.Key) == true) { e.Handled = true; return; }
            if (e.Key is Key.Escape or Key.BrowserBack || (e.Key == Key.Back && e.Source is not TextBox)) { Close(layer); e.Handled = true; }
            else if (e.Key is Key.Tab) { Step(content, e.KeyModifiers.HasFlag(KeyModifiers.Shift) ? -1 : 1); e.Handled = true; }
            else if (e.Source is not TextBox && e.Key is Key.Up or Key.Left) { Step(content, -1); e.Handled = true; }
            else if (e.Source is not TextBox && e.Key is Key.Down or Key.Right) { Step(content, 1); e.Handled = true; }
            else if (e.Source is TextBox && e.Key is Key.Up or Key.Down) { Step(content, e.Key == Key.Up ? -1 : 1); e.Handled = true; }
            else if (e.Key is not Key.Enter and not Key.Space && e.Source is not TextBox) e.Handled = true; // nothing behind reacts
        };
        Layers.Add(layer);
        host.Children.Add(root);
        host.IsVisible = true;
        return layer;
    }

    /// <summary>Moves the focus round the layer's own controls only.</summary>
    private static void Step(Control content, int by)
    {
        var all = content.GetVisualDescendants().OfType<Control>().Where(c => c is Button or TextBox && c.Focusable && c.IsEffectivelyVisible && c.FindAncestorOfType<TextBox>() == null).ToList();
        if (all.Count == 0) return;
        var at = all.FindIndex(c => c.IsFocused);
        all[at < 0 ? 0 : (at + by + all.Count) % all.Count].Focus(NavigationMethod.Directional);
    }

    public static void Close(Layer layer)
    {
        if (!Layers.Remove(layer)) return;
        var host = layer.Root.Parent as Panel;
        host?.Children.Remove(layer.Root);
        if (host != null && host.Children.Count == 0) host.IsVisible = false;
        if (layer.ReturnFocus is Control c && c.IsEffectivelyVisible) c.Focus(NavigationMethod.Directional);
        layer.RaiseClosed();
    }

    public static void CloseAll() { while (Layers.Count > 0) Close(Layers[^1]); }

    /// <summary>Focuses once layout has happened.</summary>
    public static void FocusLater(Control? c) => Dispatcher.UIThread.Post(() => c?.Focus(NavigationMethod.Directional), DispatcherPriority.Background);
}
