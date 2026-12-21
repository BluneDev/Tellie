namespace Tellie.App.Infrastructure;

/// <summary>Saves the picture on screen to a file. The head sets this to its own video surface.</summary>
public static class VideoSnapshot
{
    public static Func<string, bool>? Take { get; set; }
}
