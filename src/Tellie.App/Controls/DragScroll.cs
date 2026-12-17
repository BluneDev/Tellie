using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace Tellie.App.Controls;

/// <summary>Hold the left button and pull to move a list, or a row of posters, along.</summary>
public static class DragScroll
{
    private static ScrollViewer? _target;
    private static DependencyObject? _pressed;
    private static Point _down, _from;
    private static double _x, _y;
    private static bool _across;
    public const double Slack = 12; // a click may move this far; Windows' own 4 loses too many clicks

    public static bool Active => _target != null;

    public static void Install(Window window)
    {
        window.PreviewMouseLeftButtonDown += (_, e) =>
        {
            Stop();
            _pressed = e.OriginalSource as DependencyObject;
            _down = e.GetPosition(window);
        };
        window.PreviewMouseMove += (_, e) =>
        {
            if (e.LeftButton != MouseButtonState.Pressed) { Stop(); return; }
            if (HoldReorder.Active) return;
            if (_target == null)
            {
                if (_pressed == null) return;
                var moved = e.GetPosition(window) - _down;
                if (Math.Abs(moved.X) < Slack && Math.Abs(moved.Y) < Slack) return;
                _across = Math.Abs(moved.X) > Math.Abs(moved.Y);
                _target = Find(_pressed, _across);
                _pressed = null;
                if (_target == null) return;
                (_from, _x, _y) = (e.GetPosition(_target), _target.HorizontalOffset, _target.VerticalOffset);
                Mouse.Capture(_target); // the button under the pointer lets go, so it is not clicked
            }
            var by = e.GetPosition(_target) - _from;
            if (_across) _target.ScrollToHorizontalOffset(_x - by.X);
            else _target.ScrollToVerticalOffset(_y - by.Y);
            e.Handled = true;
        };
        window.PreviewMouseLeftButtonUp += (_, e) =>
        {
            _pressed = null;
            if (_target == null) return;
            Stop();
            e.Handled = true;
        };
    }

    /// <summary>Moves what a drag over <paramref name="over"/> would move. For screenshots.</summary>
    public static void Nudge(DependencyObject over, double x, double y)
    {
        if (Find(over, Math.Abs(x) > Math.Abs(y)) is not { } target) return;
        target.ScrollToHorizontalOffset(target.HorizontalOffset - x);
        target.ScrollToVerticalOffset(target.VerticalOffset - y);
    }

    private static void Stop()
    {
        if (_target != null && Mouse.Captured == _target) Mouse.Capture(null);
        _target = null;
    }

    /// <summary>The nearest list that can move that way. Text boxes, sliders and the guide handle their own dragging.</summary>
    private static ScrollViewer? Find(DependencyObject from, bool across)
    {
        for (var at = from; at != null; at = at is Visual ? VisualTreeHelper.GetParent(at) : LogicalTreeHelper.GetParent(at))
        {
            if (at is TextBoxBase or PasswordBox or ScrollBar or Slider or GuideGrid) return null;
            if (at is ScrollViewer { CanContentScroll: false } s && (across ? s.ScrollableWidth : s.ScrollableHeight) > 0) return s;
        }
        return null;
    }
}
