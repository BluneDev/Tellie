namespace Tellie.Core.Settings;

public enum PosterSize { Large, Medium, Small }

/// <summary>How big the movie and series posters are, and so how many fit. Sizes are the original's dp.</summary>
public readonly record struct PosterLayout(double Width, double Height)
{
    /// <summary>The room across the screen for a grid of posters.</summary>
    public const double GridWidth = 868;

    public double CellWidth => Width + 14;
    public double CellHeight => Height + 24;
    /// <summary>A category's row, with its name above.</summary>
    public double RowHeight => Height + 40;
    public int Columns => (int)(GridWidth / CellWidth);

    public static PosterLayout For(PosterSize size) => size switch
    {
        PosterSize.Small => new(72, 108),
        PosterSize.Medium => new(90, 135),
        _ => new(110, 165),
    };
}
