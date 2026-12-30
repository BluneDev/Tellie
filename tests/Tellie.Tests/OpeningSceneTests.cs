using Tellie.App.Infrastructure;
using Tellie.Core.Settings;

namespace Tellie.Tests;

/// <summary>The opening animations, as Windows and Linux both draw them.</summary>
public class OpeningSceneTests
{
    public static TheoryData<OpeningStyle> Styles() => new(Enum.GetValues<OpeningStyle>());

    [Theory, MemberData(nameof(Styles))]
    public void Every_style_ends_on_the_still_icon_alone_in_the_middle(OpeningStyle style)
    {
        var logo = Assert.Single(Draw(style, OpeningScene.Length).Logos);
        Assert.Equal((0d, 0d, 1d, 1d), (logo.From.X, logo.From.Y, logo.From.Width, logo.From.Height));
        // 960 by 540: the icon is 162 across, centred.
        Assert.Equal(399, logo.To.X, 3);
        Assert.Equal(189, logo.To.Y, 3);
        Assert.Equal(162, logo.To.Width, 3);
        Assert.Equal((1d, 1d, 1d), (logo.Opacity, logo.ScaleX, logo.ScaleY));
    }

    [Theory, MemberData(nameof(Styles))]
    public void Every_style_starts_without_the_icon(OpeningStyle style) =>
        Assert.DoesNotContain(Draw(style, 0).Logos, l => l.Opacity > 0 && l.ScaleX > 0);

    [Fact]
    public void Mosaic_brings_the_icon_together_from_pieces()
    {
        var pieces = Draw(OpeningStyle.Mosaic, 600).Logos;
        Assert.InRange(pieces.Count, 8, 16);
        Assert.All(pieces, p => Assert.Equal(.25, p.From.Width));
        // Still on their way: not yet where they belong.
        Assert.Contains(pieces, p => Math.Abs(p.To.X - (399 + p.From.X * 162)) > 20);
    }

    [Fact]
    public void The_signal_rings_take_the_themes_colour()
    {
        var orange = Draw(OpeningStyle.Broadcast, 500, ThemeId.TvFriend).Rings;
        Assert.NotEmpty(orange);
        Assert.All(orange, ring => Assert.True(ring.R > ring.G && ring.G > ring.B));
        Assert.All(Draw(OpeningStyle.Broadcast, 500).Rings, ring => Assert.True(ring.B > ring.G));
    }

    [Fact] // the Android app's names, so a backup made there reads here
    public void The_sixth_style_is_saved_under_its_Android_name() =>
        Assert.Contains("\"MOSAIC\"", System.Text.Json.JsonSerializer.Serialize(OpeningStyle.Mosaic, new System.Text.Json.JsonSerializerOptions { Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() } }));

    private static Recording Draw(OpeningStyle style, double ms, ThemeId theme = ThemeId.Purple)
    {
        var canvas = new Recording();
        OpeningScene.Draw(canvas, style, ms, 960, 540, 512, ThemeLogo.For(theme));
        return canvas;
    }

    private sealed record Drawn(Area From, Area To, double Opacity, double ScaleX, double ScaleY);

    private sealed class Recording : IOpeningCanvas
    {
        public readonly List<Drawn> Logos = new();
        private double _x = 1, _y = 1;

        public void Logo(Area from, Area to, double opacity) => Logos.Add(new(from, to, opacity, _x, _y));
        public void Fill(Paint paint, Area area) { }
        public void Disc(Paint paint, Spot at, double radius) { }
        public readonly List<Tint> Rings = new();
        public void Ring(Tint tint, double width, Spot at, double radius) => Rings.Add(tint);
        public void Shape(Paint paint, IReadOnlyList<Spot> outline) { }
        public void Line(Tint tint, double width, IReadOnlyList<Spot> points) { }
        public IDisposable Scale(double x, double y, Spot about)
        {
            var (wasX, wasY) = (_x, _y);
            (_x, _y) = (_x * x, _y * y);
            return new Undo(() => (_x, _y) = (wasX, wasY));
        }
        public IDisposable Turn(double degrees, Spot about) => new Undo(() => { });
        public IDisposable Clip(Area area) => new Undo(() => { });
        public IDisposable ClipDisc(Spot at, double radius) => new Undo(() => { });
        public IDisposable ClipShape(IReadOnlyList<Spot> outline) => new Undo(() => { });

        private sealed class Undo(Action action) : IDisposable { public void Dispose() => action(); }
    }
}
