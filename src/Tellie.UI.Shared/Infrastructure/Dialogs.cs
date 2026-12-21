namespace Tellie.App.Infrastructure;

/// <summary>What the app asks of a window system: questions, a text box, file and folder pickers. Each head supplies one.</summary>
public interface IDialogHost
{
    bool Confirm(string title, string message, string yes, string no);
    void Message(string title, string message);
    string? Prompt(string title, string message, string initial, bool secret, string ok);
    string? PickFolder(string title, string? initial);
    string? OpenFile(string title, string filter);
    string? SaveFile(string title, string filter, string fileName);
}

public static class Dialogs
{
    public static IDialogHost? Host { get; set; }

    public static bool Confirm(string title, string message, string yes = "Yes", string no = "Cancel") => Host?.Confirm(title, message, yes, no) ?? false;

    public static void Message(string title, string message) => Host?.Message(title, message);

    /// <summary>Returns the text entered, or null when cancelled.</summary>
    public static string? Prompt(string title, string message, string initial = "", bool secret = false, string ok = "OK") => Host?.Prompt(title, message, initial, secret, ok);

    public static string? PickFolder(string title, string? initial = null) => Host?.PickFolder(title, initial);

    public static string? OpenFile(string title, string filter) => Host?.OpenFile(title, filter);

    public static string? SaveFile(string title, string filter, string fileName) => Host?.SaveFile(title, filter, fileName);
}
