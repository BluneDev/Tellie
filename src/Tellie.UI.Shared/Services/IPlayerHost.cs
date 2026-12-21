namespace Tellie.App.Services;

/// <summary>How a page asks the shell to show the video. The shell owns the single player view.</summary>
public interface IPlayerHost
{
    /// <summary>Video fills the content area with a Back button.</summary>
    void ShowFull();
    /// <summary>Video sits in the page's player slot (Live TV).</summary>
    void Dock();
    /// <summary>Video hidden; sound carries on.</summary>
    void Hide();
    void Navigate(string pageKey);
}
