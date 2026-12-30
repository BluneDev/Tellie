using Tellie.Core.Settings;

namespace Tellie.App.Infrastructure;

public readonly record struct Tint(byte A, byte R, byte G, byte B);
public readonly record struct Spot(double X, double Y);
public readonly record struct Area(double X, double Y, double Width, double Height);
public readonly record struct Stop(Tint Tint, double At);
public abstract record Paint;
public sealed record Flat(Tint Tint) : Paint;
public sealed record Linear(Spot From, Spot To, Stop[] Stops) : Paint;
public sealed record Radial(Spot Centre, double Radius, Stop[] Stops) : Paint;

/// <summary>What an opening animation needs to be able to draw. Windows and Linux each draw with their own toolkit.</summary>
public interface IOpeningCanvas
{
    void Fill(Paint paint, Area area);
    void Disc(Paint paint, Spot at, double radius);
    void Ring(Tint tint, double width, Spot at, double radius);
    /// <summary>A closed shape, filled.</summary>
    void Shape(Paint paint, IReadOnlyList<Spot> outline);
    /// <summary>A line through the points, with round ends.</summary>
    void Line(Tint tint, double width, IReadOnlyList<Spot> points);
    /// <summary>The icon, or the part of it given in fractions of the picture.</summary>
    void Logo(Area from, Area to, double opacity);
    IDisposable Scale(double x, double y, Spot about);
    IDisposable Turn(double degrees, Spot about);
    IDisposable Clip(Area area);
    IDisposable ClipDisc(Spot at, double radius);
    IDisposable ClipShape(IReadOnlyList<Spot> outline);
}

/// <summary>
/// The animations shown while Tellie opens (Settings › Appearance › Opening Animation), as on Android: every style begins on an
/// empty screen and ends, by <see cref="Length"/>, on the same still icon in the middle. Each call draws one moment.
/// </summary>
public sealed class OpeningScene
{
    public const int Length = 1900, Hold = 250, Fade = 250;

    private static readonly Tint White = new(255, 255, 255, 255);
    private static readonly Tint Top = new(255, 0x15, 0x0C, 0x29), Bottom = new(255, 0x08, 0x06, 0x0F);

    private readonly IOpeningCanvas _c;
    private readonly double _width, _height, _side, _left, _top;

    /// <summary>The theme's: the colours of its light, and of the "t" on its icon.</summary>
    private readonly Tint _light, _deep, _ink;

    private OpeningScene(IOpeningCanvas canvas, double width, double height, double logoPixels, ThemeLogo theme)
    {
        (_c, _width, _height) = (canvas, width, height);
        (_light, _deep, _ink) = (Hex(theme.Light), Hex(theme.Deep), Hex(theme.Ink));
        _side = Math.Max(1, Math.Min(Math.Min(width * .18, height * .3), logoPixels));
        (_left, _top) = ((width - _side) / 2, (height - _side) / 2);
    }

    public static void Draw(IOpeningCanvas canvas, OpeningStyle style, double ms, double width, double height, double logoPixels, ThemeLogo theme)
    {
        if (width <= 0 || height <= 0) return;
        canvas.Fill(new Linear(new(0, 0), new(width, height), new Stop[] { new(Top, 0), new(Bottom, 1) }), new(0, 0, width, height));
        var scene = new OpeningScene(canvas, width, height, logoPixels, theme);
        switch (style)
        {
            case OpeningStyle.Broadcast: scene.Broadcast(ms); break;
            case OpeningStyle.Comet: scene.Comet(ms); break;
            case OpeningStyle.Neon: scene.Neon(ms); break;
            case OpeningStyle.Spark: scene.Traced(ms); break;
            case OpeningStyle.Mosaic: scene.Mosaic(ms); break;
            default: scene.SwitchOn(ms); break;
        }
    }

    // ---- The styles --------------------------------------------------------------------------------------------------

    /// <summary>An old TV switching on: a line of light opens into the icon.</summary>
    private void SwitchOn(double ms)
    {
        var line = Out(Part(ms, 40, 330));
        var open = InOut(Part(ms, 330, 640));
        var c = Centre;
        Glow(c, _side * 1.5, open * (1 - .65 * Part(ms, 700, 1300)));
        if (line > 0 && open <= 0)
        {
            var w = _side * 2.4 * line;
            _c.Fill(Across(c.X - w / 2, c.X + w / 2, new(At(White, 0), 0), new(White, .33), new(White, .67), new(At(White, 0), 1)), new(c.X - w / 2, c.Y - 2, w, 4));
            Flare(c, _side * line, .8);
        }
        if (open <= 0) return;
        var h = 4 + (_side - 4) * open;
        using (_c.Scale(1 + (1 - open) * .5, 1, c))
        using (_c.Clip(new(c.X - _side, c.Y - h / 2, _side * 2, h)))
        {
            Icon(1 + .07 * Math.Sin(Math.PI * Part(ms, 620, 900)));
            var flash = 1 - Part(ms, 480, 820);
            if (flash > 0) _c.Shape(new Flat(At(White, flash)), Edge().Points);
        }
    }

    /// <summary>The dot sends out signal rings, the "t" draws itself and the tile forms round it.</summary>
    private void Broadcast(double ms)
    {
        var dot = Dot;
        for (var i = 0; i < 3; i++)
        {
            var t = Part(ms, 180 + i * 190, 850 + i * 190);
            if (t > 0 && t < 1) _c.Ring(At(Mix(_light, _deep, i / 2.0), .8 * (1 - t)), _side * .022 * (1 - t) + 1, dot, _side * (.1 + 1.7 * Out(t)));
        }
        var tile = Part(ms, 760, 1080);
        Glow(Centre, _side * 1.5, tile * (1 - .65 * Part(ms, 1100, 1600)));
        Icon(.6 + .4 * Back(tile), Out(tile));
        if (tile >= 1) return;
        var ink = Mix(White, _ink, tile); // white until there is a tile under it
        Letter(InOut(Part(ms, 260, 720)), InOut(Part(ms, 560, 820)), ink, _side * 60 / 512);
        var pop = Back(Part(ms, 40, 300));
        if (pop > 0) _c.Disc(new Flat(ink), dot, _side * 36 / 512 * pop);
    }

    /// <summary>A comet lands as the dot and the icon springs out of it.</summary>
    private void Comet(double ms)
    {
        var dot = Dot;
        Glow(Centre, _side * 1.5, Part(ms, 560, 700) * (1 - .65 * Part(ms, 800, 1400)));
        Icon(Back(Part(ms, 560, 920)), 1, dot);
        var fly = InOut(Part(ms, 40, 560));
        if (ms < 620 && fly > 0)
        {
            // A curve from off the bottom left to where the dot will be.
            var from = new Spot(-_side, _height * .86);
            var over = new Spot(_width * .34, -_side * .2);
            Spot Along(double t) => new(
                from.X * (1 - t) * (1 - t) + over.X * 2 * (1 - t) * t + dot.X * t * t,
                from.Y * (1 - t) * (1 - t) + over.Y * 2 * (1 - t) * t + dot.Y * t * t);
            for (var i = 0; i < 26; i++)
            {
                var t = fly - i * .012;
                if (t > 0) _c.Disc(new Flat(At(Mix(White, _light, i / 25.0), .8 * (1 - i / 26.0))), Along(t), _side * .05 * (1 - i / 30.0));
            }
            Flare(Along(fly), _side, 1);
        }
        var hit = Part(ms, 560, 900);
        if (hit > 0 && hit < 1)
        {
            Flare(dot, _side * (1 + 1.4 * Out(hit)), 1 - hit);
            _c.Ring(At(White, .7 * (1 - hit)), 2, dot, _side * (.1 + 1.2 * Out(hit)));
        }
    }

    /// <summary>The "t" is written in neon, colour floods in from the dot and a shine crosses the icon.</summary>
    private void Neon(double ms)
    {
        var dot = Dot;
        var flood = InOut(Part(ms, 760, 1120));
        var w = _side * 60 / 512;
        Glow(Centre, _side * 1.5, flood * (1 - .65 * Part(ms, 1150, 1600)));
        if (flood > 0)
            using (_c.ClipDisc(dot, _side * 1.45 * flood))
                Icon();
        if (flood < 1)
        {
            var stem = InOut(Part(ms, 60, 560));
            var bar = InOut(Part(ms, 450, 720));
            var fade = 1 - flood;
            Letter(stem, bar, At(_light, .16 * fade), w * 1.9);
            Letter(stem, bar, At(_light, .45 * fade), w * 1.25);
            Letter(stem, bar, Mix(_light, _ink, flood), w * .34 + w * .66 * flood);
            var pop = Back(Part(ms, 660, 860));
            if (pop > 0)
            {
                _c.Disc(new Flat(At(_light, .35 * fade)), dot, _side * 60 / 512 * pop);
                _c.Disc(new Flat(Mix(White, _ink, flood)), dot, _side * 36 / 512 * pop);
            }
        }
        Sheen(Part(ms, 1250, 1750));
    }

    /// <summary>A spark draws the icon's outline and the icon lights up in it.</summary>
    private void Traced(double ms)
    {
        var trace = InOut(Part(ms, 50, 750));
        var lit = ms <= 50 ? 0 : 1 - Part(ms, 850, 1150);
        var fill = Out(Part(ms, 700, 950));
        var glowing = ms < 950 ? Part(ms, 700, 950) : 1 - .65 * Part(ms, 950, 1500);
        Glow(Centre, _side * 1.5, glowing);
        var outline = Edge();
        if (trace > 0 && fill < 1)
        {
            // A faint line all the way round so far, brighter just behind the spark; both give way to the icon itself.
            var rest = 1 - fill;
            var width = _side * .012 + 1;
            Stroke(outline, 0, trace, At(White, .3 * rest), width);
            Stroke(outline, Math.Max(0, trace - .3), trace, At(_light, .7 * rest), width * 1.6);
            Stroke(outline, Math.Max(0, trace - .1), trace, At(White, rest), width * 1.4);
        }
        Icon(1, fill);
        if (trace > 0 && lit > 0) Flare(outline.PointAt(trace), _side * (1 + glowing * lit), lit); // it bursts as the icon lights up
    }

    /// <summary>The icon flies in as sixteen tiles, which turn into place and join.</summary>
    private void Mosaic(double ms)
    {
        const int Across4 = 4;
        const double Joined = 1180;
        Glow(Centre, _side * 1.5, Part(ms, 900, 1200) * (1 - .65 * Part(ms, 1250, 1750)));
        if (ms < Joined)
        {
            var size = _side / Across4;
            for (var row = 0; row < Across4; row++)
                for (var column = 0; column < Across4; column++)
                {
                    // A sweep from the top left corner to the bottom right.
                    var start = 40 + (row + column) * 90;
                    var p = Part(ms, start, start + 600);
                    if (p <= 0) continue;
                    var away = 1 - Out(p);
                    double x = column - 1.5, y = row - 1.5, length = Math.Sqrt(x * x + y * y);
                    var far = _side * (1.1 + .3 * ((row * 7 + column * 3) % 4)) * away;
                    var at = new Area(_left + column * size + x / length * far, _top + row * size + y / length * far, size, size);
                    var middle = new Spot(at.X + size / 2, at.Y + size / 2);
                    var turn = ((row + column * 2) % 2 == 0 ? 1 : -1) * (70 + 25 * ((row * 5 + column) % 3)) * away;
                    using (_c.Turn(turn, middle))
                    using (_c.Scale(1 - .6 * away, 1 - .6 * away, middle))
                        _c.Logo(new((double)column / Across4, (double)row / Across4, 1.0 / Across4, 1.0 / Across4), at, Math.Min(1, p * 3));
                }
        }
        else
        {
            Icon(1 + .06 * Math.Sin(Math.PI * Part(ms, Joined, 1400)));
            var flash = .75 * (1 - Part(ms, Joined, 1450));
            if (flash > 0) _c.Shape(new Flat(At(White, flash)), Edge().Points);
        }
        Sheen(Part(ms, 1350, 1830));
    }

    // ---- The pieces --------------------------------------------------------------------------------------------------

    private Spot Centre => new(_left + _side / 2, _top + _side / 2);
    private Spot Dot => Grid(364, 136);
    /// <summary>A place on the icon's own 512 grid.</summary>
    private Spot Grid(double x, double y) => new(_left + x * _side / 512, _top + y * _side / 512);

    private void Icon(double scale = 1, double alpha = 1, Spot? pivot = null)
    {
        if (alpha <= 0 || scale <= 0) return;
        using (_c.Scale(scale, scale, pivot ?? Centre))
            _c.Logo(new(0, 0, 1, 1), new(_left, _top, _side, _side), Math.Min(1, alpha));
    }

    /// <summary>A band of light crossing the icon, and only the icon.</summary>
    private void Sheen(double t)
    {
        if (t <= 0 || t >= 1) return;
        var at = _left - _side + _side * 3 * t;
        using (_c.ClipShape(Edge().Points))
            _c.Fill(new Linear(new(at - _side * .4, _top), new(at + _side * .4, _top + _side * .35), new Stop[] { new(At(White, 0), 0), new(At(White, .85), .5), new(At(White, 0), 1) }),
                new(_left, _top, _side, _side));
    }

    /// <summary>The soft light behind the icon.</summary>
    private void Glow(Spot at, double r, double strength)
    {
        if (strength <= 0) return;
        _c.Disc(new Radial(at, r, new Stop[] { new(At(_light, .5 * strength), 0), new(At(_deep, .22 * strength), .5), new(At(_deep, 0), 1) }), at, r);
    }

    /// <summary>A point of light with a thin cross flare.</summary>
    private void Flare(Spot at, double side, double strength)
    {
        if (strength <= 0 || side <= 0) return;
        var r = side * .2;
        _c.Disc(new Radial(at, r, new Stop[] { new(At(White, .9 * strength), 0), new(At(_light, .35 * strength), .5), new(At(_light, 0), 1) }), at, r);
        double longArm = side * .65, shortArm = side * .28, thick = side * .006 + 1;
        _c.Fill(Across(at.X - longArm, at.X + longArm, new(At(White, 0), 0), new(At(White, strength), .5), new(At(White, 0), 1)),
            new(at.X - longArm, at.Y - thick / 2, longArm * 2, thick));
        _c.Fill(new Linear(new(at.X, at.Y - shortArm), new(at.X, at.Y + shortArm), new Stop[] { new(At(White, 0), 0), new(At(White, strength), .5), new(At(White, 0), 1) }),
            new(at.X - thick / 2, at.Y - shortArm, thick, shortArm * 2));
    }

    /// <summary>The icon's rounded-square edge: it starts and ends at the top right.</summary>
    private Path Edge()
    {
        var line = new Path(Grid(322, 8));
        line.Curve(Grid(462, 8), Grid(504, 50), Grid(504, 190));
        line.To(Grid(504, 322));
        line.Curve(Grid(504, 462), Grid(462, 504), Grid(322, 504));
        line.To(Grid(190, 504));
        line.Curve(Grid(50, 504), Grid(8, 462), Grid(8, 322));
        line.To(Grid(8, 190));
        line.Curve(Grid(8, 50), Grid(50, 8), Grid(190, 8));
        line.To(Grid(322, 8));
        return line;
    }

    /// <summary>The icon's "t": its stem and hook drawn as far as stem, its crossbar as far as bar.</summary>
    private void Letter(double stem, double bar, Tint tint, double width)
    {
        var down = new Path(Grid(216, 116));
        down.To(Grid(216, 316));
        down.Curve(Grid(216, 360), Grid(252, 396), Grid(296, 396));
        down.To(Grid(320, 396));
        Stroke(down, 0, stem, tint, width);
        var across = new Path(Grid(148, 204));
        across.To(Grid(320, 204));
        Stroke(across, 0, bar, tint, width);
    }

    private void Stroke(Path path, double from, double to, Tint tint, double width)
    {
        if (to > from) _c.Line(tint, width, path.Stretch(from, to));
    }

    /// <summary>A path kept as short straight steps, so that any stretch of it can be drawn.</summary>
    private sealed class Path
    {
        private readonly List<Spot> _points = new();
        private readonly List<double> _lengths = new() { 0 };

        public Path(Spot start) => _points.Add(start);

        public IReadOnlyList<Spot> Points => _points;

        public void To(Spot p)
        {
            double x = p.X - _points[^1].X, y = p.Y - _points[^1].Y;
            _lengths.Add(_lengths[^1] + Math.Sqrt(x * x + y * y));
            _points.Add(p);
        }

        public void Curve(Spot a, Spot b, Spot end)
        {
            var from = _points[^1];
            for (var i = 1; i <= 16; i++)
            {
                double t = i / 16.0, u = 1 - t;
                To(new Spot(
                    u * u * u * from.X + 3 * u * u * t * a.X + 3 * u * t * t * b.X + t * t * t * end.X,
                    u * u * u * from.Y + 3 * u * u * t * a.Y + 3 * u * t * t * b.Y + t * t * t * end.Y));
            }
        }

        /// <summary>The point that far along, from 0 to 1.</summary>
        public Spot PointAt(double fraction)
        {
            var want = _lengths[^1] * Math.Clamp(fraction, 0, 1);
            var i = 1;
            while (i < _points.Count - 1 && _lengths[i] < want) i++;
            var step = _lengths[i] - _lengths[i - 1];
            if (step <= 0) return _points[i];
            var k = (want - _lengths[i - 1]) / step;
            return new(_points[i - 1].X + (_points[i].X - _points[i - 1].X) * k, _points[i - 1].Y + (_points[i].Y - _points[i - 1].Y) * k);
        }

        public List<Spot> Stretch(double from, double to)
        {
            var part = new List<Spot> { PointAt(from) };
            for (var i = 1; i < _points.Count; i++)
                if (_lengths[i] > _lengths[^1] * from && _lengths[i] < _lengths[^1] * to) part.Add(_points[i]);
            part.Add(PointAt(to));
            return part;
        }
    }

    private static Linear Across(double from, double to, params Stop[] stops) => new(new(from, 0), new(to, 0), stops);

    private static Tint Hex(string colour) => new(255, Convert.ToByte(colour.Substring(1, 2), 16), Convert.ToByte(colour.Substring(3, 2), 16), Convert.ToByte(colour.Substring(5, 2), 16));

    private static Tint At(Tint c, double alpha) => c with { A = (byte)Math.Round(255 * Math.Clamp(alpha, 0, 1)) };

    private static Tint Mix(Tint a, Tint b, double t) => new(255, (byte)(a.R + (b.R - a.R) * t), (byte)(a.G + (b.G - a.G) * t), (byte)(a.B + (b.B - a.B) * t));

    // ---- Timing ------------------------------------------------------------------------------------------------------

    private static double Part(double ms, double from, double to) => Math.Clamp((ms - from) / (to - from), 0, 1);

    private static double Out(double t) => Ease(t, .2, .75, .2, 1);
    private static double InOut(double t) => Ease(t, .45, 0, .25, 1);
    /// <summary>Overshoots, then settles.</summary>
    private static double Back(double t) => t <= 0 ? 0 : t >= 1 ? 1 : 1 + 2.7 * Math.Pow(t - 1, 3) + 1.7 * Math.Pow(t - 1, 2);

    /// <summary>A cubic Bézier easing curve, as Android's and CSS's: how far along at time t.</summary>
    private static double Ease(double t, double x1, double y1, double x2, double y2)
    {
        if (t <= 0) return 0;
        if (t >= 1) return 1;
        static double At(double s, double a, double b) => 3 * (1 - s) * (1 - s) * s * a + 3 * (1 - s) * s * s * b + s * s * s;
        double low = 0, high = 1;
        for (var i = 0; i < 24; i++)
        {
            var mid = (low + high) / 2;
            if (At(mid, x1, x2) < t) low = mid; else high = mid;
        }
        return At((low + high) / 2, y1, y2);
    }
}
