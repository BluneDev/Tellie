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

    /// <param name="kind">Lines that may change places give the same text; null for a line that cannot be moved.</param>
    public static void Attach(Panel list, Func<Control, string?> kind, Action save)
    {
        Control? held = null;
        var carrying = false;
        var hold = new DispatcherTimer { Interval = HoldFor };
        void Drop()
        {
            hold.Stop();
            if (carrying && held != null) { held.Opacity = 1; save(); }
            (held, carrying) = (null, false);
        }
        hold.Tick += (_, _) => { hold.Stop(); if (held != null) { carrying = true; held.Opacity = 0.6; } };
        list.AddHandler(InputElement.PointerPressedEvent, (_, e) =>
        {
            if (!e.GetCurrentPoint(list).Properties.IsLeftButtonPressed) return;
            var y = e.GetPosition(list).Y;
            held = list.Children.FirstOrDefault(c => y >= c.Bounds.Top && y < c.Bounds.Bottom);
            if (held != null && kind(held) != null) hold.Start(); else held = null;
        }, RoutingStrategies.Tunnel);
        list.AddHandler(InputElement.PointerMovedEvent, (_, e) =>
        {
            if (!carrying || held == null) return;
            var y = e.GetPosition(list).Y;
            var over = list.Children.FirstOrDefault(c => y >= c.Bounds.Top && y < c.Bounds.Bottom);
            if (over == null || over == held || kind(over) != kind(held)) return;
            var to = list.Children.IndexOf(over);
            list.Children.Remove(held);
            list.Children.Insert(to, held);
        }, RoutingStrategies.Tunnel);
        list.AddHandler(InputElement.PointerReleasedEvent, (_, e) =>
        {
            var was = carrying;
            Drop();
            if (was) e.Handled = true; // letting go after a carry is not a click
        }, RoutingStrategies.Tunnel);
    }
}
