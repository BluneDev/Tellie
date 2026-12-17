namespace Tellie.App.Infrastructure;

/// <summary>One place for short messages ("Playlist updated", "Recording started") shown by the shell.</summary>
public sealed class StatusService
{
    public event Action<string, bool>? Posted; // text, isError
    public void Info(string text) => Posted?.Invoke(text, false);
    public void Error(string text) => Posted?.Invoke(text, true);
}
