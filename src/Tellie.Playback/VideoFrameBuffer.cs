using System.Runtime.InteropServices;
using LibVLCSharp.Shared;

namespace Tellie.Playback;

/// <summary>
/// Receives decoded frames from LibVLC into memory (BGRX, 32 bit) instead of letting it own a window, so the UI can
/// draw the picture like any other image and put menus, fades and text over it.
/// LibVLC calls in on its own threads. Nothing here waits for the UI thread, so Stop() cannot deadlock.
/// </summary>
public sealed class VideoFrameBuffer : IDisposable
{
    private const int MaxWidth = 1920, MaxHeight = 1080;

    private readonly object _gate = new();
    private IntPtr _back, _front;
    private int _width, _height;
    private bool _hasFrame, _disposed;

    // Kept in fields: LibVLC holds the native pointers for as long as the player lives.
    private readonly MediaPlayer.LibVLCVideoFormatCb _format;
    private readonly MediaPlayer.LibVLCVideoCleanupCb _cleanup;
    private readonly MediaPlayer.LibVLCVideoLockCb _lock;
    private readonly MediaPlayer.LibVLCVideoUnlockCb _unlock;
    private readonly MediaPlayer.LibVLCVideoDisplayCb _display;

    /// <summary>A new frame is ready. Raised on a LibVLC thread.</summary>
    public event Action? FrameReady;

    public VideoFrameBuffer()
    {
        _format = Format;
        _cleanup = Cleanup;
        _lock = Lock;
        _unlock = (_, _, _) => { };
        _display = Display;
    }

    public void Attach(MediaPlayer player)
    {
        player.SetVideoFormatCallbacks(_format, _cleanup);
        player.SetVideoCallbacks(_lock, _unlock, _display);
    }

    private uint Format(ref IntPtr opaque, IntPtr chroma, ref uint width, ref uint height, ref uint pitches, ref uint lines)
    {
        Marshal.Copy(new[] { (byte)'R', (byte)'V', (byte)'3', (byte)'2' }, 0, chroma, 4);
        if (width == 1920 && height == 1088) height = 1080; // coded size of 1080p streams
        var scale = Math.Min(1.0, Math.Min((double)MaxWidth / width, (double)MaxHeight / height));
        width = (uint)Math.Max(2, Math.Round(width * scale));
        height = (uint)Math.Max(2, Math.Round(height * scale));
        pitches = width * 4;
        lines = height;
        lock (_gate)
        {
            Free();
            if (_disposed) return 0;
            _width = (int)width; _height = (int)height;
            var size = _width * 4 * _height;
            _back = Marshal.AllocHGlobal(size);
            _front = Marshal.AllocHGlobal(size);
        }
        return 1;
    }

    private void Cleanup(ref IntPtr opaque)
    {
        lock (_gate) Free();
    }

    private IntPtr Lock(IntPtr opaque, IntPtr planes)
    {
        Marshal.WriteIntPtr(planes, _back);
        return IntPtr.Zero;
    }

    private void Display(IntPtr opaque, IntPtr picture)
    {
        lock (_gate)
        {
            if (_back == IntPtr.Zero) return;
            (_front, _back) = (_back, _front);
            _hasFrame = true;
        }
        FrameReady?.Invoke();
    }

    /// <summary>Hands the newest frame (pointer, width, height, bytes per line) to <paramref name="copy"/>. False when there is none.</summary>
    public bool Read(Action<IntPtr, int, int, int> copy)
    {
        lock (_gate)
        {
            if (!_hasFrame || _front == IntPtr.Zero) return false;
            copy(_front, _width, _height, _width * 4);
            return true;
        }
    }

    private void Free()
    {
        _hasFrame = false;
        if (_back != IntPtr.Zero) Marshal.FreeHGlobal(_back);
        if (_front != IntPtr.Zero) Marshal.FreeHGlobal(_front);
        _back = _front = IntPtr.Zero;
    }

    public void Dispose()
    {
        lock (_gate) { _disposed = true; Free(); }
    }
}
