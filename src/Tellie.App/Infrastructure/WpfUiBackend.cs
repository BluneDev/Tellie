using System.Windows;
using System.Windows.Threading;
using Microsoft.Win32;

namespace Tellie.App.Infrastructure;

/// <summary>The WPF head's answer to the shared seams: its dispatcher and its dialogs.</summary>
public sealed class WpfUiBackend : IUiThread, IDialogHost
{
    public static Dispatcher Dispatcher => Application.Current.Dispatcher;

    public bool CheckAccess() => Application.Current?.Dispatcher.CheckAccess() ?? true;
    public void Post(Action a) => Application.Current?.Dispatcher.BeginInvoke(a);

    private static Window? Owner => Application.Current?.Windows.OfType<Window>().FirstOrDefault(w => w.IsActive) ?? Application.Current?.MainWindow;

    public bool Confirm(string title, string message, string yes, string no) =>
        new Views.InputDialog(title, message, null, false, yes, no, showInput: false) { Owner = Owner }.ShowDialog() == true;

    public void Message(string title, string message) =>
        new Views.InputDialog(title, message, null, false, "OK", null, showInput: false) { Owner = Owner }.ShowDialog();

    public string? Prompt(string title, string message, string initial, bool secret, string ok)
    {
        var d = new Views.InputDialog(title, message, initial, secret, ok, "Cancel", showInput: true) { Owner = Owner };
        return d.ShowDialog() == true ? d.Value : null;
    }

    public string? PickFolder(string title, string? initial)
    {
        var d = new OpenFolderDialog { Title = title, InitialDirectory = initial };
        return d.ShowDialog(Owner) == true ? d.FolderName : null;
    }

    public string? OpenFile(string title, string filter)
    {
        var d = new OpenFileDialog { Title = title, Filter = filter };
        return d.ShowDialog(Owner) == true ? d.FileName : null;
    }

    public string? SaveFile(string title, string filter, string fileName)
    {
        var d = new SaveFileDialog { Title = title, Filter = filter, FileName = fileName };
        return d.ShowDialog(Owner) == true ? d.FileName : null;
    }
}
