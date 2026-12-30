using System.Diagnostics;
using System.Globalization;
using System.Media;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using Tellie.Core.Settings;

namespace Tellie.App.Infrastructure;

/// <summary>
/// The animation shown while Tellie opens (Settings › Appearance › Opening Animation), as on Android: every style begins on an
/// empty screen and ends, by <see cref="Length"/>, on the same still icon with the name beside it, then fades. A click ends it.
/// </summary>
public sealed class OpeningAnimation : FrameworkElement
{
    public const int Length = OpeningScene.Length;

    private readonly OpeningStyle _style;
    private readonly ThemeLogo _theme;
    private readonly BitmapImage _logo;
    private readonly Stopwatch _clock = new();
    private double _ms, _held;
    private bool _running, _frozen, _started;
    private readonly SoundPlayer? _sound;

    private readonly Dictionary<Area, ImageSource> _pieces = new();

    public bool Ending { get; private set; }
    public event Action? Finished;

    public OpeningAnimation(OpeningStyle style, OpeningSound? sound, ThemeId theme = ThemeId.Purple)
    {
        _style = style;
        _theme = ThemeLogo.For(theme);
        _logo = new BitmapImage(new Uri($"pack://application:,,,/Resources/logos/{_theme.Name}.png"));
        if (sound is { } tune && Environment.GetEnvironmentVariable("TELLIE_SILENT") != "1") _sound = Load(tune);
        RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.HighQuality);
        Loaded += (_, _) => Run();
        Unloaded += (_, _) => Stop();
        MouseLeftButtonDown += (_, e) => { e.Handled = true; End(); };
    }

    /// <summary>The sound, or null if it cannot be read: the app must never be kept waiting over a sound.</summary>
    private static SoundPlayer? Load(OpeningSound sound)
    {
        try
        {
            var player = new SoundPlayer(Application.GetResourceStream(new Uri($"pack://application:,,,/Resources/Sounds/{sound}.wav")).Stream);
            player.Load();
            return player;
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or TimeoutException) { return null; }
    }

    public void Silence() => _sound?.Stop();

    /// <summary>Developer aid: every frame of a style, 25 a second with the hold at the end, for the pictures on GitHub.</summary>
    public static void Frames(OpeningStyle style, string folder)
    {
        var element = new OpeningAnimation(style, null);
        element.Measure(new Size(800, 450));
        element.Arrange(new Rect(0, 0, 800, 450));
        Directory.CreateDirectory(folder);
        for (var i = 0; i < 68; i++)
        {
            element._ms = Math.Min(Length, i * 40.0);
            element.InvalidateVisual();
            element.UpdateLayout();
            var picture = new RenderTargetBitmap(800, 450, 96, 96, PixelFormats.Pbgra32);
            picture.Render(element);
            var png = new PngBitmapEncoder();
            png.Frames.Add(BitmapFrame.Create(picture));
            using var file = File.Create(Path.Combine(folder, $"{i:00}.png"));
            png.Save(file);
        }
    }

    /// <summary>Holds one moment still, for a screenshot.</summary>
    public void Freeze(double ms) { _frozen = true; Stop(); _ms = ms; InvalidateVisual(); }

    private void Run()
    {
        if (_running || _frozen || Ending) return;
        _running = true;
        _clock.Restart();
        CompositionTarget.Rendering += Frame;
    }

    private void Stop()
    {
        if (!_running) return;
        _running = false;
        CompositionTarget.Rendering -= Frame;
    }

    private void Frame(object? sender, EventArgs e)
    {
        // The first frames of the app can be slow: the animation slows with them, rather than leaping to its end.
        var step = Math.Min(_clock.Elapsed.TotalMilliseconds, 40);
        _clock.Restart();
        if (!IsVisible || ActualWidth <= 0) return;
        if (!_started)
        {
            // With the first picture, not before it: the two begin together.
            _started = true;
            try { _sound?.Play(); } catch (InvalidOperationException) { }
        }
        if (_ms < Length) _ms = Math.Min(Length, _ms + step);
        else if ((_held += step) >= OpeningScene.Hold) { End(); return; }
        InvalidateVisual();
    }

    /// <summary>Fades away from wherever it has got to.</summary>
    public void End()
    {
        if (Ending) return;
        Ending = true;
        Stop();
        if (_ms < Length) Silence(); // cut short, so the chime goes too
        _ms = Length;
        InvalidateVisual();
        IsHitTestVisible = false;
        var fade = new DoubleAnimation(0, TimeSpan.FromMilliseconds(OpeningScene.Fade));
        fade.Completed += (_, _) => Finished?.Invoke();
        BeginAnimation(OpacityProperty, fade);
    }

    protected override void OnRender(DrawingContext dc) =>
        OpeningScene.Draw(new Canvas(dc, this), _style, _ms, ActualWidth, ActualHeight, _logo.PixelWidth, _theme);

    /// <summary>The shared animations' drawing calls, made with WPF.</summary>
    private sealed class Canvas(DrawingContext dc, OpeningAnimation owner) : IOpeningCanvas
    {
        public void Fill(Paint paint, Area area) => dc.DrawRectangle(Brush(paint), null, Box(area));
        public void Disc(Paint paint, Spot at, double radius) => dc.DrawEllipse(Brush(paint), null, Point(at), radius, radius);
        public void Ring(Tint tint, double width, Spot at, double radius) => dc.DrawEllipse(null, new Pen(Solid(tint), width), Point(at), radius, radius);
        public void Shape(Paint paint, IReadOnlyList<Spot> outline) => dc.DrawGeometry(Brush(paint), null, Geometry(outline, true));

        public void Line(Tint tint, double width, IReadOnlyList<Spot> points) => dc.DrawGeometry(null,
            new Pen(Solid(tint), width) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round }, Geometry(points, false));

        public void Logo(Area from, Area to, double opacity)
        {
            dc.PushOpacity(opacity);
            dc.DrawImage(Part(from), Box(to));
            dc.Pop();
        }

        private ImageSource Part(Area from)
        {
            var logo = owner._logo;
            if (from.Width >= 1) return logo;
            if (owner._pieces.TryGetValue(from, out var made)) return made;
            var piece = new CroppedBitmap(logo, new Int32Rect((int)(from.X * logo.PixelWidth), (int)(from.Y * logo.PixelHeight),
                (int)(from.Width * logo.PixelWidth), (int)(from.Height * logo.PixelHeight)));
            piece.Freeze();
            return owner._pieces[from] = piece;
        }

        public IDisposable Scale(double x, double y, Spot about) { dc.PushTransform(new ScaleTransform(x, y, about.X, about.Y)); return new Popped(dc); }
        public IDisposable Turn(double degrees, Spot about) { dc.PushTransform(new RotateTransform(degrees, about.X, about.Y)); return new Popped(dc); }
        public IDisposable Clip(Area area) { dc.PushClip(new RectangleGeometry(Box(area))); return new Popped(dc); }
        public IDisposable ClipDisc(Spot at, double radius) { dc.PushClip(new EllipseGeometry(Point(at), radius, radius)); return new Popped(dc); }
        public IDisposable ClipShape(IReadOnlyList<Spot> outline) { dc.PushClip(Geometry(outline, true)); return new Popped(dc); }

        private sealed class Popped(DrawingContext dc) : IDisposable { public void Dispose() => dc.Pop(); }

        private static Point Point(Spot s) => new(s.X, s.Y);
        private static Rect Box(Area a) => new(a.X, a.Y, a.Width, a.Height);
        private static Color Colour(Tint t) => Color.FromArgb(t.A, t.R, t.G, t.B);
        private static SolidColorBrush Solid(Tint t) => new(Colour(t));

        private static Brush Brush(Paint paint)
        {
            switch (paint)
            {
                case Linear l:
                    var across = new LinearGradientBrush { MappingMode = BrushMappingMode.Absolute, StartPoint = Point(l.From), EndPoint = Point(l.To) };
                    foreach (var s in l.Stops) across.GradientStops.Add(new GradientStop(Colour(s.Tint), s.At));
                    return across;
                case Radial r:
                    var round = new RadialGradientBrush { MappingMode = BrushMappingMode.Absolute, Center = Point(r.Centre), GradientOrigin = Point(r.Centre), RadiusX = r.Radius, RadiusY = r.Radius };
                    foreach (var s in r.Stops) round.GradientStops.Add(new GradientStop(Colour(s.Tint), s.At));
                    return round;
                default: return Solid(((Flat)paint).Tint);
            }
        }

        private static Geometry Geometry(IReadOnlyList<Spot> points, bool closed)
        {
            var shape = new StreamGeometry();
            using (var g = shape.Open())
            {
                g.BeginFigure(Point(points[0]), closed, closed);
                for (var i = 1; i < points.Count; i++) g.LineTo(Point(points[i]), true, true);
            }
            return shape;
        }
    }
}
