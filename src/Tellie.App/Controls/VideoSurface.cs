using System.Windows;
using System.Windows.Media;
using Tellie.App.Services;

namespace Tellie.App.Controls;

/// <summary>
/// The place the playing picture shows. The picture itself is drawn by the graphics card in a window underneath
/// (<see cref="VideoStage"/>); this element marks where, and keeps that area clickable.
/// </summary>
public sealed class VideoSurface : FrameworkElement
{
    // All but invisible: a fully clear pixel would let the mouse through to the window behind.
    private static readonly Brush Glass = Frozen(Color.FromArgb(1, 0, 0, 0));
    private Rect _hole = Rect.Empty;

    /// <summary>Which surface wins when more than one is on screen: preview, full screen, then the pop-out.</summary>
    public int Priority { get; set; }
    /// <summary>Fade the picture into the page on the left and at the bottom.</summary>
    public bool Feather { get; set; }
    /// <summary>Rounded corners, in this element's units.</summary>
    public double Corner { get; set; }

    public VideoSurface()
    {
        Loaded += (_, _) => VideoStage.Current?.Add(this);
        Unloaded += (_, _) => VideoStage.Current?.Remove(this);
    }

    /// <summary>The part of this element the picture fills; empty when there is none.</summary>
    internal Rect Hole
    {
        get => _hole;
        set { if (_hole == value) return; _hole = value; InvalidateVisual(); }
    }

    protected override void OnRender(DrawingContext dc)
    {
        if (!_hole.IsEmpty) dc.DrawRectangle(Glass, null, _hole);
    }

    private static Brush Frozen(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }
}
