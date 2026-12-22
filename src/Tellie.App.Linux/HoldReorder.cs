using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;

namespace Tellie.App.Linux;

/// <summary>Holding a line of a list picks it up; moving carries it among the lines of its own kind; letting go puts it down.</summary>
public static class HoldReorder
{
    public static readonly TimeSpan HoldFor = TimeSpan.FromMilliseconds(450);
    private static Panel? _busy;

    /// <summary>A line is being carried, so the mouse is not for scrolling.</summary>
    public static bool Active => _busy != null;

    /// <param name="kind">Lines that may change places give the same text; null for a line that cannot be moved.</param>
    /// <param name="atOnce">Dragging a line picks it up straight away, without holding it first.</param>
    public static void Attach(Panel list, Func<Control, string?> kind, Action save, bool atOnce = false)
    {
        Control? held = null;
        var carrying = false;
        Point pressed = default;
        var hold = new DispatcherTimer { Interval = HoldFor };
        void Drop()
        {
            hold.Stop();
            if (carrying && held != null) { held.Opacity = 1; save(); }
            (held, carrying) = (null, false);
            if (_busy == list) _busy = null;
        }
        void Carry() { hold.Stop(); if (held == null) return; carrying = true; _busy = list; held.Opacity = 0.6; }
        hold.Tick += (_, _) => Carry();
        list.DetachedFromVisualTree += (_, _) => Drop();
        list.AddHandler(InputElement.PointerPressedEvent, (_, e) =>
        {
            Drop();
            if (!e.GetCurrentPoint(list).Properties.IsLeftButtonPressed) return;
            pressed = e.GetPosition(list);
            held = list.Children.FirstOrDefault(c => pressed.Y >= c.Bounds.Top && pressed.Y < c.Bounds.Bottom);
            if (held == null || kind(held) == null) { held = null; return; }
            hold.Start();
            if (atOnce) _busy = list; // before a quick drag can be taken for scrolling
        }, RoutingStrategies.Tunnel);
        list.AddHandler(InputElement.PointerMovedEvent, (_, e) =>
        {
            if (held == null) return;
            if (!e.GetCurrentPoint(list).Properties.IsLeftButtonPressed) { Drop(); return; } // let go somewhere else
            var at = e.GetPosition(list);
            if (!carrying)
            {
                if (atOnce && Math.Abs(at.Y - pressed.Y) > 4) Carry();
                else if (!atOnce && (DragScroll.Active || Math.Abs(at.X - pressed.X) > DragScroll.Slack || Math.Abs(at.Y - pressed.Y) > DragScroll.Slack)) Drop(); // scrolling, not holding
                if (!carrying) return;
            }
            // The list keeps the mouse, so it hears of the release wherever that happens, and the line under it is not clicked.
            if (!ReferenceEquals(e.Pointer.Captured, list)) e.Pointer.Capture(list);
            var over = list.Children.FirstOrDefault(c => at.Y >= c.Bounds.Top && at.Y < c.Bounds.Bottom);
            if (over == null || over == held || kind(over) != kind(held!)) return;
            var to = list.Children.IndexOf(over);
            list.Children.Remove(held!);
            list.Children.Insert(to, held!);
        }, RoutingStrategies.Tunnel, handledEventsToo: true);
        list.AddHandler(InputElement.PointerReleasedEvent, (_, e) =>
        {
            var was = carrying;
            Drop();
            if (!was) return;
            e.Pointer.Capture(null);
            e.Handled = true; // letting go after a carry is not a click
        }, RoutingStrategies.Tunnel);
    }
}
