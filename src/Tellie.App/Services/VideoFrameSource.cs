using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Tellie.App.Infrastructure;
using Tellie.Playback;

namespace Tellie.App.Services;

/// <summary>
/// Turns the player's decoded frames into one WPF bitmap that any number of <see cref="Controls.VideoSurface"/>s show:
/// the Live screen preview and the full screen player are the same picture, so switching never restarts the stream.
/// </summary>
public sealed class VideoFrameSource
{
    public static VideoFrameSource? Current { get; private set; }

    private readonly PlayerService _engine;
    private int _pending;
    private int _sinceAspect;
    private double? _aspect;

    public WriteableBitmap? Bitmap { get; private set; }

    /// <summary>Picture shape to draw, or null to stretch to the box.</summary>
    public double? Aspect => _engine.Aspect switch
    {
        "16:9" => 16.0 / 9,
        "4:3" => 4.0 / 3,
        "stretch" => null,
        _ => _aspect ?? (Bitmap == null ? null : (double)Bitmap.PixelWidth / Bitmap.PixelHeight),
    };

    /// <summary>The bitmap or its shape was replaced (not raised for every frame).</summary>
    public event Action? Changed;

    public VideoFrameSource(PlayerService engine)
    {
        _engine = engine;
        Current = this;
        engine.Frames.FrameReady += OnFrame;
        engine.AspectChanged += () => Ui.Post(() => Changed?.Invoke());
        engine.StateChanged += s => { if (s is PlayerState.Opening or PlayerState.Idle) Ui.Post(Clear); };
    }

    private void Clear()
    {
        if (Bitmap == null) return;
        Bitmap = null; _aspect = null;
        Changed?.Invoke();
    }

    private void OnFrame()
    {
        // Coalesced: if the UI is still busy with the last frame, this one is simply skipped.
        if (Interlocked.Exchange(ref _pending, 1) == 1) return;
        // Background, the timers' own priority: at Render priority a heavy stream queues its next frame before anything
        // lower gets a turn, so the clock, the notices and the minute update never run.
        Application.Current?.Dispatcher.BeginInvoke(DispatcherPriority.Background, Present);
    }

    private void Present()
    {
        Interlocked.Exchange(ref _pending, 0);
        if (_engine.State is PlayerState.Idle) return;
        var replaced = false;
        _engine.Frames.Read((pixels, width, height, stride) =>
        {
            if (Bitmap == null || Bitmap.PixelWidth != width || Bitmap.PixelHeight != height)
            {
                Bitmap = new WriteableBitmap(width, height, 96, 96, PixelFormats.Bgr32, null);
                _aspect = null; _sinceAspect = 0;
                replaced = true;
            }
            Bitmap.WritePixels(new Int32Rect(0, 0, width, height), pixels, stride * height, stride);
        });
        // Track information can arrive a little after the first frame, so keep asking for a while.
        if (_aspect == null && Bitmap != null && _sinceAspect++ % 25 == 0 && _sinceAspect < 400)
        {
            _aspect = _engine.SourceAspect();
            if (_aspect != null) replaced = true;
        }
        if (replaced) Changed?.Invoke();
    }

    /// <summary>Writes the picture on screen to a PNG. False when nothing is showing.</summary>
    public bool Snapshot(string path)
    {
        if (Bitmap == null) return false;
        BitmapSource shot = Bitmap.Clone();
        if (Aspect is double a)
        {
            var sx = a * shot.PixelHeight / shot.PixelWidth;
            if (Math.Abs(sx - 1) > 0.01) shot = new TransformedBitmap(shot, new ScaleTransform(sx, 1));
        }
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(shot));
        using var file = File.Create(path);
        encoder.Save(file);
        return true;
    }
}
