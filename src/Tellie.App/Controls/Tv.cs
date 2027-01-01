using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using Path = System.Windows.Shapes.Path;

namespace Tellie.App.Controls;

/// <summary>A screen of the TV-style interface.</summary>
public interface ITvPage
{
    /// <summary>A key the page wants before anything else. False leaves it to normal focus movement.</summary>
    bool HandleKey(Key key, ModifierKeys mods) => false;
    void FocusDefault();
    /// <summary>Escape / Backspace. False when there is nothing left to close.</summary>
    bool HandleBack() => false;
    /// <summary>Closes the category list, if it is open.</summary>
    void CloseCategories() { }
    /// <summary>Developer aid for screenshots: open a part of the screen by name.</summary>
    void Debug(string what) { }
}

/// <summary>Attached properties and small builders shared by the screens. Sizes are the original's dp.</summary>
public static class Tv
{
    public static readonly DependencyProperty RadiusProperty =
        DependencyProperty.RegisterAttached("Radius", typeof(CornerRadius), typeof(Tv), new PropertyMetadata(new CornerRadius(5)));
    public static void SetRadius(DependencyObject o, CornerRadius v) => o.SetValue(RadiusProperty, v);
    public static CornerRadius GetRadius(DependencyObject o) => (CornerRadius)o.GetValue(RadiusProperty);

    /// <summary>A tab or pill that is the current choice but does not have the focus.</summary>
    public static readonly DependencyProperty SelectedProperty =
        DependencyProperty.RegisterAttached("Selected", typeof(bool), typeof(Tv), new PropertyMetadata(false));
    public static void SetSelected(DependencyObject o, bool v) => o.SetValue(SelectedProperty, v);
    public static bool GetSelected(DependencyObject o) => (bool)o.GetValue(SelectedProperty);

    /// <summary>The mouse moves the focus, as the remote does, so there is only ever one highlighted thing.</summary>
    public static readonly DependencyProperty HoverFocusProperty =
        DependencyProperty.RegisterAttached("HoverFocus", typeof(bool), typeof(Tv), new PropertyMetadata(false, OnHoverFocus));
    public static void SetHoverFocus(DependencyObject o, bool v) => o.SetValue(HoverFocusProperty, v);
    public static bool GetHoverFocus(DependencyObject o) => (bool)o.GetValue(HoverFocusProperty);

    private static Point? _lastPointer;

    private static void OnHoverFocus(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not FrameworkElement el) return;
        el.MouseMove -= Hover;
        el.RequestBringIntoView -= StayPut;
        if (e.NewValue is not true) return;
        el.MouseMove += Hover;
        el.RequestBringIntoView += StayPut;
    }

    // What the pointer is on is already in view. Scrolling to it would move it out from under the pointer before it
    // could be clicked.
    private static void StayPut(object sender, RequestBringIntoViewEventArgs e)
    {
        if (ByPointer || Mouse.LeftButton == MouseButtonState.Pressed) e.Handled = true;
    }

    private static void Hover(object sender, MouseEventArgs e)
    {
        var el = (UIElement)sender;
        if (el.IsKeyboardFocused || Keyboard.FocusedElement is TextBoxBase or PasswordBox) return;
        // Only a real movement: content scrolling under a still pointer must not steal the keyboard focus.
        var p = e.GetPosition(Application.Current.MainWindow);
        if (_lastPointer is not { } last) { _lastPointer = p; return; }
        if ((p - last).Length < 2) return;
        _lastPointer = p;
        PointAt(el);
    }

    /// <summary>What the pointer resting on an element does: it takes the focus.</summary>
    public static void PointAt(UIElement el)
    {
        ByPointer = true;
        try { el.Focus(); }
        finally { ByPointer = false; }
    }

    /// <summary>True while the pointer is what is giving the focus, so lists must not scroll to follow it.</summary>
    public static bool ByPointer { get; private set; }

    public static TextBlock Text(string text, double size, FontWeight? weight = null, string? brush = null, double opacity = 1)
    {
        var t = new TextBlock
        {
            Text = text, FontSize = size, FontWeight = weight ?? FontWeights.Normal, Opacity = opacity,
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        if (brush != null) t.SetResourceReference(TextBlock.ForegroundProperty, brush);
        return t;
    }

    public static TextBlock Muted(string text, double size, FontWeight? weight = null) => Text(text, size, weight, "TvMuted");

    public static Button Button(string style, object content, Action onClick, Thickness? margin = null)
    {
        var b = new Button { Content = content };
        if (margin is Thickness m) b.Margin = m;   // otherwise the style's spacing applies
        b.SetResourceReference(FrameworkElement.StyleProperty, style);
        b.Click += (_, _) => onClick();
        return b;
    }

    public static Border Box(string? background, double radius = 0, UIElement? child = null)
    {
        var b = new Border { CornerRadius = new CornerRadius(radius), Child = child };
        if (background != null) b.SetResourceReference(Border.BackgroundProperty, background);
        return b;
    }

    /// <summary>A 24x24 icon from <see cref="Icons"/>, taking the surrounding text colour.</summary>
    public static Path Icon(string data, double size)
    {
        var path = new Path { Data = Geometry.Parse(data), Width = size, Height = size, Stretch = Stretch.Uniform, VerticalAlignment = VerticalAlignment.Center };
        path.SetBinding(Shape.FillProperty, new System.Windows.Data.Binding
        {
            Path = new PropertyPath("(0)", System.Windows.Documents.TextElement.ForegroundProperty),
            RelativeSource = System.Windows.Data.RelativeSource.Self,
        });
        return path;
    }

    /// <summary>The original's on/off switch: a pill with a white knob, amber when on.</summary>
    public static Border Switch(bool on)
    {
        var knob = new System.Windows.Shapes.Ellipse { Width = 18, Height = 18, Fill = Brushes.White, HorizontalAlignment = on ? HorizontalAlignment.Right : HorizontalAlignment.Left, Margin = new Thickness(3, 0, 3, 0) };
        var track = new Border { Width = 44, Height = 24, CornerRadius = new CornerRadius(12), Child = knob, VerticalAlignment = VerticalAlignment.Center };
        if (on) track.SetResourceReference(Border.BackgroundProperty, "TvAccent");
        else track.Background = new SolidColorBrush(Color.FromArgb(0x80, 0x90, 0x96, 0xAA));   // still visible on a focused (white) row
        return track;
    }

    /// <summary>Turns the mouse wheel over an element, as Windows would.</summary>
    public static void TurnWheel(UIElement over, int delta)
    {
        var first = new MouseWheelEventArgs(Mouse.PrimaryDevice, Environment.TickCount, delta) { RoutedEvent = UIElement.PreviewMouseWheelEvent };
        over.RaiseEvent(first);
        if (!first.Handled) over.RaiseEvent(new MouseWheelEventArgs(Mouse.PrimaryDevice, Environment.TickCount, delta) { RoutedEvent = UIElement.MouseWheelEvent });
    }

    /// <summary>
    /// A sideways row moves with the wheel only while Shift is held; otherwise the page it sits in scrolls. Left alone,
    /// the row would swallow the wheel although it cannot scroll up or down.
    /// </summary>
    public static void SidewaysWheel(ScrollViewer row) => row.PreviewMouseWheel += (_, e) =>
    {
        e.Handled = true;
        if (Keyboard.Modifiers == ModifierKeys.Shift) row.ScrollToHorizontalOffset(row.HorizontalOffset - e.Delta);
        else (row.Parent as UIElement)?.RaiseEvent(new MouseWheelEventArgs(e.MouseDevice, e.Timestamp, e.Delta) { RoutedEvent = UIElement.MouseWheelEvent });
    };

    public static StackPanel Row(params UIElement[] children)
    {
        var p = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var c in children) p.Children.Add(c);
        return p;
    }

    public static StackPanel Column(params UIElement[] children)
    {
        var p = new StackPanel();
        foreach (var c in children) p.Children.Add(c);
        return p;
    }

    public static T With<T>(this T element, Thickness? margin = null, double? width = null, double? height = null,
        VerticalAlignment? v = null, HorizontalAlignment? h = null) where T : FrameworkElement
    {
        if (margin is Thickness m) element.Margin = m;
        if (width is double w) element.Width = w;
        if (height is double ht) element.Height = ht;
        if (v is VerticalAlignment va) element.VerticalAlignment = va;
        if (h is HorizontalAlignment ha) element.HorizontalAlignment = ha;
        return element;
    }

    /// <summary>Focuses once layout has happened.</summary>
    public static void FocusLater(FrameworkElement? element)
    {
        element?.Dispatcher.BeginInvoke(() => element.Focus(), System.Windows.Threading.DispatcherPriority.Input);
    }

    public static T? Descendant<T>(DependencyObject? root, Func<T, bool>? match = null) where T : DependencyObject
    {
        if (root == null) return null;
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T t && (match == null || match(t))) return t;
            if (Descendant(child, match) is T found) return found;
        }
        return null;
    }
}

