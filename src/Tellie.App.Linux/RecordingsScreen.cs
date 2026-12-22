using System.Collections.Specialized;
using System.ComponentModel;
using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Microsoft.Extensions.DependencyInjection;
using Tellie.App.Infrastructure;
using Tellie.App.Services;
using Tellie.App.ViewModels;
using Tellie.Core.Models;
using Tellie.Core.Recording;
using Tellie.Data;
using Tellie.Data.Services;

namespace Tellie.App.Linux;

/// <summary>Recordings, newest work first: press one to play it; right-click (or the menu key) for the rest. As <c>RecordingsView</c> on Windows.</summary>
public sealed class RecordingsScreen : Panel, ITvPage
{
    private readonly RecordingsViewModel _vm;
    private readonly IServiceProvider? _services;
    private readonly DockPanel _body = new() { Margin = new Thickness(50, 70, 50, 20) };
    private readonly StackPanel _list = new();
    private readonly StackPanel _saved = new();
    private readonly TextBlock _empty = Tv.Muted("Nothing recorded or scheduled yet. Use the Record button while watching a channel, or choose a programme in the TV guide.", 15);
    private readonly TextBlock _folder = Tv.Muted("", 11);
    private readonly Button _openFolder;
    private readonly List<(RecordingItem Item, PropertyChangedEventHandler Handler)> _watched = new();
    private readonly Dictionary<string, TextBlock> _savedStatus = new();
    private string _savedShape = "\0";
    private List<RecordingRule> _ruleList = new();
    private List<(Reminder Reminder, string Channel)> _reminders = new();
    private bool _queued;

    public RecordingsScreen(RecordingsViewModel vm, IServiceProvider? services = null)
    {
        _vm = vm; _services = services;
        this.Brush(BackgroundProperty, "TvPage");
        Children.Add(_body);

        var bottom = new DockPanel { Margin = new Thickness(0, 8, 0, 0) };
        _openFolder = Tv.Button("pill", "Open folder", () => _vm.ShowInFolderCommand.Execute(null), new Thickness(12, 0, 0, 0));
        DockPanel.SetDock(_openFolder, Dock.Right);
        bottom.Children.Add(_openFolder);
        _folder.VerticalAlignment = VerticalAlignment.Center;
        bottom.Children.Add(_folder);
        DockPanel.SetDock(bottom, Dock.Bottom);
        _body.Children.Add(bottom);

        _empty.TextWrapping = TextWrapping.Wrap;
        _empty.IsVisible = false;
        var scroll = new ScrollViewer { Content = Tv.Column(_list, _saved), Focusable = false, VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Hidden };
        _body.Children.Add(new Panel { Children = { _empty, scroll } });

        AttachedToVisualTree += (_, _) => Attach();
        DetachedFromVisualTree += (_, _) => Detach();
    }

    private T? Service<T>() where T : class => _services?.GetService<T>();

    private void Attach()
    {
        _vm.Items.CollectionChanged += ItemsChanged;
        _vm.PropertyChanged += VmChanged;
        if (Service<DownloadService>() is { } downloads) downloads.Changed += DownloadsChanged;
        if (Service<RecordingService>() is { } recording) { recording.Changed += RulesChanged; _ = recording.SyncServerAsync(); } // the server's own list, fresh
        _savedShape = "\0";
        BuildList();
        ShowFolder();
        DownloadsChanged();
        // Reminders are set elsewhere (the guide, SportsHub), so they are read again each time this page is shown.
        RulesChanged();
        _ = _vm.ReloadAsync();
    }

    private void Detach()
    {
        _vm.Items.CollectionChanged -= ItemsChanged;
        _vm.PropertyChanged -= VmChanged;
        if (Service<DownloadService>() is { } downloads) downloads.Changed -= DownloadsChanged;
        if (Service<RecordingService>() is { } recording) recording.Changed -= RulesChanged;
    }

    private void ItemsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (_queued) return;
        _queued = true;
        Dispatcher.UIThread.Post(() => { _queued = false; BuildList(); DownloadsChanged(); });
    }

    private void VmChanged(object? sender, PropertyChangedEventArgs e) => Dispatcher.UIThread.Post(() => { ShowFolder(); Empty(); });

    private void ShowFolder() => _folder.Text = _vm.Folder + "   " + _vm.FreeSpace;

    private void Empty()
    {
        var service = Service<DownloadService>();
        _empty.IsVisible = _vm.IsEmpty && (service == null || service.Pending.Count == 0 && service.Finished().Count == 0) && _ruleList.Count == 0 && _reminders.Count == 0;
    }

    // ---- Recordings ------------------------------------------------------------------------------------------------

    private void BuildList()
    {
        var focused = Tv.HasFocusWithin(_list) ? Focused?.Tag as string : null;
        foreach (var (item, handler) in _watched) item.PropertyChanged -= handler;
        _watched.Clear();
        _list.Children.Clear();
        foreach (var item in _vm.Items) _list.Children.Add(Row(item));
        Empty();
        if (focused != null) Tv.FocusLater(_list.Children.OfType<Button>().FirstOrDefault(b => b.Tag as string == focused) ?? _list.Children.OfType<Button>().FirstOrDefault());
    }

    private Control? Focused => TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() as Control;

    private Button Row(RecordingItem item)
    {
        var logo = new Panel { Width = 64, Height = 34, Margin = new Thickness(0, 0, 16, 0) };
        logo.Children.Add(LogoImage.For(item.Logo, 128));
        var state = Tv.Text("", 13).With(v: VerticalAlignment.Center, margin: new Thickness(16, 0, 0, 0));
        var title = Tv.Text("", 16, FontWeight.Medium);
        var line = Tv.Text("", 12, opacity: 0.75);
        var panel = new DockPanel();
        DockPanel.SetDock(logo, Dock.Left);
        DockPanel.SetDock(state, Dock.Right);
        panel.Children.Add(logo);
        panel.Children.Add(state);
        panel.Children.Add(Tv.Column(title, line).With(v: VerticalAlignment.Center));

        void Fill()
        {
            title.Text = item.Title;
            line.Text = item.Line;
            state.Text = item.State;
            if (item.IsActive) state.Foreground = new SolidColorBrush(Color.FromRgb(0xE5, 0x39, 0x35));
            else state.ClearValue(TextBlock.ForegroundProperty);
        }
        Fill();
        PropertyChangedEventHandler handler = (_, _) => Dispatcher.UIThread.Post(Fill);
        item.PropertyChanged += handler;
        _watched.Add((item, handler));

        var button = Tv.Button("row", panel, () => { if (item.IsPlayable) _vm.PlayRecordingCommand.Execute(item); else Menu(item); });
        button.Classes.Add("cell");
        button.Height = 60;
        button.Padding = new Thickness(16, 0, 17, 0);
        button.DataContext = item;
        button.Tag = "rec" + item.R.Id;
        OnRightClick(button, () => Menu(item));
        return button;
    }

    private static void OnRightClick(Button button, Action menu) => button.PointerReleased += (_, e) =>
    {
        if (e.InitialPressMouseButton != MouseButton.Right) return;
        e.Handled = true;
        menu();
    };

    /// <summary>What can be done with a recording, in the order shown.</summary>
    public static IReadOnlyList<string> MenuFor(RecordingItem i)
    {
        var list = new List<string>();
        if (i.IsPlayable) list.Add("Play");
        if (i.IsActive) list.Add("Stop recording");
        if (i.IsPlayable) list.Add("Show in folder");
        list.Add(i.IsScheduled ? "Cancel recording" : "Delete");
        return list;
    }

    private void Menu(RecordingItem item) => TvMenu.Show(item.Title, MenuFor(item).Select(label => new MenuEntry(label, label switch
    {
        "Play" => () => _vm.PlayRecordingCommand.Execute(item),
        "Stop recording" => () => _vm.StopRecordingCommand.Execute(item),
        "Show in folder" => () => _vm.ShowInFolderCommand.Execute(item),
        _ => () => _ = _vm.DeleteCommand.ExecuteAsync(item),
    })).ToList());

    // ---- Rules, reminders and downloads ------------------------------------------------------------------------------

    private async void RulesChanged()
    {
        if (Service<RecordingService>() is not { } recording) return;
        try
        {
            var rules = await recording.ListRulesAsync();
            var index = Service<ChannelIndex>()!;
            var list = new List<(Reminder, string)>();
            foreach (var r in await Service<UserDataRepository>()!.GetRemindersAsync())
                list.Add((r, r.ChannelId > 0 ? (await index.ByIdAsync(r.ChannelId))?.DisplayName ?? "" : ""));
            Dispatcher.UIThread.Post(() => { _ruleList = rules; _reminders = list; DownloadsChanged(); });
        }
        catch (Exception ex) { Service<StatusService>()?.Error("Could not read the recording rules: " + ex.Message); }
    }

    private static string DescribeRule(RecordingRule r) =>
        (r.Kind == RuleKind.Series ? "Every showing of " : "Anything with ") + $"“{r.Text}”" + (r.StartMinuteOfDay is { } m ? $" at {m / 60:00}:{m % 60:00}" : "");

    private void DownloadsChanged()
    {
        if (!Dispatcher.UIThread.CheckAccess()) { Dispatcher.UIThread.Post(DownloadsChanged); return; }
        var service = Service<DownloadService>();
        var pending = service?.Pending.ToList() ?? new List<DownloadItem>();
        var finished = service?.Finished().Where(f => pending.All(p => p.Path != f.FullName)).ToList() ?? new List<FileInfo>();
        Empty();

        // Rebuild only when a row appears, goes or changes state; progress is written into the rows that are there.
        var shape = string.Join("|", pending.Select(p => p.Path + p.State)) + "/" + string.Join("|", finished.Select(f => f.FullName)) + "/" + string.Join("|", _ruleList.Select(r => r.Id + r.Text)) + "/" + string.Join("|", _reminders.Select(r => r.Reminder.Id + r.Reminder.Title));
        if (shape == _savedShape)
        {
            foreach (var p in pending) if (_savedStatus.TryGetValue(p.Path, out var text)) text.Text = p.Status;
            return;
        }
        _savedShape = shape;
        var focused = Tv.HasFocusWithin(_saved) ? Focused?.Tag as string : null;
        _saved.Children.Clear();
        _savedStatus.Clear();
        void Heading(string text) => _saved.Children.Add(Tv.Text(text, 15, FontWeight.SemiBold).With(margin: new Thickness(0, 14, 0, 8)));
        if (_ruleList.Count > 0)
        {
            Heading("Recording rules");
            foreach (var rule in _ruleList)
            {
                var r = rule;
                void Remove() => TvMenu.Show(DescribeRule(r), new[] { new MenuEntry("Delete rule", () => _ = Service<RecordingService>()!.DeleteRuleAsync(r.Id)) });
                SavedRow("rule" + r.Id, DescribeRule(r), r.Kind == RuleKind.Series ? "Series" : "Keyword", Remove, null);
            }
        }
        if (_reminders.Count > 0)
        {
            Heading("Reminders");
            foreach (var (reminder, channel) in _reminders)
            {
                var r = reminder;
                var start = DateTimeOffset.FromUnixTimeMilliseconds(r.ProgrammeStart).LocalDateTime;
                var when = (start.Date == DateTime.Today ? "Today" : start.Date == DateTime.Today.AddDays(1) ? "Tomorrow" : start.ToString("ddd d MMM")) + " " + start.ToString("HH:mm");
                void Remove() => TvMenu.Show(r.Title, new[] { new MenuEntry("Remove reminder", async () =>
                {
                    await Service<UserDataRepository>()!.RemoveReminderAsync(r.ChannelId, r.ProgrammeStart);
                    RulesChanged();
                }) });
                SavedRow("reminder" + r.Id, channel.Length > 0 ? $"{r.Title}  ·  {channel}" : r.Title, when, Remove, null);
            }
        }
        if (service != null && pending.Count + finished.Count > 0)
        {
            Heading("Downloads");
            foreach (var p in pending)
            {
                var item = p;
                _savedStatus[p.Path] = SavedRow(p.Path, p.Title, p.Status, () => TvMenu.Show(item.Title, new[]
                {
                    new MenuEntry(item.State == DownloadState.Failed ? "Remove" : "Cancel download", () => service.Cancel(item)),
                }), null);
            }
            foreach (var f in finished)
            {
                var file = f;
                var title = Path.GetFileNameWithoutExtension(f.Name);
                async void Play()
                {
                    // A download keeps no category or rating: "lock unrated" is what covers it here.
                    if (!await Service<PlaybackService>()!.AllowVodAsync(null, "d:" + file.FullName, title)) return;
                    Service<PlaybackService>()!.PlayFile(file.FullName, title); Service<IPlayerHost>()!.ShowFull();
                }
                void Menu() => TvMenu.Show(title, new[]
                {
                    new MenuEntry("Play", Play),
                    new MenuEntry("Show in folder", () => OpenFolderOf(file)),
                    new MenuEntry("Delete", () => DeleteDownload(file, title)),
                });
                SavedRow(f.FullName, title, BytesText.Format(f.Length), Play, Menu);
            }
        }
        if (focused != null) Tv.FocusLater(_saved.Children.OfType<Button>().FirstOrDefault(b => b.Tag as string == focused) ?? _saved.Children.OfType<Button>().FirstOrDefault());
    }

    private TextBlock SavedRow(string key, string title, string status, Action press, Action? menu)
    {
        var right = Tv.Text(status, 13).With(v: VerticalAlignment.Center, margin: new Thickness(16, 0, 0, 0));
        var name = Tv.Text(title, 15, FontWeight.Medium).With(v: VerticalAlignment.Center);
        DockPanel.SetDock(right, Dock.Right);
        var panel = new DockPanel();
        panel.Children.Add(right);
        panel.Children.Add(name);
        var button = Tv.Button("row", panel, press);
        button.Classes.Add("cell");
        button.Tag = key;
        button.Height = 48;
        button.Padding = new Thickness(16, 0, 17, 0);
        OnRightClick(button, menu ?? press);
        button.KeyDown += (_, e) => { if (e.Key is Key.Apps or Key.Delete) { e.Handled = true; (menu ?? press)(); } };
        _saved.Children.Add(button);
        return right;
    }

    private void OpenFolderOf(FileInfo file)
    {
        try { Process.Start(new ProcessStartInfo(OperatingSystem.IsWindows() ? "explorer.exe" : "xdg-open", "\"" + file.DirectoryName + "\"") { UseShellExecute = false }); }
        catch (Exception ex) { Service<StatusService>()?.Error("Could not open the folder: " + ex.Message); }
    }

    private void DeleteDownload(FileInfo file, string title)
    {
        if (!Dialogs.Confirm("Delete download", $"Delete \"{title}\" from disk?", "Delete", "Keep")) return;
        try { file.Delete(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Service<StatusService>()?.Error("Could not delete it: " + ex.Message); }
        DownloadsChanged();
    }

    // ---- Keys ----------------------------------------------------------------------------------------------------------

    public bool HandleKey(Key key, KeyModifiers mods)
    {
        if (Focused is not Button { DataContext: RecordingItem item } || !Tv.HasFocusWithin(_list)) return false;
        if (key == Key.Apps || (key == Key.F10 && mods == KeyModifiers.Shift)) { Menu(item); return true; }
        if (key == Key.Delete) { _ = _vm.DeleteCommand.ExecuteAsync(item); return true; }
        return false;
    }

    public void FocusDefault() =>
        (_list.Children.OfType<Button>().FirstOrDefault() ?? _saved.Children.OfType<Button>().FirstOrDefault() ?? _openFolder).Focus(NavigationMethod.Directional);
}
