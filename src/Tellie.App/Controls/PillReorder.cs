using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Tellie.Core.Sports;

namespace Tellie.App.Controls;

/// <summary>
/// Lets the buttons of a vertical list be put in another order: drag one to a new place with the mouse, or move the focused one with
/// Ctrl+Up and Ctrl+Down (which a remote control's keys can send too).
/// </summary>
public static class PillReorder
{
    private const string Format = "tellie.league";
    private static readonly Thickness Gap = new(0, 16, 0, 5);

    /// <param name="list">The panel holding the buttons, in the order given.</param>
    /// <param name="items">Each button with the competition it stands for (null for a button that stays where it is, like "All").</param>
    /// <param name="moved">Called with the competition and its new place among the movable ones.</param>
    public static void Attach(StackPanel list, IReadOnlyList<(Button Pill, League? League)> items, Action<League, int> moved)
    {
        var fixedSet = items.Where(i => i.League != null).ToList();
        // In the order they are on screen now: the list may have been rearranged in place.
        List<(Button Pill, League? League)> Movable() => fixedSet.OrderBy(i => list.Children.IndexOf(i.Pill)).ToList();
        var movable = fixedSet;
        if (fixedSet.Count < 2) return;
        list.AllowDrop = true;
        Point? down = null;
        Button? dragging = null;

        // Where a drop at this height would put the dragged button: after every other movable one whose middle is above it.
        int PlaceAt(double y, Button? skip)
        {
            var place = 0;
            foreach (var (pill, _) in movable)
            {
                if (pill == skip) continue;
                var middle = pill.TranslatePoint(new Point(0, pill.ActualHeight / 2), list).Y;
                if (middle < y) place++;
            }
            return place;
        }

        void Clear() { foreach (var (pill, _) in movable) pill.Margin = new Thickness(0, 0, 0, 5); }

        foreach (var (pill, league) in movable)
        {
            var p = pill; var l = league!;
            p.PreviewMouseLeftButtonDown += (_, e) => { down = e.GetPosition(null); dragging = p; };
            p.PreviewMouseMove += (_, e) =>
            {
                if (e.LeftButton != MouseButtonState.Pressed || down == null || dragging != p) return;
                var d = e.GetPosition(null) - down.Value;
                if (Math.Abs(d.Y) < SystemParameters.MinimumVerticalDragDistance && Math.Abs(d.X) < SystemParameters.MinimumHorizontalDragDistance) return;
                down = null;
                p.Opacity = 0.5;
                try { DragDrop.DoDragDrop(p, new DataObject(Format, l.Key), DragDropEffects.Move); }
                finally { p.Opacity = 1; Clear(); dragging = null; }
            };
            p.PreviewMouseLeftButtonUp += (_, _) => { down = null; dragging = null; };
            p.PreviewKeyDown += (_, e) =>
            {
                if (Keyboard.Modifiers != ModifierKeys.Control || e.Key is not (Key.Up or Key.Down)) return;
                e.Handled = true;
                var ordered = Movable();
                var at = ordered.FindIndex(m => m.Pill == p);
                var to = at + (e.Key == Key.Up ? -1 : 1);
                if (to >= 0 && to < ordered.Count) moved(l, to);
            };
        }

        list.DragOver += (_, e) =>
        {
            if (!e.Data.GetDataPresent(Format)) { e.Effects = DragDropEffects.None; return; }
            e.Effects = DragDropEffects.Move;
            e.Handled = true;
            Clear();
            var place = PlaceAt(e.GetPosition(list).Y, dragging);
            var others = Movable().Where(m => m.Pill != dragging).ToList();
            if (place < others.Count) others[place].Pill.Margin = Gap;
        };
        list.DragLeave += (_, _) => Clear();
        list.Drop += (_, e) =>
        {
            Clear();
            if (e.Data.GetData(Format) is not string key) return;
            var league = movable.FirstOrDefault(m => m.League!.Key == key).League;
            if (league == null) return;
            e.Handled = true;
            var place = PlaceAt(e.GetPosition(list).Y, movable.First(m => m.League == league).Pill);
            if (place != Movable().FindIndex(m => m.League == league)) moved(league, place);
        };
    }
}
