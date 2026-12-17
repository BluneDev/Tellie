using System.Windows;
using System.Windows.Media;
using Tellie.App.Services;

namespace Tellie.App.Controls;

/// <summary>Draws the playing picture, keeping its shape, as an ordinary WPF element.</summary>
public sealed class VideoSurface : FrameworkElement
{
    private VideoFrameSource? _source;

    public VideoSurface()
    {
        RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.Linear);
        Loaded += (_, _) =>
        {
            _source = VideoFrameSource.Current;
            if (_source != null) { _source.Changed -= InvalidateVisual; _source.Changed += InvalidateVisual; }
            InvalidateVisual();
        };
        Unloaded += (_, _) => { if (_source != null) _source.Changed -= InvalidateVisual; };
    }

    protected override void OnRender(DrawingContext dc)
    {
        var bitmap = _source?.Bitmap;
        double w = ActualWidth, h = ActualHeight;
        if (bitmap == null || w < 1 || h < 1) return;
        var rect = new Rect(0, 0, w, h);
        if (_source!.Aspect is double aspect)
        {
            if (w / h > aspect) { var fw = h * aspect; rect = new Rect((w - fw) / 2, 0, fw, h); }
            else { var fh = w / aspect; rect = new Rect(0, (h - fh) / 2, w, fh); }
        }
        dc.DrawImage(bitmap, rect);
    }
}
