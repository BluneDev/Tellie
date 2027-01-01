using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Path = Avalonia.Controls.Shapes.Path;

namespace Tellie.App.Linux;

/// <summary>A screen of the TV-style interface.</summary>
public interface ITvPage
{
    /// <summary>A key the page wants before anything else. False leaves it to normal focus movement.</summary>
    bool HandleKey(Key key, KeyModifiers mods) => false;
    void FocusDefault();
    /// <summary>Escape / Backspace. False when there is nothing left to close.</summary>
    bool HandleBack() => false;
    /// <summary>Closes the category list, if it is open.</summary>
    void CloseCategories() { }
}

/// <summary>Small builders shared by the screens, as <c>Controls.Tv</c> on Windows. Sizes are the original's dp.</summary>
public static class Tv
{
    public static TextBlock Text(string text, double size, FontWeight? weight = null, string? brush = null, double opacity = 1)
    {
        var t = new TextBlock { Text = text, FontSize = size, FontWeight = weight ?? FontWeight.Normal, Opacity = opacity, TextTrimming = TextTrimming.CharacterEllipsis };
        if (brush != null) t.Brush(TextBlock.ForegroundProperty, brush);
        return t;
    }

    public static TextBlock Muted(string text, double size, FontWeight? weight = null) => Text(text, size, weight, "TvMuted");

    /// <summary>Follows a theme brush, so a change of theme shows at once.</summary>
    public static T Brush<T>(this T control, AvaloniaProperty property, string key) where T : Control
    {
        control.Bind(property, control.GetResourceObservable(key));
        return control;
    }

    /// <param name="style">tab, pill, btn, row, item, group, tile, resume or frame: the Windows styles TvTab, TvPill and so on.</param>
    public static Button Button(string style, object content, Action onClick, Thickness? margin = null)
    {
        var b = new Button { Content = content };
        b.Classes.Add("tv");
        b.Classes.Add(style);
        if (margin is Thickness m) b.Margin = m;
        b.Click += (_, _) => onClick();
        // The mouse moves the focus, as the remote does, so there is only ever one highlighted thing. Menus do not: they change on a click.
        if (style is "base" or "btn" or "row" or "item" or "tile" or "resume" or "frame" or "panel") HoverFocus(b);
        return b;
    }

    public static void HoverFocus(Control c)
    {
        Point? last = null;
        c.PointerMoved += (_, e) =>
        {
            if (c.IsFocused || TopLevel.GetTopLevel(c) is not { } top || top.FocusManager?.GetFocusedElement() is TextBox) return;
            // Only a real movement: content scrolling under a still pointer must not steal the keyboard focus.
            var p = e.GetPosition(top);
            if (last is { } was && Math.Abs(p.X - was.X) + Math.Abs(p.Y - was.Y) >= 2) c.Focus();
            last = p;
        };
    }

    public static Border Box(string? background, double radius = 0, Control? child = null)
    {
        var b = new Border { CornerRadius = new CornerRadius(radius), Child = child };
        if (background != null) b.Brush(Border.BackgroundProperty, background);
        return b;
    }

    /// <summary>A 24x24 icon, taking the colour of the text around it.</summary>
    public static Path Icon(string data, double size)
    {
        var path = new Path { Data = Geometry.Parse(data), Width = size, Height = size, Stretch = Stretch.Uniform, VerticalAlignment = VerticalAlignment.Center };
        path.Bind(Shape.FillProperty, path.GetObservable(Avalonia.Controls.Documents.TextElement.ForegroundProperty));
        // A flat glyph (the three dots) takes only the height it needs, so it sits in the middle rather than at the top.
        if (path.Data.Bounds is { Height: > 0 } shape && shape.Width > shape.Height * 1.5) path.Height = double.NaN;
        return path;
    }

    public static StackPanel Row(params Control[] children)
    {
        var p = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var c in children) p.Children.Add(c);
        return p;
    }

    public static StackPanel Column(params Control[] children)
    {
        var p = new StackPanel();
        foreach (var c in children) p.Children.Add(c);
        return p;
    }

    public static T With<T>(this T element, Thickness? margin = null, double? width = null, double? height = null,
        VerticalAlignment? v = null, HorizontalAlignment? h = null) where T : Control
    {
        if (margin is Thickness m) element.Margin = m;
        if (width is double w) element.Width = w;
        if (height is double ht) element.Height = ht;
        if (v is VerticalAlignment va) element.VerticalAlignment = va;
        if (h is HorizontalAlignment ha) element.HorizontalAlignment = ha;
        return element;
    }

    /// <summary>Focuses once layout has happened.</summary>
    public static void FocusLater(Control? element) => Dispatcher.UIThread.Post(() => element?.Focus(NavigationMethod.Directional), DispatcherPriority.Background);

    /// <summary>The arrows, as WPF moves them: the nearest thing that way, preferring what is level with where we are.</summary>
    public static bool Move(Control root, Key key)
    {
        if (key is not (Key.Left or Key.Right or Key.Up or Key.Down)) return false;
        if (TopLevel.GetTopLevel(root)?.FocusManager?.GetFocusedElement() is not Control from || !root.IsVisualAncestorOf(from)) return false;
        Rect Place(Control c) => c.TransformToVisual(root) is { } m ? new Rect(c.Bounds.Size).TransformToAABB(m) : default;
        var a = Place(from);
        var sideways = key is Key.Left or Key.Right;
        var sign = key is Key.Right or Key.Down ? 1 : -1;
        Control? best = null;
        var bestScore = double.MaxValue;
        foreach (var c in root.GetVisualDescendants().OfType<Control>())
        {
            if (c == from || c is not (Avalonia.Controls.Button or TextBox) || !c.Focusable || !c.IsEffectivelyVisible || !c.IsEffectivelyEnabled) continue;
            var b = Place(c);
            var step = sideways ? (b.Center.X - a.Center.X) * sign : (b.Center.Y - a.Center.Y) * sign;
            if (step <= 1) continue;
            var along = Math.Max(0, sideways ? (sign > 0 ? b.Left - a.Right : a.Left - b.Right) : (sign > 0 ? b.Top - a.Bottom : a.Top - b.Bottom));
            var apart = Math.Max(0, sideways ? Math.Max(b.Top - a.Bottom, a.Top - b.Bottom) : Math.Max(b.Left - a.Right, a.Left - b.Right));
            var off = Math.Abs(sideways ? b.Center.Y - a.Center.Y : b.Center.X - a.Center.X);
            // Left and right stay on their own line if they can.
            var score = along + apart * 3 + off * 0.1 + (sideways && apart > 0 ? 100_000 : 0);
            if (score < bestScore) (best, bestScore) = (c, score);
        }
        if (best == null) return false;
        best.Focus(NavigationMethod.Directional);
        best.BringIntoView();
        return true;
    }

    /// <summary>The on/off switch of a settings row.</summary>
    public static Border Switch(bool on)
    {
        var knob = new Avalonia.Controls.Shapes.Ellipse { Width = 18, Height = 18, Fill = Brushes.White, HorizontalAlignment = on ? HorizontalAlignment.Right : HorizontalAlignment.Left, Margin = new Thickness(3, 0) };
        var track = new Border { Width = 44, Height = 24, CornerRadius = new CornerRadius(12), Child = knob, VerticalAlignment = VerticalAlignment.Center };
        if (on) track.Brush(Border.BackgroundProperty, "TvAccent");
        else track.Background = new SolidColorBrush(Color.FromArgb(0x80, 0x90, 0x96, 0xAA)); // still visible on a focused (white) row
        return track;
    }

    public static bool HasFocusWithin(Control root) => TopLevel.GetTopLevel(root)?.FocusManager?.GetFocusedElement() is Visual f && (ReferenceEquals(f, root) || root.IsVisualAncestorOf(f));
}
