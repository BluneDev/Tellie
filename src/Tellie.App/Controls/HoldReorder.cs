using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace Tellie.App.Controls;

/// <summary>
/// Hold the left button on a line until it lifts, then pull it up or down to put it somewhere else. Pulling straight
/// away, without holding, still scrolls the list.
/// </summary>
public static class HoldReorder
{
    /// <summary>A line is being carried, so nothing else should react to the mouse.</summary>
    public static bool Active { get; private set; }

    public static readonly TimeSpan HoldFor = TimeSpan.FromMilliseconds(400);

    /// <param name="group">Lines that give the same answer may change places; null stays where it is.</param>
    /// <param name="moved">A line was put down somewhere new.</param>
    public static void Attach(Panel list, Func<UIElement, string?> group, Action moved)
    {
        UIElement? held = null;
        var pressed = default(Point);
        var startedAt = -1;
        var hold = new DispatcherTimer { Interval = HoldFor };
        var edge = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(30) };
        ScrollViewer? scroll = null;

        list.PreviewMouseLeftButtonDown += (_, e) =>
        {
            hold.Stop();
            held = LineAt(list, e.OriginalSource as DependencyObject);
            if (held == null || group(held) == null) return;
            pressed = e.GetPosition(list);
            hold.Start();
        };
        list.PreviewMouseMove += (_, e) =>
        {
            if (Active) { Carry(); e.Handled = true; }
            else if (hold.IsEnabled && (e.GetPosition(list) - pressed).Length > DragScroll.Slack) hold.Stop();
        };
        list.PreviewMouseLeftButtonUp += (_, e) =>
        {
            hold.Stop();
            if (!Active) return;
            e.Handled = true; // letting go is not a click
            Drop();
        };
        list.LostMouseCapture += (_, _) => { if (Active && Mouse.Captured != list) Drop(); };
        list.Unloaded += (_, _) => { hold.Stop(); if (Active) Drop(); };

        hold.Tick += (_, _) =>
        {
            hold.Stop();
            if (held == null || DragScroll.Active || Mouse.LeftButton != MouseButtonState.Pressed || !list.Children.Contains(held)) return;
            Active = true;
            startedAt = list.Children.IndexOf(held);
            Mouse.Capture(list); // the button lets go, so it is not clicked
            list.Cursor = Cursors.SizeNS;
            Lift(held, true);
            scroll = Parent<ScrollViewer>(list);
            edge.Start();
        };
        edge.Tick += (_, _) =>
        {
            if (scroll == null) return;
            var y = Mouse.GetPosition(scroll).Y;
            var by = y < 36 ? -12 : y > scroll.ActualHeight - 36 ? 12 : 0;
            if (by == 0) return;
            scroll.ScrollToVerticalOffset(scroll.VerticalOffset + by);
            scroll.UpdateLayout();
            Carry();
        };

        // Moves the held line past each neighbour the pointer has gone more than half way over.
        void Carry()
        {
            if (held == null) return;
            var y = Mouse.GetPosition(list).Y;
            var key = group(held);
            while (true)
            {
                var at = list.Children.IndexOf(held);
                var next = at + 1 < list.Children.Count ? list.Children[at + 1] : null;
                var last = at > 0 ? list.Children[at - 1] : null;
                if (next != null && group(next) == key && y > Middle(next)) Move(at + 1);
                else if (last != null && group(last) == key && y < Middle(last)) Move(at - 1);
                else return;
            }
        }

        void Move(int to)
        {
            list.Children.Remove(held!);
            list.Children.Insert(to, held!);
            list.UpdateLayout();
        }

        void Drop()
        {
            Active = false;
            edge.Stop();
            list.Cursor = null;
            if (Mouse.Captured == list) Mouse.Capture(null);
            if (held == null) return;
            Lift(held, false);
            if (list.Children.IndexOf(held) != startedAt) moved();
        }
    }

    // Where the line is laid out, not where a gliding list happens to be drawing it.
    private static double Middle(UIElement line)
    {
        var slot = LayoutInformation.GetLayoutSlot((FrameworkElement)line);
        return slot.Top + slot.Height / 2;
    }

    private static void Lift(UIElement line, bool up)
    {
        line.Opacity = up ? 0.75 : 1;
        line.RenderTransformOrigin = new Point(0.5, 0.5);
        line.RenderTransform = up ? new ScaleTransform(1.05, 1.05) : Transform.Identity;
    }

    private static UIElement? LineAt(Panel list, DependencyObject? from)
    {
        for (var at = from; at != null; at = at is Visual ? VisualTreeHelper.GetParent(at) : LogicalTreeHelper.GetParent(at))
            if (at is UIElement line && VisualTreeHelper.GetParent(line) == list) return line;
        return null;
    }

    private static T? Parent<T>(DependencyObject from) where T : DependencyObject
    {
        for (var at = VisualTreeHelper.GetParent(from); at != null; at = VisualTreeHelper.GetParent(at))
            if (at is T found) return found;
        return null;
    }
}
