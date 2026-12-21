using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Tellie.App.ViewModels;

namespace Tellie.App.Linux;

/// <summary>Recordings: running, scheduled, finished and problem ones, grouped. Enter opens a menu for the one you are on.</summary>
public sealed class RecordingsScreen : Grid
{
    private readonly RecordingsViewModel _vm;
    private readonly StackPanel _rows = new() { Spacing = 3 };
    private readonly TextBlock _empty = new() { Text = "No recordings yet. Record a programme from the guide, or a live channel from the player's More menu.", FontSize = 17, TextWrapping = TextWrapping.Wrap, MaxWidth = 560, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _info = new() { FontSize = 13 };
    private bool _queued;

    public RecordingsScreen(RecordingsViewModel vm)
    {
        _vm = vm;
        RowDefinitions = new RowDefinitions("Auto,*");
        Margin = new Thickness(24, 8, 24, 12);
        _info.Bind(TextBlock.ForegroundProperty, _info.GetResourceObservable("Dim"));
        _empty.Bind(TextBlock.ForegroundProperty, _empty.GetResourceObservable("Dim"));

        var top = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12, Margin = new Thickness(0, 0, 0, 10) };
        var folder = new Button { Content = "Change folder…", Padding = new Thickness(16, 8) };
        folder.Classes.Add("action");
        folder.Click += (_, _) => _vm.ChooseFolderCommand.Execute(null);
        top.Children.Add(folder);
        top.Children.Add(new Border { VerticalAlignment = VerticalAlignment.Center, Child = _info });
        Children.Add(top);
        var scroll = new ScrollViewer { Content = _rows };
        SetRow(scroll, 1); Children.Add(scroll);
        SetRow(_empty, 1); Children.Add(_empty);

        vm.Items.CollectionChanged += (_, _) => Queue();
        vm.PropertyChanged += (_, _) => Queue();
        AttachedToVisualTree += (_, _) => { _ = _vm.ReloadAsync(); Dispatcher.UIThread.Post(FocusFirst); };
        Update();
    }

    private void Queue()
    {
        if (_queued) return;
        _queued = true;
        Dispatcher.UIThread.Post(() => { _queued = false; Update(); }, DispatcherPriority.DataBind);
    }

    private void FocusFirst() => _rows.Children.OfType<Border>().FirstOrDefault(b => b.Focusable)?.Focus();

    /// <summary>What can be done with a recording, in the order shown.</summary>
    public static IReadOnlyList<string> MenuFor(RecordingItem i)
    {
        var list = new List<string>();
        if (i.IsPlayable) list.Add("Play");
        if (i.IsActive) list.Add("Stop recording");
        if (i.R.Status is Tellie.Core.Models.RecStatus.Done or Tellie.Core.Models.RecStatus.Stopped) list.Add("Show in the folder");
        list.Add("Remove");
        return list;
    }

    private async Task MenuAsync(RecordingItem item)
    {
        var options = MenuFor(item);
        var pick = await MenuDialog.ShowAsync(item.Title, options);
        if (pick is not { } n) return;
        switch (options[n])
        {
            case "Play": _vm.PlayRecordingCommand.Execute(item); break;
            case "Stop recording": _vm.StopRecordingCommand.Execute(item); break;
            case "Show in the folder": _vm.ShowInFolderCommand.Execute(item); break;
            case "Remove": await _vm.DeleteCommand.ExecuteAsync(item); break;
        }
    }

    private void Update()
    {
        _rows.Children.Clear();
        _empty.IsVisible = _vm.Items.Count == 0;
        _info.Text = (_vm.Folder.Length > 0 ? "Saved in " + _vm.Folder : "") + (_vm.FreeSpace.Length > 0 ? "  ·  " + _vm.FreeSpace + " free" : "");
        string? group = null;
        foreach (var item in _vm.Items)
        {
            if (item.Group != group)
            {
                group = item.Group;
                var h = new TextBlock { Text = group, FontSize = 14, FontWeight = FontWeight.SemiBold, Margin = new Thickness(2, 12, 0, 4) };
                h.Bind(TextBlock.ForegroundProperty, h.GetResourceObservable("Accent"));
                _rows.Children.Add(h);
            }
            _rows.Children.Add(Row(item));
        }
    }

    private Border Row(RecordingItem item)
    {
        var title = new TextBlock { Text = item.Title, FontSize = 16, FontWeight = FontWeight.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis };
        title.Bind(TextBlock.ForegroundProperty, title.GetResourceObservable(item.IsProblem ? "Dim" : "TextBrush"));
        var line = new TextBlock { Text = item.Line, FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis };
        line.Bind(TextBlock.ForegroundProperty, line.GetResourceObservable("Dim"));
        var state = new TextBlock { Text = item.State + (item.Reason.Length > 0 ? " · " + item.Reason : ""), FontSize = 13, VerticalAlignment = VerticalAlignment.Center };
        state.Bind(TextBlock.ForegroundProperty, state.GetResourceObservable(item.IsActive ? "Accent" : "Dim"));
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        grid.Children.Add(new StackPanel { Children = { title, line } });
        Grid.SetColumn(state, 1); grid.Children.Add(state);
        var row = new Border { Focusable = true, Padding = new Thickness(16, 10), CornerRadius = new CornerRadius(8), Child = grid };
        row.Classes.Add("setting");
        row.KeyDown += (_, e) => { if (e.Key is Key.Enter or Key.Space) { _ = MenuAsync(item); e.Handled = true; } };
        row.PointerPressed += (_, e) => { row.Focus(); _ = MenuAsync(item); e.Handled = true; };
        row.DoubleTapped += (_, _) => { if (item.IsPlayable) _vm.PlayRecordingCommand.Execute(item); };
        return row;
    }
}
