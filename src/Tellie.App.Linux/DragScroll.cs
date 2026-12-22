using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;

namespace Tellie.App.Linux;

/// <summary>Hold the left button and pull to move a list, or a row of posters, along.</summary>
public static class DragScroll
{
    public const double Slack = 12; // a click may move this far

    public static bool Active { get; private set; }

    public static void Install(Window window)
    {
        ScrollViewer? target = null;
        Visual? pressed = null;
        Point down = default, from = default;
        Vector offset = default;
        var across = false;

        void Stop() { (target, pressed, Active) = (null, null, false); }

        window.AddHandler(InputElement.PointerPressedEvent, (_, e) =>
        {
            Stop();
            // Fingers and pens already scroll lists by themselves.
            if (e.Pointer.Type != PointerType.Mouse || !e.GetCurrentPoint(window).Properties.IsLeftButtonPressed) return;
            pressed = e.Source as Visual;
            down = e.GetPosition(window);
        }, RoutingStrategies.Tunnel, handledEventsToo: true);

        window.AddHandler(InputElement.PointerMovedEvent, (_, e) =>
        {
            if (!e.GetCurrentPoint(window).Properties.IsLeftButtonPressed) { Stop(); return; }
            if (HoldReorder.Active) return;
            if (target == null)
            {
                if (pressed == null) return;
                var moved = e.GetPosition(window) - down;
                if (Math.Abs(moved.X) < Slack && Math.Abs(moved.Y) < Slack) return;
                across = Math.Abs(moved.X) > Math.Abs(moved.Y);
                target = Find(pressed, across);
                pressed = null;
                if (target == null) return;
                (from, offset, Active) = (e.GetPosition(target), target.Offset, true);
                e.Pointer.Capture(target); // the button under the pointer lets go, so it is not clicked
            }
            var by = e.GetPosition(target) - from;
            target.Offset = across ? offset.WithX(offset.X - by.X) : offset.WithY(offset.Y - by.Y);
            e.Handled = true;
        }, RoutingStrategies.Tunnel, handledEventsToo: true);

        window.AddHandler(InputElement.PointerReleasedEvent, (_, e) =>
        {
            if (target == null) { pressed = null; return; }
            Stop();
            e.Pointer.Capture(null);
            e.Handled = true;
        }, RoutingStrategies.Tunnel, handledEventsToo: true);
    }

    /// <summary>The nearest list that can move that way. Text boxes, sliders and the guide handle their own dragging.</summary>
    private static ScrollViewer? Find(Visual from, bool across)
    {
        foreach (var at in from.GetSelfAndVisualAncestors())
        {
            if (at is TextBox or ScrollBar or Slider or GuideControl) return null;
            if (at is ScrollViewer s && (across ? s.Extent.Width - s.Viewport.Width : s.Extent.Height - s.Viewport.Height) > 0.5) return s;
        }
        return null;
    }
}
