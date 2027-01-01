using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Tellie.App.Controls;
using Tellie.App.Infrastructure;
using Tellie.App.Services;
using Microsoft.Extensions.DependencyInjection;
using Tellie.App.ViewModels;
using Tellie.Core.Models;
using Tellie.Core.Recording;
using Tellie.Data;
using Tellie.Data.Services;

namespace Tellie.App.Views;

/// <summary>Recordings, newest work first: press one to play it; right-click (or the menu key) for the rest.</summary>
public partial class RecordingsView : UserControl, ITvPage
{
    public RecordingsView()
    {
        InitializeComponent();
        Loaded += (_, _) =>
        {
            Service<DownloadService>().Changed += DownloadsChanged;
            Service<RecordingService>().Changed += RulesChanged;
            _ = Service<RecordingService>().SyncServerAsync(); // the server's own list, fresh
            RulesChanged();
            IsVisibleChanged += OnShown;
            Vm.PropertyChanged += OnVmChanged;
            _savedShape = "\0";
            DownloadsChanged();
        };
        Unloaded += (_, _) =>
        {
            Service<DownloadService>().Changed -= DownloadsChanged;
            Service<RecordingService>().Changed -= RulesChanged;
            IsVisibleChanged -= OnShown;
            Vm.PropertyChanged -= OnVmChanged;
        };
    }

    private void OnVmChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(RecordingsViewModel.IsEmpty)) DownloadsChanged();
    }

    private RecordingsViewModel Vm => (RecordingsViewModel)DataContext;

    private void Row_Click(object sender, RoutedEventArgs e)
    {
        var item = (RecordingItem)((Button)sender).DataContext;
        if (item.IsPlayable) Vm.PlayRecordingCommand.Execute(item);
        else Menu(item);
    }

    private void Row_RightClick(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        Menu((RecordingItem)((Button)sender).DataContext);
    }

    private void Menu(RecordingItem item)
    {
        var entries = new List<MenuEntry>();
        if (item.IsPlayable) entries.Add(new("Play", () => Vm.PlayRecordingCommand.Execute(item)));
        if (item.IsActive) entries.Add(new("Stop recording", () => Vm.StopRecordingCommand.Execute(item)));
        if (item.IsPlayable) entries.Add(new("Show in folder", () => Vm.ShowInFolderCommand.Execute(item)));
        entries.Add(new(item.IsScheduled ? "Cancel recording" : "Delete", () => _ = Vm.DeleteCommand.ExecuteAsync(item)));
        TvMenu.Show(item.Title, entries);
    }

    // ---- Downloads ---------------------------------------------------------------------------------------------------

    private static T Service<T>() where T : notnull => App.Services.GetRequiredService<T>();

    private readonly Dictionary<string, TextBlock> _savedStatus = new();
    private string _savedShape = "\0";

    private List<RecordingRule> _ruleList = new();
    private List<(Reminder Reminder, string Channel)> _reminders = new();

    // Reminders are set elsewhere (the guide, SportsHub), so they are read again each time this page is shown.
    private void OnShown(object? s, DependencyPropertyChangedEventArgs e) { if (e.NewValue is true) RulesChanged(); }

    private async void RulesChanged()
    {
        try
        {
            _ruleList = await Service<RecordingService>().ListRulesAsync();
            var index = Service<ChannelIndex>();
            var list = new List<(Reminder, string)>();
            foreach (var r in await Service<UserDataRepository>().GetRemindersAsync())
                list.Add((r, r.ChannelId > 0 ? (await index.ByIdAsync(r.ChannelId))?.DisplayName ?? "" : ""));
            _reminders = list;
        }
        catch { return; }
        Dispatcher.Invoke(DownloadsChanged);
    }

    private static string DescribeRule(RecordingRule r) =>
        (r.Kind == RuleKind.Series ? "Every showing of " : "Anything with ") + $"“{r.Text}”" + (r.StartMinuteOfDay is { } m ? $" at {m / 60:00}:{m % 60:00}" : "");

    private void DownloadsChanged()
    {
        var service = Service<DownloadService>();
        var pending = service.Pending.ToList();
        var finished = service.Finished().Where(f => pending.All(p => p.Path != f.FullName)).ToList();
        Empty.Visibility = Vm.IsEmpty && pending.Count == 0 && finished.Count == 0 && _ruleList.Count == 0 && _reminders.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        // Rebuild only when a row appears, goes or changes state; progress is written into the rows that are there.
        var shape = string.Join("|", pending.Select(p => p.Path + p.State)) + "/" + string.Join("|", finished.Select(f => f.FullName)) + "/" + string.Join("|", _ruleList.Select(r => r.Id + r.Text)) + "/" + string.Join("|", _reminders.Select(r => r.Reminder.Id + r.Reminder.Title));
        if (shape == _savedShape)
        {
            foreach (var p in pending) if (_savedStatus.TryGetValue(p.Path, out var text)) text.Text = p.Status;
            return;
        }
        _savedShape = shape;
        var focused = Saved.IsKeyboardFocusWithin ? (Keyboard.FocusedElement as FrameworkElement)?.Tag as string : null;
        Saved.Children.Clear();
        _savedStatus.Clear();
        if (_ruleList.Count > 0)
        {
            Saved.Children.Add(Tv.Text("Recording rules", 15, FontWeights.SemiBold).With(margin: new Thickness(0, 14, 0, 8)));
            foreach (var rule in _ruleList)
            {
                var r = rule;
                void Remove() => TvMenu.Show(DescribeRule(r), new[] { new MenuEntry("Delete rule", () => _ = Service<RecordingService>().DeleteRuleAsync(r.Id)) });
                Row("rule" + r.Id, DescribeRule(r), r.Kind == RuleKind.Series ? "Series" : "Keyword", Remove, null);
            }
        }
        if (_reminders.Count > 0)
        {
            Saved.Children.Add(Tv.Text("Reminders", 15, FontWeights.SemiBold).With(margin: new Thickness(0, 14, 0, 8)));
            foreach (var (reminder, channel) in _reminders)
            {
                var r = reminder;
                var start = DateTimeOffset.FromUnixTimeMilliseconds(r.ProgrammeStart).LocalDateTime;
                var when = (start.Date == DateTime.Today ? "Today" : start.Date == DateTime.Today.AddDays(1) ? "Tomorrow" : start.ToString("ddd d MMM")) + " " + start.ToString("HH:mm");
                void Remove() => TvMenu.Show(r.Title, new[] { new MenuEntry("Remove reminder", async () =>
                {
                    await Service<UserDataRepository>().RemoveReminderAsync(r.ChannelId, r.ProgrammeStart);
                    RulesChanged();
                }) });
                Row("reminder" + r.Id, channel.Length > 0 ? $"{r.Title}  ·  {channel}" : r.Title, when, Remove, null);
            }
        }
        if (pending.Count + finished.Count == 0) return;
        Saved.Children.Add(Tv.Text("Downloads", 15, FontWeights.SemiBold).With(margin: new Thickness(0, 14, 0, 8)));
        foreach (var p in pending)
        {
            var item = p;
            _savedStatus[p.Path] = Row(p.Path, p.Title, p.Status, () =>
            {
                var entries = new List<MenuEntry>();
                if (item.State == DownloadState.Failed) entries.Add(new("Remove", () => service.Cancel(item)));
                else entries.Add(new("Cancel download", () => service.Cancel(item)));
                TvMenu.Show(item.Title, entries);
            }, null);
        }
        foreach (var f in finished)
        {
            var file = f;
            var title = System.IO.Path.GetFileNameWithoutExtension(f.Name);
            async void Play()
            {
                // A download keeps no category or rating: "lock unrated" is what covers it here.
                if (!await Service<PlaybackService>().AllowVodAsync(null, "d:" + file.FullName, title)) return;
                Service<PlaybackService>().PlayFile(file.FullName, title); Service<IPlayerHost>().ShowFull();
            }
            void Menu() => TvMenu.Show(title, new[]
            {
                new MenuEntry("Play", Play),
                new MenuEntry("Show in folder", () => System.Diagnostics.Process.Start("explorer.exe", $"/select,\"{file.FullName}\"")),
                new MenuEntry("Delete", () => DeleteDownload(file, title)),
            });
            Row(f.FullName, title, BytesToText.Format(f.Length), Play, Menu);
        }
        if (focused != null) Tv.FocusLater(Saved.Children.OfType<Button>().FirstOrDefault(b => b.Tag as string == focused) ?? Saved.Children.OfType<Button>().FirstOrDefault());
    }

    private TextBlock Row(string key, string title, string status, Action press, Action? menu)
    {
        var right = Tv.Text(status, 13).With(v: VerticalAlignment.Center, margin: new Thickness(16, 0, 0, 0));
        var name = Tv.Text(title, 15, FontWeights.Medium).With(v: VerticalAlignment.Center);
        name.TextTrimming = TextTrimming.CharacterEllipsis;
        DockPanel.SetDock(right, Dock.Right);
        var panel = new DockPanel();
        panel.Children.Add(right);
        panel.Children.Add(name);
        var button = Tv.Button("TvRow", panel, press);
        button.Tag = key;
        button.Height = 48;
        button.Padding = new Thickness(16, 0, 17, 0);
        button.SetResourceReference(BackgroundProperty, "TvCell");
        Tv.SetRadius(button, new CornerRadius(10));
        button.MouseRightButtonUp += (_, e) => { e.Handled = true; (menu ?? press)(); };
        button.KeyDown += (_, e) => { if (e.Key is Key.Apps or Key.Delete) { e.Handled = true; (menu ?? press)(); } };
        Saved.Children.Add(button);
        return right;
    }

    private void DeleteDownload(FileInfo file, string title)
    {
        if (!Dialogs.Confirm("Delete download", $"Delete \"{title}\" from disk?", "Delete", "Keep")) return;
        try { file.Delete(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Service<StatusService>().Error("Could not delete it: " + ex.Message); }
        DownloadsChanged();
    }

    public bool HandleKey(Key key, ModifierKeys mods)
    {
        if (Keyboard.FocusedElement is not Button { DataContext: RecordingItem item }) return false;
        if (key == Key.Apps || (key == Key.F10 && mods == ModifierKeys.Shift)) { Menu(item); return true; }
        if (key == Key.Delete) { _ = Vm.DeleteCommand.ExecuteAsync(item); return true; }
        if (key == Key.Up && Vm.Items.IndexOf(item) == 0) { (Window.GetWindow(this) as ShellWindow)?.AbovePage(); return true; }
        return false;
    }

    public void FocusDefault()
    {
        var first = Tv.Descendant<Button>(List);
        first ??= Saved.Children.OfType<Button>().FirstOrDefault();
        if (first != null) first.Focus();
        else OpenFolder.Focus();
    }

    public void Debug(string what)
    {
        if (what == "focus") FocusDefault();
    }
}
