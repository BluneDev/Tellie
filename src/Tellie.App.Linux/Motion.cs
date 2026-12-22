using System.Runtime.CompilerServices;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Threading;

namespace Tellie.App.Linux;

/// <summary>Things ease in when they appear and out when they leave, as <c>Controls.Motion</c> does on Windows.</summary>
public static class Motion
{
    /// <summary>Off for tests and screenshots, which look at the screen at once.</summary>
    public static bool Enabled { get; set; } = true;

    /// <summary>Set from Settings > Appearance > Animation Speed.</summary>
    public static int Standard { get; set; } = 560;

    private static readonly ConditionalWeakTable<Control, object> Leaving = new();

    internal static void Prepare(Control c)
    {
        c.Transitions ??= new Transitions { new DoubleTransition { Property = Control.OpacityProperty, Easing = new SineEaseInOut() } };
        foreach (var fade in c.Transitions.OfType<DoubleTransition>()) fade.Duration = TimeSpan.FromMilliseconds(Standard); // the setting may have changed
    }

    /// <summary>Shows an element, faded in from wherever it is. Already showing, it stays.</summary>
    public static void Reveal(Control c)
    {
        var leaving = Leaving.Remove(c);
        c.IsHitTestVisible = true;
        if (c.IsVisible && !leaving) return;
        if (!Enabled) { c.Opacity = 1; c.IsVisible = true; return; }
        Prepare(c);
        if (!c.IsVisible)
        {
            var hold = c.Transitions; c.Transitions = null; c.Opacity = 0; c.Transitions = hold;
            c.IsVisible = true;
            Dispatcher.UIThread.Post(() => c.Opacity = 1, DispatcherPriority.Background);
        }
        else c.Opacity = 1;
    }

    /// <summary>Fades in something that turns up after the screen around it, such as a picture that had to be fetched.</summary>
    public static void Arrive(Control c)
    {
        if (!Enabled) return;
        Prepare(c);
        var hold = c.Transitions; c.Transitions = null; c.Opacity = 0; c.Transitions = hold;
        Dispatcher.UIThread.Post(() => c.Opacity = 1, DispatcherPriority.Background);
    }

    /// <summary>Fades an element away, then takes it off the screen.</summary>
    public static void Hide(Control c)
    {
        if (!c.IsVisible) return;
        if (!Enabled) { c.IsVisible = false; return; }
        Prepare(c);
        var ticket = new object();
        Leaving.AddOrUpdate(c, ticket);
        c.IsHitTestVisible = false;
        c.Opacity = 0;
        DispatcherTimer.RunOnce(() =>
        {
            if (!Leaving.TryGetValue(c, out var now) || now != ticket) return; // shown again meanwhile
            Leaving.Remove(c);
            c.IsVisible = false;
        }, TimeSpan.FromMilliseconds(Standard + 20));
    }
}
