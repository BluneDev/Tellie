using System.Windows;
using Microsoft.Win32;

namespace Tellie.App.Infrastructure;

public static class Dialogs
{
    private static Window? Owner => Application.Current?.Windows.OfType<Window>().FirstOrDefault(w => w.IsActive) ?? Application.Current?.MainWindow;

    public static bool Confirm(string title, string message, string yes = "Yes", string no = "Cancel") =>
        new Views.InputDialog(title, message, null, false, yes, no, showInput: false) { Owner = Owner }.ShowDialog() == true;

    public static void Message(string title, string message) =>
        new Views.InputDialog(title, message, null, false, "OK", null, showInput: false) { Owner = Owner }.ShowDialog();

    /// <summary>Returns the text entered, or null when cancelled.</summary>
    public static string? Prompt(string title, string message, string initial = "", bool secret = false, string ok = "OK")
    {
        var d = new Views.InputDialog(title, message, initial, secret, ok, "Cancel", showInput: true) { Owner = Owner };
        return d.ShowDialog() == true ? d.Value : null;
    }

    public static string? PickFolder(string title, string? initial = null)
    {
        var d = new OpenFolderDialog { Title = title, InitialDirectory = initial };
        return d.ShowDialog(Owner) == true ? d.FolderName : null;
    }

    public static string? OpenFile(string title, string filter)
    {
        var d = new OpenFileDialog { Title = title, Filter = filter };
        return d.ShowDialog(Owner) == true ? d.FileName : null;
    }

    public static string? SaveFile(string title, string filter, string fileName)
    {
        var d = new SaveFileDialog { Title = title, Filter = filter, FileName = fileName };
        return d.ShowDialog(Owner) == true ? d.FileName : null;
    }
}
