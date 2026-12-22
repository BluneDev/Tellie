using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using Tellie.Playback;

namespace Tellie.App.Linux;

/// <summary>
/// The picture, drawn as an ordinary image from the decoder's frames rather than by VLC into a window of its own,
/// so menus, the player's controls and the scoreboard can lie over it and it can sit in a corner of the guide.
/// </summary>
public sealed class VideoImage : Control
{
    private readonly PlayerService _engine;
    private WriteableBitmap? _bitmap;
    private double? _shape; // the stream's own, asked for until it is known
    private int _format;
    private int _pending; // 1 while a redraw is queued, so a slow machine drops frames instead of piling them up

    public VideoImage(PlayerService engine)
    {
        _engine = engine;
        // Listens only while on screen: pages make these as they are drawn.
        Action frame = () => { if (Interlocked.Exchange(ref _pending, 1) == 0) Dispatcher.UIThread.Post(Take, DispatcherPriority.Render); };
        Action picture = () => Dispatcher.UIThread.Post(() => { if (!engine.HasPicture) { _bitmap = null; _shape = null; InvalidateVisual(); } });
        Action aspect = () => Dispatcher.UIThread.Post(InvalidateVisual);
        AttachedToVisualTree += (_, _) => { engine.Frames.FrameReady += frame; engine.PictureChanged += picture; engine.AspectChanged += aspect; };
        DetachedFromVisualTree += (_, _) => { engine.Frames.FrameReady -= frame; engine.PictureChanged -= picture; engine.AspectChanged -= aspect; _pending = 0; };
    }

    private unsafe void Take()
    {
        Interlocked.Exchange(ref _pending, 0);
        _engine.CheckPicture();
        if (_format != _engine.Frames.Formats) { _format = _engine.Frames.Formats; _shape = null; }
        _shape ??= _engine.SourceAspect();
        _engine.Frames.Read((pixels, width, height, pitch) =>
        {
            if (_bitmap == null || _bitmap.PixelSize.Width != width || _bitmap.PixelSize.Height != height)
                _bitmap = new WriteableBitmap(new PixelSize(width, height), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Opaque);
            using var to = _bitmap.Lock();
            for (var y = 0; y < height; y++)
                Buffer.MemoryCopy((byte*)pixels + y * pitch, (byte*)to.Address + y * to.RowBytes, to.RowBytes, Math.Min(pitch, to.RowBytes));
        });
        InvalidateVisual();
    }

    /// <summary>Saves the frame on screen as a PNG.</summary>
    public bool Snapshot(string path)
    {
        if (_bitmap == null) return false;
        _bitmap.Save(path);
        return true;
    }

    public override void Render(DrawingContext context)
    {
        var all = new Rect(Bounds.Size);
        context.FillRectangle(Brushes.Black, all);
        if (_bitmap == null || all.Width <= 0 || all.Height <= 0) return;
        var source = new Rect(_bitmap.Size);
        var ratio = PictureShape.Of(_engine.Aspect, _shape, _bitmap.PixelSize.Width, _bitmap.PixelSize.Height, all.Width / all.Height);
        var width = Math.Min(all.Width, all.Height * ratio);
        var height = width / ratio;
        context.DrawImage(_bitmap, source, new Rect((all.Width - width) / 2, (all.Height - height) / 2, width, height));
    }
}
