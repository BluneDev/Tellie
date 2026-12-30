using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Tellie.App.Controls;
using Tellie.App.Infrastructure;
using Tellie.Core.Video;
using Tellie.Playback;

namespace Tellie.App.Services;

/// <summary>
/// The window the video engine draws into, with the graphics card from decoder to screen. It is kept exactly behind
/// whichever <see cref="VideoSurface"/> is showing, and the page backgrounds above it are cut away there, so menus,
/// the guide and text still lie over the picture.
/// </summary>
public sealed class VideoStage
{
    public static VideoStage? Current { get; private set; }
    public bool Showing => _shown;
    /// <summary>Set as the player is opened: its picture then fades in as a page does, once, not again on each channel change.</summary>
    public bool FadeInPlayer { get; set; }

    private readonly PlayerService _engine;
    private readonly HwndSource _video;
    private readonly List<VideoSurface> _surfaces = new();
    private readonly List<FrameworkElement> _backdrops = new();
    private readonly HashSet<Window> _watched = new();
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(200) };
    private (IntPtr Above, int X, int Y, int W, int H) _placed;
    private bool _shown, _queued;
    private long _shownAt, _outputSince;
    /// <summary>How long the picture window is left to paint its black before the hole is opened over it. A window that was just shown has drawn nothing yet, and the programs behind Tellie show through.</summary>
    private const long SettleMs = 150;
    private double? _sourceAspect;
    private string? _appliedAspect = "";
    private readonly Dictionary<FrameworkElement, (Rect Hole, Size Size, bool Feather, double Corner, byte Veil)> _masks = new();
    // Where the preview last stood in the window, and how far a fade-in to a new place has got.
    private (bool Shown, Size Window, Rect Picture) _at;
    private long _revealFrom;
    private bool _revealing;

    public VideoStage(PlayerService engine)
    {
        _engine = engine;
        Current = this;
        _video = new HwndSource(new HwndSourceParameters("Tellie video")
        {
            WindowStyle = unchecked((int)0x80000000) | 0x02000000,   // WS_POPUP | WS_CLIPCHILDREN
            ExtendedWindowStyle = 0x80 | 0x08000000,                  // not in Alt+Tab, never takes the focus
            Width = 16, Height = 9,
        });
        _video.RootVisual = new System.Windows.Controls.Border { Background = Brushes.Black };
        engine.OutputWindow = _video.Handle;
        engine.StateChanged += s => Ui.Post(() =>
        {
            if (s is PlayerState.Opening or PlayerState.Idle) { _sourceAspect = null; _appliedAspect = ""; }
            Update();
        });
        engine.AspectChanged += () => Ui.Post(Update);
        engine.PictureChanged += () => Ui.Post(Update);
        _timer.Tick += (_, _) => { Update(); Measure(); };
        _timer.Start();
    }

    // ---- Surfaces and backgrounds --------------------------------------------------------------------------------

    internal void Add(VideoSurface surface)
    {
        if (!_surfaces.Contains(surface)) _surfaces.Add(surface);
        surface.LayoutUpdated -= OnLayout; surface.LayoutUpdated += OnLayout;
        if (Window.GetWindow(surface) is { } window) Watch(window);
        Queue();
    }

    internal void Remove(VideoSurface surface)
    {
        surface.LayoutUpdated -= OnLayout;
        _surfaces.Remove(surface);
        Queue();
    }

    /// <summary>c:VideoStage.Backdrop="True" on anything opaque that lies under the picture.</summary>
    public static readonly DependencyProperty BackdropProperty =
        DependencyProperty.RegisterAttached("Backdrop", typeof(bool), typeof(VideoStage), new PropertyMetadata(false, OnBackdrop));

    public static void SetBackdrop(DependencyObject d, bool value) => d.SetValue(BackdropProperty, value);
    public static bool GetBackdrop(DependencyObject d) => (bool)d.GetValue(BackdropProperty);

    private static void OnBackdrop(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not FrameworkElement element || e.NewValue is not true) return;
        element.Loaded += (_, _) => { if (Current is { } s && !s._backdrops.Contains(element)) { s._backdrops.Add(element); s.Queue(); } };
        element.Unloaded += (_, _) => { element.OpacityMask = null; Current?._backdrops.Remove(element); Current?._masks.Remove(element); };
    }

    private void OnLayout(object? sender, EventArgs e) => Update();

    private void Queue()
    {
        if (_queued) return;
        _queued = true;
        Application.Current?.Dispatcher.BeginInvoke(() => { _queued = false; Update(); }, DispatcherPriority.Loaded);
    }

    /// <summary>Moving, resizing or coming to the front must take the picture along at once.</summary>
    private void Watch(Window window)
    {
        if (!_watched.Add(window)) return;
        window.LocationChanged += (_, _) => Update();
        window.StateChanged += (_, _) => Queue();
        window.IsVisibleChanged += (_, _) => Queue();
        window.Activated += (_, _) => { _placed = default; Update(); };
        window.Closed += (_, _) =>
        {
            // A closed window does not always unload its contents, so let go of them here.
            foreach (var s in _surfaces.Where(s => Window.GetWindow(s) == window).ToList()) Remove(s);
            foreach (var b in _backdrops.Where(b => Window.GetWindow(b) == window).ToList()) { _backdrops.Remove(b); _masks.Remove(b); }
            _watched.Remove(window); _placed = default; Queue();
        };
        if (PresentationSource.FromVisual(window) is HwndSource source)
            source.AddHook((IntPtr h, int message, IntPtr w, IntPtr l, ref bool handled) =>
            {
                if (message != 0x0047) return IntPtr.Zero;   // WM_WINDOWPOSCHANGED: includes being raised over other programs
                const int flagsAt = 4 * sizeof(int);          // WINDOWPOS: two handles, then x, y, width, height, flags
                if ((Marshal.ReadInt32(l, 2 * IntPtr.Size + flagsAt) & 0x0004) == 0) _placed = default; // order changed: go behind it again
                Queue();
                return IntPtr.Zero;
            });
    }

    // ---- Placing -------------------------------------------------------------------------------------------------

    private void Update()
    {
        var surface = _surfaces
            .Where(s => s.IsVisible && s.ActualWidth >= 1 && s.ActualHeight >= 1 && Window.GetWindow(s) is { IsVisible: true } w && w.WindowState != WindowState.Minimized)
            .OrderByDescending(s => s.Priority).FirstOrDefault();
        // The hole is opened only once there is a picture. Until then the page keeps its own background over the video window.
        // (A stream whose clock never moves counts as having one after a short while with a video output, so it is never hidden for good.)
        var output = _engine.State is PlayerState.Playing or PlayerState.Paused or PlayerState.Buffering && _engine.Player?.VoutCount > 0;
        if (!output) _outputSince = 0; else if (_outputSince == 0) _outputSince = Environment.TickCount64;
        if (output && !_engine.HasPicture) _engine.CheckPicture();
        var playing = output && (_engine.HasPicture || Environment.TickCount64 - _outputSince > 3000);
        if (surface == null || !playing || PresentationSource.FromVisual(surface) == null)
        {
            Hide();
            // No picture yet (a channel change, a stream that failed): the full screen and the pop-out stay black rather than see-through.
            foreach (var s in _surfaces) s.Cover = s == surface && s.Priority >= 1;
            return;
        }

        _sourceAspect ??= _engine.SourceAspect();
        var shape = _engine.Aspect switch { "16:9" => 16.0 / 9, "4:3" => 4.0 / 3, "stretch" => (double?)null, _ => _sourceAspect ?? 16.0 / 9 };
        double width = surface.ActualWidth, height = surface.ActualHeight;
        var hole = new Rect(0, 0, width, height);
        if (shape is double a)
        {
            if (width / height > a) { var fw = height * a; hole = new Rect((width - fw) / 2, 0, fw, height); }
            else { var fh = width / a; hole = new Rect(0, (height - fh) / 2, width, fh); }
        }

        var from = surface.PointToScreen(hole.TopLeft);
        var to = surface.PointToScreen(hole.BottomRight);
        var window = Window.GetWindow(surface)!;
        var above = new WindowInteropHelper(window).Handle;
        var pixels = PixelCover.Around(from.X, from.Y, to.X, to.Y);
        var place = (above, pixels.X, pixels.Y, pixels.Width, pixels.Height);
        if (!_shown || place != _placed)
        {
            if (!_shown) _shownAt = Environment.TickCount64;
            _placed = place; _shown = true;
            // Directly behind the window it belongs to; that also gives it the pop-out's always-on-top.
            if (!window.Topmost) SetWindowPos(_video.Handle, new IntPtr(-2), 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0010);
            SetWindowPos(_video.Handle, above, place.Item2, place.Item3, place.Item4, place.Item5, 0x0010 | 0x0040); // no focus, show
        }

        var aspect = _engine.Aspect == "stretch" ? $"{place.Item4}:{place.Item5}" : _engine.Aspect;
        if (aspect != _appliedAspect) { _appliedAspect = aspect; _engine.SetDrawnAspect(aspect); }

        // Just shown: the page's own background stays over the place until the picture window has painted (not black, not see-through);
        // the timer opens the hole a moment later.
        if (Environment.TickCount64 - _shownAt < SettleMs)
        {
            foreach (var s in _surfaces) { s.Cover = false; s.Hole = Rect.Empty; }
            foreach (var b in _backdrops) { b.OpacityMask = null; }
            _masks.Clear();
            return;
        }
        foreach (var s in _surfaces) s.Cover = false;

        surface.Hole = hole;
        foreach (var other in _surfaces) if (other != surface) other.Hole = Rect.Empty;
        var veil = Veil(surface, window, hole);
        foreach (var backdrop in _backdrops) Cut(backdrop, surface, hole, veil);
    }

    /// <summary>How much of the background still lies over the picture: all of it as the picture arrives somewhere new, then none.</summary>
    private byte Veil(VideoSurface surface, Window window, Rect hole)
    {
        var size = new Size(window.ActualWidth, window.ActualHeight);
        var picture = surface.TransformToVisual(window).TransformBounds(hole);
        // The preview fades in wherever it turns up; the player only as it is opened. The pop-out is left alone.
        var opening = surface.Priority == 1 && FadeInPlayer;
        if (opening) FadeInPlayer = false;
        if (Motion.Enabled && (opening || surface.Priority == 0 &&
            PictureReveal.Needed(!_at.Shown, size != _at.Window, (_at.Picture.X, _at.Picture.Y, _at.Picture.Width, _at.Picture.Height),
                (picture.X, picture.Y, picture.Width, picture.Height))))
        {
            _revealFrom = Environment.TickCount64;
            if (!_revealing) { _revealing = true; CompositionTarget.Rendering += OnReveal; }
        }
        _at = (true, size, picture);
        if (!_revealing) return 0;
        var shown = surface.Priority < 2 ? PictureReveal.Shown(Environment.TickCount64 - _revealFrom, Motion.Standard) : 1;
        if (shown >= 1) { _revealing = false; CompositionTarget.Rendering -= OnReveal; }
        return (byte)Math.Round((1 - shown) * 255);
    }

    private void OnReveal(object? sender, EventArgs e) => Update();

    private void Hide()
    {
        if (_shown) { ShowWindow(_video.Handle, 0); _shown = false; _placed = default; }
        foreach (var s in _surfaces) s.Hole = Rect.Empty;
        foreach (var b in _backdrops) b.OpacityMask = null;
        _masks.Clear();
        _at = default;
        if (_revealing) { _revealing = false; CompositionTarget.Rendering -= OnReveal; }
    }

    /// <summary>Makes a background see-through where the picture is.</summary>
    private void Cut(FrameworkElement backdrop, VideoSurface surface, Rect hole, byte veil)
    {
        var window = Window.GetWindow(surface);
        if (window == null || Window.GetWindow(backdrop) != window || !backdrop.IsVisible || backdrop.ActualWidth < 1)
        {
            // The picture has moved elsewhere (to the pop-out, say): close the hole it left.
            if (_masks.Remove(backdrop)) backdrop.OpacityMask = null;
            return;
        }
        var onWindow = surface.TransformToVisual(window).TransformBounds(hole);
        var here = window.TransformToDescendant(backdrop).TransformBounds(onWindow);
        var size = new Size(backdrop.ActualWidth, backdrop.ActualHeight);
        var corner = surface.Corner * (hole.Width > 0 ? here.Width / hole.Width : 1);
        var key = (here, size, surface.Feather, corner, veil);
        if (_masks.TryGetValue(backdrop, out var old) && old == key && backdrop.OpacityMask != null) return;
        _masks[backdrop] = key;

        backdrop.OpacityMask = Mask(size, here, surface.Feather, corner, veil);
    }

    /// <summary>A background's opacity: solid everywhere but <paramref name="here"/>, where the picture shows through.</summary>
    internal static Brush Mask(Size size, Rect here, bool feather, double corner, byte veil = 0)
    {
        var all = new Rect(size);
        var drawing = new DrawingGroup();
        // Faded edges overlap the solid part by a unit: two smoothed edges that only meet leave a faint line where they join.
        var open = feather && here.Width > 1 && here.Height > 1 ? new Rect(here.X + 1, here.Y, here.Width - 1, here.Height - 1) : here;
        drawing.Children.Add(new GeometryDrawing(Brushes.Black, null,
            new CombinedGeometry(GeometryCombineMode.Exclude, new RectangleGeometry(all), new RectangleGeometry(open, corner, corner))));
        if (feather)
        {
            drawing.Children.Add(new GeometryDrawing(Fade(new Point(0, 0), new Point(1, 0), 0, SoftRamp.Side, 1, 0), null, new RectangleGeometry(here)));
            drawing.Children.Add(new GeometryDrawing(Fade(new Point(0, 0), new Point(0, 1), SoftRamp.Foot, 1, 0, 1), null, new RectangleGeometry(here)));
        }
        // Still coming in: the background lies partly over the picture.
        if (veil > 0) drawing.Children.Add(new GeometryDrawing(new SolidColorBrush(Color.FromArgb(veil, 0, 0, 0)), null, new RectangleGeometry(open, corner, corner)));
        return new DrawingBrush(drawing)
        {
            ViewboxUnits = BrushMappingMode.Absolute, Viewbox = all, ViewportUnits = BrushMappingMode.Absolute, Viewport = all, Stretch = Stretch.None,
        };
    }

    /// <summary>A soft fade (<see cref="SoftRamp"/>): opacity <paramref name="alphaFrom"/> at <paramref name="from"/> to <paramref name="alphaTo"/> at <paramref name="to"/>.</summary>
    internal static LinearGradientBrush Fade(Point start, Point end, double from, double to, double alphaFrom, double alphaTo) =>
        new(new GradientStopCollection(SoftRamp.Stops(from, to, alphaFrom, alphaTo)
            .Select(s => new GradientStop(Color.FromArgb((byte)Math.Round(s.Alpha * 255), 0, 0, 0), s.At))), start, end);

    // ---- Pictures and measuring ----------------------------------------------------------------------------------

    /// <summary>Saves the picture now playing to a PNG. False when nothing is showing.</summary>
    public bool Snapshot(string path) => _engine.State is PlayerState.Playing or PlayerState.Paused && _engine.Snapshot(path);

    private long _since;
    private (int Shown, int Lost) _counted;

    // A line in the log every ten seconds of playback, so stuttering can be told apart from a poor stream.
    private void Measure()
    {
        if (_engine.State != PlayerState.Playing) { _since = 0; return; }
        var now = Environment.TickCount64;
        if (_since != 0 && now - _since < 10_000) return;
        var counts = _engine.PictureCounts();
        if (_since != 0 && counts.Shown >= _counted.Shown)
        {
            var seconds = (now - _since) / 1000.0;
            Serilog.Log.Information("Video: {Shown:0.#} frames a second shown, {Lost} lost", (counts.Shown - _counted.Shown) / seconds, counts.Lost - _counted.Lost);
        }
        _since = now; _counted = counts;
    }

    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags);
    [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr window, int command);
}
