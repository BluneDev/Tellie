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

/// <summary>Path data copied from the original's vector drawables (24x24).</summary>
public static class Icons
{
    public const string PopOut = "F0 M3,4 h18 v16 H3 z M5,6 v12 h14 V6 z M11,11 h7 v6 h-7 z";
    public const string Search = "F1 M10,3 a7,7 0 0 1 5.6,11.2 l5.1,5.1 -1.4,1.4 -5.1,-5.1 A7,7 0 1 1 10,3 z M10,5 a5,5 0 1 0 0,10 a5,5 0 0 0 0,-10 z";
    public const string Live = "F1 M3,4 h18 a1,1 0 0 1 1,1 v11 a1,1 0 0 1 -1,1 H3 a1,1 0 0 1 -1,-1 V5 a1,1 0 0 1 1,-1 z M4,6 v9 h16 V6 z M8,19 h8 v2 H8 z";
    public const string Movies = "F1 M4,3 h16 a1,1 0 0 1 1,1 v16 a1,1 0 0 1 -1,1 H4 a1,1 0 0 1 -1,-1 V4 a1,1 0 0 1 1,-1 z M5,5 v2 h2 V5 z M17,5 v2 h2 V5 z M5,9 v2 h2 V9 z M17,9 v2 h2 V9 z M5,13 v2 h2 v-2 z M17,13 v2 h2 v-2 z M5,17 v2 h2 v-2 z M17,17 v2 h2 v-2 z M9,5 v14 h6 V5 z";
    public const string Series = "F1 M6,2 h14 a1,1 0 0 1 1,1 v10 h-2 V4 H6 z M3,7 h14 a1,1 0 0 1 1,1 v12 a1,1 0 0 1 -1,1 H3 a1,1 0 0 1 -1,-1 V8 a1,1 0 0 1 1,-1 z M4,9 v10 h12 V9 z";
    public const string Recordings = "F1 M12,2 a10,10 0 1 0 0.001,0 z M12,4 a8,8 0 1 1 -0.001,0 z M12,7 a5,5 0 1 0 0.001,0 z";
    public const string Sports = "F0 M12,2 a10,10 0 1 0 0.001,0 z M12.00,8.70 L15.14,10.98 L13.94,14.67 L10.06,14.67 L8.86,10.98 z M17.64,4.23 L18.48,6.80 L16.29,8.39 L14.10,6.80 L14.94,4.23 z M21.13,14.97 L18.94,16.56 L16.76,14.97 L17.59,12.40 L20.29,12.40 z M12.00,21.60 L9.81,20.01 L10.65,17.44 L13.35,17.44 L14.19,20.01 z M2.87,14.97 L3.71,12.40 L6.41,12.40 L7.24,14.97 L5.06,16.56 z M6.36,4.23 L9.06,4.23 L9.90,6.80 L7.71,8.39 L5.52,6.80 z";
    public const string Settings = "F0 M10.5,2 h3 l0.5,2.6 1.8,0.8 2.2,-1.5 2.1,2.1 -1.5,2.2 0.8,1.8 2.6,0.5 v3 l-2.6,0.5 -0.8,1.8 1.5,2.2 -2.1,2.1 -2.2,-1.5 -1.8,0.8 -0.5,2.6 h-3 l-0.5,-2.6 -1.8,-0.8 -2.2,1.5 -2.1,-2.1 1.5,-2.2 -0.8,-1.8 -2.6,-0.5 v-3 l2.6,-0.5 0.8,-1.8 -1.5,-2.2 2.1,-2.1 2.2,1.5 1.8,-0.8 z M12,8.5 a3.5,3.5 0 1 0 0,7 a3.5,3.5 0 1 0 0,-7 z";

    public const string Chevron = "M8.2,5 L10,3.2 18.8,12 10,20.8 8.2,19 15.2,12 z";
    public const string Recent = "F1 M12,3 a9,9 0 1 0 0,18 a9,9 0 1 0 0,-18 z M12,5 a7,7 0 1 1 0,14 a7,7 0 1 1 0,-14 z M11,7 h2 v5 l4,2.4 -1,1.7 -5,-3 z";
    public const string Play = "M8,5 L19,12 L8,19 z";
    public const string Pause = "M7,5 h4 v14 h-4 z M13,5 h4 v14 h-4 z";
    public const string Stop = "M6,6 h12 v12 h-12 z";
    public const string More = "F1 M5,10 a2,2 0 1 0 0.001,0 z M12,10 a2,2 0 1 0 0.001,0 z M19,10 a2,2 0 1 0 0.001,0 z";
    public const string Previous = "M6,6 h2 v12 h-2 z M9.5,12 L18,6 v12 z";
    public const string Next = "M16,6 h2 v12 h-2 z M6,6 L14.5,12 L6,18 z";
    public const string Back10 = "F1 M12,5 V1 L7,6 l5,5 V7 c3.31,0 6,2.69 6,6 s-2.69,6 -6,6 -6,-2.69 -6,-6 H4 c0,4.42 3.58,8 8,8 s8,-3.58 8,-8 -3.58,-8 -8,-8 z";
    public const string Forward = "F1 M12,5 V1 L17,6 l-5,5 V7 c-3.31,0 -6,2.69 -6,6 s2.69,6 6,6 6,-2.69 6,-6 h2 c0,4.42 -3.58,8 -8,8 s-8,-3.58 -8,-8 3.58,-8 8,-8 z";
    public const string Volume = "M3,9 h4 l5,-5 v16 l-5,-5 H3 z M15,8.5 a4.5,4.5 0 0 1 0,7 v-1.8 a2.8,2.8 0 0 0 0,-3.4 z M15,4.5 a8,8 0 0 1 0,15 v-1.8 a6.3,6.3 0 0 0 0,-11.4 z";
    public const string Muted = "M3,9 h4 l5,-5 v16 l-5,-5 H3 z M15,9 l1.2,-1.2 2.3,2.3 2.3,-2.3 1.2,1.2 -2.3,2.3 2.3,2.3 -1.2,1.2 -2.3,-2.3 -2.3,2.3 -1.2,-1.2 2.3,-2.3 z";
    public const string Fullscreen = "M4,4 h6 v2 h-4 v4 h-2 z M14,4 h6 v6 h-2 v-4 h-4 z M4,14 h2 v4 h4 v2 h-6 z M18,14 h2 v6 h-6 v-2 h4 z";
    public const string Camera = "F0 M9,4 h6 l1.5,2 H21 v14 H3 V6 h4.5 z M12,9 a4,4 0 1 0 0.001,0 z";
    public const string Minimise = "M5,11 h14 v1.4 h-14 z";
    public const string Maximise = "F0 M5,5 h14 v14 H5 z M6.4,6.4 v11.2 h11.2 V6.4 z";
    public const string Close = "M6,5 L12,11 18,5 19,6 13,12 19,18 18,19 12,13 6,19 5,18 11,12 5,6 z";
}
