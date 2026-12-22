namespace Tellie.Playback;

/// <summary>Width over height for drawing the picture.</summary>
public static class PictureShape
{
    /// <param name="chosen">"16:9", "4:3", "stretch", or null for the stream's own.</param>
    /// <param name="source">The stream's shape, pixels allowed for; null until known.</param>
    /// <param name="area">The shape of the space drawn into.</param>
    public static double Of(string? chosen, double? source, int frameWidth, int frameHeight, double area) =>
        chosen switch
        {
            "16:9" => 16.0 / 9, "4:3" => 4.0 / 3, "stretch" => area,
            // The frame can carry the decoder's padding, and SD pictures have pixels that are not square.
            _ => source is > 0 ? source.Value : (double)frameWidth / frameHeight,
        };
}
