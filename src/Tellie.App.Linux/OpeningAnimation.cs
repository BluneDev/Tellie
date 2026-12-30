using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using Tellie.App.Infrastructure;
using Tellie.Core.Settings;
using Tellie.Playback;

namespace Tellie.App.Linux;

/// <summary>The animation shown while Tellie opens, drawn as on Windows (<see cref="OpeningScene"/>), then faded. A click ends it.</summary>
public sealed class OpeningAnimation : Control
{
    private readonly OpeningStyle _style;
    private readonly ThemeLogo _theme;
    private readonly Bitmap _logo;
    private readonly Stopwatch _clock = new();
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(16) };
    private readonly Func<IDisposable?>? _play;
    private IDisposable? _sound;
    private double _ms, _held, _gone;
    private bool _frozen, _started;

    public bool Ending { get; private set; }
    public event Action? Finished;

    public OpeningAnimation(OpeningStyle style, Func<IDisposable?>? sound, ThemeId theme = ThemeId.Purple)
    {
        _style = style;
        _theme = ThemeLogo.For(theme);
        _logo = AppLogo.Of(_theme.Name);
        _play = sound;
        _timer.Tick += (_, _) => Frame();
        RenderOptions.SetBitmapInterpolationMode(this, BitmapInterpolationMode.HighQuality);
    }

    /// <summary>The sound chosen in Settings, to be started with the first picture.</summary>
    public static Func<IDisposable?> Chime(PlayerService engine, OpeningSound sound) =>
        () => engine.Chime(AssetLoader.Open(new Uri($"avares://Tellie/Sounds/{sound}.wav")));

    public void Silence() { _sound?.Dispose(); _sound = null; }

    /// <summary>Holds one moment still, for a screenshot.</summary>
    public void Freeze(double ms) { _frozen = true; _timer.Stop(); _ms = ms; InvalidateVisual(); }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        if (_frozen) return;
        _clock.Restart();
        _timer.Start();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        _timer.Stop();
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        e.Handled = true;
        End();
    }

    private void Frame()
    {
        // The first frames of the app can be slow: the animation slows with them, rather than leaping to its end.
        var step = Math.Min(_clock.Elapsed.TotalMilliseconds, 40);
        _clock.Restart();
        if (Ending)
        {
            _gone += step;
            Opacity = Math.Max(0, 1 - _gone / OpeningScene.Fade);
            if (_gone >= OpeningScene.Fade) { _timer.Stop(); Finished?.Invoke(); }
            return;
        }
        if (!_started)
        {
            // With the first picture, not before it: the two begin together.
            _started = true;
            _sound = _play?.Invoke();
        }
        if (_ms < OpeningScene.Length) _ms = Math.Min(OpeningScene.Length, _ms + step);
        else if ((_held += step) >= OpeningScene.Hold) { End(); return; }
        InvalidateVisual();
    }

    /// <summary>Fades away from wherever it has got to.</summary>
    public void End()
    {
        if (Ending) return;
        Ending = true;
        if (_ms < OpeningScene.Length) Silence(); // cut short, so the chime goes too
        _ms = OpeningScene.Length;
        IsHitTestVisible = false;
        InvalidateVisual();
        _clock.Restart();
        _timer.Start();
    }

    public override void Render(DrawingContext context) =>
        OpeningScene.Draw(new Canvas(context, _logo), _style, _ms, Bounds.Width, Bounds.Height, _logo.PixelSize.Width, _theme);

    /// <summary>The shared animations' drawing calls, made with Avalonia.</summary>
    private sealed class Canvas(DrawingContext dc, Bitmap logo) : IOpeningCanvas
    {
        public void Fill(Paint paint, Area area) => dc.DrawRectangle(Brush(paint, Box(area)), null, Box(area));

        public void Disc(Paint paint, Spot at, double radius) =>
            dc.DrawEllipse(Brush(paint, new Rect(at.X - radius, at.Y - radius, radius * 2, radius * 2)), null, Point(at), radius, radius);

        public void Ring(Tint tint, double width, Spot at, double radius) => dc.DrawEllipse(null, new Pen(Solid(tint), width), Point(at), radius, radius);

        public void Shape(Paint paint, IReadOnlyList<Spot> outline)
        {
            var shape = Geometry(outline, true);
            dc.DrawGeometry(Brush(paint, shape.Bounds), null, shape);
        }

        public void Line(Tint tint, double width, IReadOnlyList<Spot> points) =>
            dc.DrawGeometry(null, new Pen(Solid(tint), width, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round), Geometry(points, false));

        public void Logo(Area from, Area to, double opacity)
        {
            var whole = logo.Size;
            using (dc.PushOpacity(opacity))
                dc.DrawImage(logo, new Rect(from.X * whole.Width, from.Y * whole.Height, from.Width * whole.Width, from.Height * whole.Height), Box(to));
        }

        public IDisposable Scale(double x, double y, Spot about) => About(Matrix.CreateScale(x, y), about);
        public IDisposable Turn(double degrees, Spot about) => About(Matrix.CreateRotation(degrees * Math.PI / 180), about);
        public IDisposable Clip(Area area) => dc.PushClip(Box(area));
        public IDisposable ClipDisc(Spot at, double radius) => dc.PushGeometryClip(new EllipseGeometry(new Rect(at.X - radius, at.Y - radius, radius * 2, radius * 2)));
        public IDisposable ClipShape(IReadOnlyList<Spot> outline) => dc.PushGeometryClip(Geometry(outline, true));

        private IDisposable About(Matrix change, Spot about) =>
            dc.PushTransform(Matrix.CreateTranslation(-about.X, -about.Y) * change * Matrix.CreateTranslation(about.X, about.Y));

        private static Point Point(Spot s) => new(s.X, s.Y);
        private static Rect Box(Area a) => new(a.X, a.Y, a.Width, a.Height);
        private static Color Colour(Tint t) => Color.FromArgb(t.A, t.R, t.G, t.B);
        private static SolidColorBrush Solid(Tint t) => new(Colour(t));

        // Gradients are given in places on the screen; Avalonia is told them as fractions of the shape being filled.
        private static IBrush Brush(Paint paint, Rect within)
        {
            RelativePoint In(Spot s) => new((s.X - within.X) / within.Width, (s.Y - within.Y) / within.Height, RelativeUnit.Relative);
            switch (paint)
            {
                case Linear l:
                    var across = new LinearGradientBrush { StartPoint = In(l.From), EndPoint = In(l.To) };
                    foreach (var s in l.Stops) across.GradientStops.Add(new GradientStop(Colour(s.Tint), s.At));
                    return across;
                case Radial r:
                    var round = new RadialGradientBrush
                    {
                        Center = In(r.Centre), GradientOrigin = In(r.Centre),
                        RadiusX = new RelativeScalar(r.Radius / within.Width, RelativeUnit.Relative),
                        RadiusY = new RelativeScalar(r.Radius / within.Height, RelativeUnit.Relative),
                    };
                    foreach (var s in r.Stops) round.GradientStops.Add(new GradientStop(Colour(s.Tint), s.At));
                    return round;
                default: return Solid(((Flat)paint).Tint);
            }
        }

        private static StreamGeometry Geometry(IReadOnlyList<Spot> points, bool closed)
        {
            var shape = new StreamGeometry();
            using (var g = shape.Open())
            {
                g.BeginFigure(Point(points[0]), closed);
                for (var i = 1; i < points.Count; i++) g.LineTo(Point(points[i]));
                g.EndFigure(closed);
            }
            return shape;
        }
    }
}
