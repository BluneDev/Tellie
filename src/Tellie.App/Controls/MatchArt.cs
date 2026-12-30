using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Shapes;
using Tellie.Core.Sports;

namespace Tellie.App.Controls;

/// <summary>The match screen's pictures: balls, cards, substitution arrows and the line-ups on a pitch.</summary>
public static class MatchArt
{
    private const double PitchWidth = 860, PitchHeight = 370; // short enough for the whole panel to be on screen at once
    private static readonly Brush Yellow = Paint("FDD835"), Red = Paint("E53935"), Green = Paint("66BB6A"), Ink = Paint("14213D");

    private static SolidColorBrush Paint(string hex)
    {
        var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#" + hex));
        brush.Freeze();
        return brush;
    }

    /// <summary>The icon beside a goal or a card; nothing for other rows (substitutions have their arrows).</summary>
    public static FrameworkElement? Mark(MatchMark mark) => mark switch
    {
        MatchMark.Goal => Ball(13),
        MatchMark.OwnGoal => Ball(13, own: true),
        MatchMark.Yellow => Card(Yellow),
        MatchMark.Red => Card(Red),
        _ => null,
    };

    /// <summary>Text with ▲ in green and ▼ in red.</summary>
    public static TextBlock Arrows(TextBlock text)
    {
        var words = text.Text;
        text.Inlines.Clear();
        var from = 0;
        for (var i = 0; i < words.Length; i++)
        {
            if (words[i] is not ('▲' or '▼')) continue;
            text.Inlines.Add(new Run(words[from..i]));
            text.Inlines.Add(new Run(words[i].ToString()) { Foreground = words[i] == '▲' ? Green : Red });
            from = i + 1;
        }
        text.Inlines.Add(new Run(words[from..]));
        return text;
    }

    private static FrameworkElement Ball(double size, bool own = false)
    {
        var face = new Grid { Width = size, Height = size, VerticalAlignment = VerticalAlignment.Center };
        face.Children.Add(new Ellipse { Fill = Brushes.White, Stroke = own ? Red : Ink, StrokeThickness = own ? 2 : 1 });
        face.Children.Add(new Polygon
        {
            Points = new PointCollection { new(5, 0), new(10, 3.6), new(8, 9.5), new(2, 9.5), new(0, 3.6) },
            Fill = Ink, Width = size * 0.45, Height = size * 0.45, Stretch = Stretch.Uniform,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
        });
        return face;
    }

    private static FrameworkElement Card(Brush colour) =>
        new Rectangle { Width = 9, Height = 13, RadiusX = 1.5, RadiusY = 1.5, Fill = colour, Stroke = Ink, StrokeThickness = 0.5, VerticalAlignment = VerticalAlignment.Center };

    /// <summary>Both line-ups on one pitch, home attacking to the right, each player in their team's colour.</summary>
    public static FrameworkElement Field(IReadOnlyList<PitchSpot> spots, MatchDetail match, string home, string away)
    {
        var all = new StackPanel { Width = PitchWidth };
        var names = new Grid { Margin = new Thickness(4, 0, 4, 4) };
        TextBlock Team(string name, MatchLineup? team, HorizontalAlignment side) =>
            Tv.Text(team?.Formation.Length > 0 ? $"{name}  ·  {team.Formation}" : name, 12, FontWeights.SemiBold).With(h: side);
        names.Children.Add(Team(home, match.HomeLineup, HorizontalAlignment.Left));
        names.Children.Add(Team(away, match.AwayLineup, HorizontalAlignment.Right));
        all.Children.Add(names);

        var pitch = new Canvas { Width = PitchWidth, Height = PitchHeight, ClipToBounds = true };
        void Put(UIElement child, double left, double top) { Canvas.SetLeft(child, left); Canvas.SetTop(child, top); pitch.Children.Add(child); }
        for (var i = 0; i < 10; i++)
            Put(new Rectangle { Width = PitchWidth / 10 + 1, Height = PitchHeight, Fill = Paint(i % 2 == 0 ? "1B5E20" : "226B27") }, i * PitchWidth / 10, 0);
        var line = Paint("8CFFFFFF");
        void Box(double left, double top, double width, double height) => Put(new Rectangle { Width = width, Height = height, Stroke = line, StrokeThickness = 1.5 }, left, top);
        Box(6, 6, PitchWidth - 12, PitchHeight - 12);
        Box(PitchWidth / 2, 6, 0.1, PitchHeight - 12);
        Put(new Ellipse { Width = 100, Height = 100, Stroke = line, StrokeThickness = 1.5 }, PitchWidth / 2 - 50, PitchHeight / 2 - 50);
        foreach (var left in new[] { 6, PitchWidth - 6 - 110 }) Box(left, PitchHeight / 2 - 105, 110, 210);
        foreach (var left in new[] { 6, PitchWidth - 6 - 40 }) Box(left, PitchHeight / 2 - 48, 40, 96);

        var homeKit = Kit(match.HomeColour, "FFFFFF");
        var awayKit = Kit(match.AwayColour, "14213D");
        foreach (var spot in spots) Put(Player(spot, spot.Home ? homeKit : awayKit), spot.X * PitchWidth - 42, spot.Y * PitchHeight - 24);
        all.Children.Add(new Border { CornerRadius = new CornerRadius(10), Child = pitch });
        return new Viewbox { Child = all, StretchDirection = StretchDirection.DownOnly };
    }

    private static Color Kit(string hex, string otherwise) =>
        (Color)ColorConverter.ConvertFromString("#" + (hex.Length == 6 && hex.All(Uri.IsHexDigit) ? hex : otherwise));

    private static FrameworkElement Player(PitchSpot p, Color kit)
    {
        var dark = 0.299 * kit.R + 0.587 * kit.G + 0.114 * kit.B < 150;
        var disc = new Grid { Width = 48, Height = 32 };
        void Add(FrameworkElement e, HorizontalAlignment h, VerticalAlignment v) { e.HorizontalAlignment = h; e.VerticalAlignment = v; disc.Children.Add(e); }
        Add(new Ellipse { Width = 30, Height = 30, Fill = new SolidColorBrush(kit), Stroke = Brushes.White, StrokeThickness = 1.5 }, HorizontalAlignment.Center, VerticalAlignment.Center);
        var number = Tv.Text(p.Number, 12, FontWeights.Bold);
        number.Foreground = dark ? Brushes.White : Ink;
        Add(number, HorizontalAlignment.Center, VerticalAlignment.Center);
        if (p.Yellow || p.Red) Add(Card(p.Red ? Red : Yellow), HorizontalAlignment.Right, VerticalAlignment.Top);
        if (p.Goals > 0 || p.OwnGoals > 0)
        {
            var balls = new StackPanel { Orientation = Orientation.Horizontal };
            for (var i = 0; i < p.Goals; i++) balls.Children.Add(Ball(12));
            for (var i = 0; i < p.OwnGoals; i++) balls.Children.Add(Ball(12, own: true));
            Add(balls, HorizontalAlignment.Right, VerticalAlignment.Bottom);
        }
        if (p.Off)
        {
            var off = Tv.Text("▼", 11, FontWeights.Bold);
            off.Foreground = Red;
            Add(off, HorizontalAlignment.Left, VerticalAlignment.Top);
        }

        var name = Tv.Text(p.Name, 11, FontWeights.SemiBold);
        name.Foreground = Brushes.White;
        var all = new StackPanel { Width = 84 };
        all.Children.Add(disc);
        all.Children.Add(new Border { Background = Paint("99000000"), CornerRadius = new CornerRadius(4), Padding = new Thickness(4, 0, 4, 1), HorizontalAlignment = HorizontalAlignment.Center, Child = name });
        return all;
    }
}
