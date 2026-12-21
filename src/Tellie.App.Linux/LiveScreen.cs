using System.Collections.Specialized;
using System.ComponentModel;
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
using Tellie.Core.Settings;

namespace Tellie.App.Linux;

/// <summary>The Live screen: what is on (title, time, description, progress), the category chip, and the guide.</summary>
public sealed class LiveScreen : Grid
{
    private readonly LiveTvViewModel _vm;
    private readonly GuideControl _guide = new();
    private readonly TextBlock _title = new() { FontSize = 38, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly TextBlock _info = new() { FontSize = 16, FontWeight = FontWeight.SemiBold };
    private readonly TextBlock _desc = new() { FontSize = 18, TextWrapping = TextWrapping.Wrap, MaxLines = 3, MaxWidth = 620 };
    private readonly Border _progress = new() { Height = 4, Width = 0, HorizontalAlignment = HorizontalAlignment.Left, CornerRadius = new CornerRadius(2) };
    private readonly Border _progressTrack = new() { Height = 4, Width = 420, HorizontalAlignment = HorizontalAlignment.Left, CornerRadius = new CornerRadius(2) };
    private readonly Button _category = new();
    private readonly TextBlock _hint = new() { FontSize = 14, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _empty = new() { FontSize = 20, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, MaxWidth = 560 };
    private readonly Button _addSource = new() { Content = "Add a source", HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Padding = new Thickness(24, 12), FontSize = 18 };
    private readonly StackPanel _hero = new(), _line = new();
    private readonly StackPanel _welcome = new() { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Spacing = 24, IsVisible = false };
    private readonly Border _rail = new() { HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Stretch, Width = 340, IsVisible = false, Padding = new Thickness(8) };
    private readonly ListBox _railList = new();
    private bool _refill;

    private readonly IServiceProvider _services;

    public LiveScreen(LiveTvViewModel vm, IServiceProvider services)
    {
        _vm = vm; _services = services;
        RowDefinitions = new RowDefinitions("Auto,Auto,*");
        Margin = new Thickness(24, 0, 0, 12);

        var hero = _hero; hero.Margin = new Thickness(0, 8, 0, 14); hero.MinHeight = 160; hero.Spacing = 6;
        hero.Children.Add(_title); hero.Children.Add(_info); hero.Children.Add(_desc);
        _progressTrack.Child = _progress; _progressTrack.Margin = new Thickness(0, 6, 0, 0);
        hero.Children.Add(_progressTrack);
        Children.Add(hero);

        _category.Classes.Add("nav");
        _category.Click += (_, _) => OpenRail();
        var line = _line; line.Orientation = Orientation.Horizontal; line.Spacing = 12; line.Margin = new Thickness(0, 0, 0, 6);
        line.Children.Add(_category); line.Children.Add(_hint);
        SetRow(line, 1); Children.Add(line);

        SetRow(_guide, 2); Children.Add(_guide);
        _welcome.Children.Add(_empty);
        _addSource.Classes.Add("action");
        _addSource.Click += (_, _) => _services.GetRequiredService<IPlayerHost>().Navigate("playlists");
        _welcome.Children.Add(_addSource);
        SetRow(_welcome, 2); Children.Add(_welcome);
        SetRow(_rail, 1); SetRowSpan(_rail, 2); Children.Add(_rail);

        _railList.SelectionMode = SelectionMode.Single;
        _railList.Background = Brushes.Transparent;
        _railList.ItemTemplate = new Avalonia.Controls.Templates.FuncDataTemplate<CategoryItem>((c, _) => new TextBlock { Text = (c.Icon.Length > 0 ? c.Icon + "  " : "") + c.Display + (c.Count > 0 ? "   " + c.Count : ""), FontSize = 16, Margin = new Thickness(6, 4) });
        _railList.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter) { PickCategory(); e.Handled = true; }
            else if (e.Key is Key.Escape or Key.Right) { CloseRail(); e.Handled = true; }
        };
        _railList.DoubleTapped += (_, _) => PickCategory();
        _rail.Child = _railList;
        _rail.Bind(Border.BackgroundProperty, _rail.GetResourceObservable("Panel"));

        _title.Bind(TextBlock.ForegroundProperty, _title.GetResourceObservable("TextBrush"));
        _info.Bind(TextBlock.ForegroundProperty, _info.GetResourceObservable("TextBrush"));
        _desc.Bind(TextBlock.ForegroundProperty, _desc.GetResourceObservable("Dim"));
        _hint.Bind(TextBlock.ForegroundProperty, _hint.GetResourceObservable("Dim"));
        _empty.Bind(TextBlock.ForegroundProperty, _empty.GetResourceObservable("Dim"));
        _progress.Bind(Border.BackgroundProperty, _progress.GetResourceObservable("TextBrush"));
        _progressTrack.Bind(Border.BackgroundProperty, _progressTrack.GetResourceObservable("Line"));

        _guide.Load = vm.ProgrammesAsync;
        _guide.CursorChanged += UpdateHero;
        _guide.Activated += (c, p) => _ = ActivatedAsync(c, p);
        _guide.MenuRequested += (c, p) => _ = MenuAsync(c, p);
        _guide.LeftEdge += OpenRail;
        vm.Channels.CollectionChanged += OnChannelsChanged;
        vm.PropertyChanged += OnVmChanged;
        
        services.GetRequiredService<ChannelIndex>().GuideChanged += () => Ui.Post(() => { _guide.Reload(); _ = LoadMarksAsync(); });
        services.GetRequiredService<RecordingService>().Changed += () => Ui.Post(() => _ = LoadMarksAsync());
        AttachedToVisualTree += (_, _) => { Apply(); Refill(); _guide.Reload(); _ = LoadMarksAsync(); Dispatcher.UIThread.Post(() => _guide.Focus()); };
        Refill(); UpdateState(); UpdateHero();
    }

    public GuideControl Guide => _guide;

    private void Apply()
    {
        var s = _services.GetRequiredService<SettingsStore>().Current;
        _guide.ShowNumbers = s.ShowChannelNumbers;
        _guide.WrapRows = s.WrapChannelList;
    }

    private void OnChannelsChanged(object? s, NotifyCollectionChangedEventArgs e)
    {
        if (_refill) return;
        _refill = true;
        Dispatcher.UIThread.Post(Refill, DispatcherPriority.DataBind);
    }

    private void Refill()
    {
        _refill = false;
        foreach (var item in _vm.Channels) { item.PropertyChanged -= OnItemChanged; item.PropertyChanged += OnItemChanged; }
        _guide.SetChannels(_vm.Channels.ToList());
        UpdateState();
    }

    private void OnItemChanged(object? s, PropertyChangedEventArgs e) { if (e.PropertyName == nameof(ChannelItem.IsPlaying)) _guide.InvalidateVisual(); }

    private void OnVmChanged(object? s, PropertyChangedEventArgs e) => Dispatcher.UIThread.Post(UpdateState);

    private void UpdateState()
    {
        var none = _vm.NoPlaylists;
        _guide.IsVisible = !none;
        _addSource.IsVisible = none; _hero.IsVisible = _line.IsVisible = !none;
        _empty.Text = none ? "Welcome to Tellie. Add a source (Xtream, M3U, Stalker, Jellyfin or Emby) from a provider you are allowed to use." : _vm.Channels.Count == 0 && !_vm.Loading ? _vm.EmptyText : "";
        _welcome.IsVisible = none || _empty.Text.Length > 0;
        _category.Content = "◀ " + (_vm.SelectedCategory?.Name ?? "Categories");
        var hints = _services.GetRequiredService<SettingsStore>().Current.ShowNavHints;
        _hint.Text = (hints ? "Hold left for categories  |  Hold right to jump to top" : "") + (_vm.Loading ? (hints ? "  |  " : "") + "Loading…" : "");
    }

    private void UpdateHero()
    {
        var c = _guide.Channel; var p = _guide.Programme;
        _title.Text = p?.Title ?? c?.Name ?? "";
        var now = DateTimeOffset.UtcNow;
        if (p == null) { _info.Text = c == null ? "" : "No guide information"; _desc.Text = ""; _progress.Width = 0; return; }
        var mins = (int)(p.StopTime - p.StartTime).TotalMinutes;
        var when = p.StartTime > now ? "Starts at " : p.StopTime <= now ? "Ended at " : "Started at ";
        var length = mins >= 60 ? $"{mins / 60}h {mins % 60:00}m" : $"{mins}m";
        _info.Text = $"{length} · {when}{(p.StartTime > now ? p.StartTime : p.StopTime <= now ? p.StopTime : p.StartTime).LocalDateTime:HH:mm}" + (p.EpisodeNum is { Length: > 0 } ep ? " · " + ep : "");
        _desc.Text = p.Desc ?? "";
        var done = p.IsOn(now) ? (now - p.StartTime).TotalSeconds / Math.Max(1, (p.StopTime - p.StartTime).TotalSeconds) : p.StopTime <= now ? 1 : 0;
        _progress.Width = _progressTrack.Width * Math.Clamp(done, 0, 1);
    }

    private async Task LoadMarksAsync()
    {
        var (reminders, recordings) = await _vm.MarksAsync();
        Ui.Post(() =>
        {
            _guide.Reminders.Clear();
            foreach (var r in reminders) _guide.Reminders.Add(r);
            _guide.Recordings = recordings;
            _guide.InvalidateVisual();
        });
    }

    /// <summary>Enter on a programme: one that is over plays from catch-up, one to come offers nothing yet (Enter opens the reminder and record menu), what is on now plays.</summary>
    private async Task ActivatedAsync(ChannelItem channel, Programme? programme)
    {
        var now = DateTimeOffset.UtcNow;
        if (programme != null && programme.StartTime > now) { await MenuAsync(channel, programme); return; }
        if (programme != null && programme.StopTime <= now)
        {
            _vm.SelectedChannel = channel;
            await _vm.PlayProgrammeCommand.ExecuteAsync(await _vm.ItemForAsync(channel, programme));
            _services.GetRequiredService<IPlayerHost>().ShowFull();
            return;
        }
        var host = _services.GetRequiredService<IPlayerHost>();
        await _vm.PlayCommand.ExecuteAsync(channel);
        host.ShowFull();
    }

    /// <summary>What can be done with a programme, in the order shown.</summary>
    public static List<string> MenuFor(Programme p, bool hasReminder, GuideMark mark, DateTimeOffset now)
    {
        var list = new List<string>();
        var past = p.StopTime <= now; var future = p.StartTime > now;
        list.Add(past ? "Play from catch-up" : future ? "" : "Watch now");
        if (future) list.Add(hasReminder ? "Remove the reminder" : "Remind me when it starts");
        if (mark is GuideMark.Recording or GuideMark.Part || mark != GuideMark.None && !past) list.Add("Stop or cancel the recording");
        else list.Add(past ? "Save from catch-up" : "Record this programme");
        list.RemoveAll(s => s.Length == 0);
        return list;
    }

    private async Task MenuAsync(ChannelItem channel, Programme? p)
    {
        if (p == null) { await ActivatedAsync(channel, null); return; }
        _vm.SelectedChannel = channel;
        var item = await _vm.ItemForAsync(channel, p);
        var mark = await _vm.MarkForAsync(channel, p);
        var options = MenuFor(p, item.HasReminder, mark, DateTimeOffset.UtcNow);
        var pick = await MenuDialog.ShowAsync(p.Title, options);
        if (pick is not { } n) return;
        switch (options[n])
        {
            case "Watch now": case "Play from catch-up": await ActivatedAsync(channel, p.StartTime > DateTimeOffset.UtcNow ? null : p); break;
            case "Remind me when it starts": case "Remove the reminder": await _vm.RemindProgrammeCommand.ExecuteAsync(item); await LoadMarksAsync(); break;
            case "Record this programme": case "Save from catch-up": await _vm.RecordProgrammeCommand.ExecuteAsync(item); await LoadMarksAsync(); break;
            case "Stop or cancel the recording": await _vm.StopRecordingAsync(channel, p); await LoadMarksAsync(); break;
        }
    }

    private void OpenRail()
    {
        _railList.ItemsSource = _vm.Categories;
        _railList.SelectedItem = _vm.SelectedCategory;
        _rail.IsVisible = true;
        Dispatcher.UIThread.Post(() => (_railList.ContainerFromIndex(Math.Max(0, _railList.SelectedIndex)) as Control ?? _railList).Focus());
    }

    private void CloseRail() { _rail.IsVisible = false; _guide.Focus(); }

    private void PickCategory()
    {
        if (_railList.SelectedItem is CategoryItem c) _vm.SelectedCategory = c;
        CloseRail();
    }
}
