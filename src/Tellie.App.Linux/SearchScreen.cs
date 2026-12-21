using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Tellie.App.ViewModels;

namespace Tellie.App.Linux;

/// <summary>Search: one box over channels, movies, series and what is on; Enter opens the result.</summary>
public sealed class SearchScreen : Grid
{
    private readonly SearchViewModel _vm;
    private readonly TextBox _box = new() { Watermark = "Search channels, movies, series and the guide", FontSize = 18, MinWidth = 520, HorizontalAlignment = HorizontalAlignment.Left };
    private readonly TextBlock _summary = new() { FontSize = 14, Margin = new Thickness(2, 6, 0, 6) };
    private readonly ListBox _list = new() { Background = Brushes.Transparent };

    public SearchScreen(SearchViewModel vm)
    {
        _vm = vm;
        RowDefinitions = new RowDefinitions("Auto,Auto,Auto,*");
        Margin = new Thickness(24, 8, 24, 12);

        _box.TextChanged += (_, _) => { if (_vm.Query != (_box.Text ?? "")) _vm.Query = _box.Text ?? ""; };
        _box.KeyDown += (_, e) => { if (e.Key == Key.Down && _list.ItemCount > 0) { _list.Focus(); _list.SelectedIndex = Math.Max(0, _list.SelectedIndex); e.Handled = true; } };
        Children.Add(_box);

        var kinds = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 16, Margin = new Thickness(0, 8, 0, 0) };
        SetRow(kinds, 1); Children.Add(kinds);
        kinds.Children.Add(Check("Channels", () => _vm.IncludeChannels, v => _vm.IncludeChannels = v));
        kinds.Children.Add(Check("Movies", () => _vm.IncludeMovies, v => _vm.IncludeMovies = v));
        kinds.Children.Add(Check("Series", () => _vm.IncludeSeries, v => _vm.IncludeSeries = v));
        kinds.Children.Add(Check("On TV", () => _vm.IncludeGuide, v => _vm.IncludeGuide = v));

        _summary.Bind(TextBlock.ForegroundProperty, _summary.GetResourceObservable("Dim"));
        SetRow(_summary, 2); Children.Add(_summary);

        _list.ItemsSource = _vm.Results;
        _list.ItemTemplate = new FuncDataTemplate<SearchResult>((r, _) => Row(r!));
        _list.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter && _list.SelectedItem is SearchResult r) { _vm.OpenCommand.Execute(r); e.Handled = true; }
            else if (e.Key == Key.Up && _list.SelectedIndex <= 0) { _box.Focus(); e.Handled = true; }
        };
        _list.DoubleTapped += (_, _) => { if (_list.SelectedItem is SearchResult r) _vm.OpenCommand.Execute(r); };
        SetRow(_list, 3); Children.Add(_list);

        _vm.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(SearchViewModel.Summary)) Dispatcher.UIThread.Post(Update); };
        AttachedToVisualTree += (_, _) => Dispatcher.UIThread.Post(() => _box.Focus());
        Update();
    }


    private void Update() => _summary.Text = _vm.Summary;

    private static CheckBox Check(string text, Func<bool> get, Action<bool> set)
    {
        var c = new CheckBox { Content = text, IsChecked = get(), FontSize = 15 };
        c.IsCheckedChanged += (_, _) => set(c.IsChecked == true);
        return c;
    }

    private static Control Row(SearchResult r)
    {
        var badge = new TextBlock { Text = r.Badge, FontSize = 11, FontWeight = FontWeight.Bold, VerticalAlignment = VerticalAlignment.Center, Width = 64 };
        badge.Bind(TextBlock.ForegroundProperty, badge.GetResourceObservable("Accent"));
        var title = new TextBlock { Text = r.Title, FontSize = 16, TextTrimming = TextTrimming.CharacterEllipsis };
        var detail = new TextBlock { Text = r.Detail, FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis };
        detail.Bind(TextBlock.ForegroundProperty, detail.GetResourceObservable("Dim"));
        var group = new TextBlock { Text = r.Group, FontSize = 12, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0) };
        group.Bind(TextBlock.ForegroundProperty, group.GetResourceObservable("Dim"));
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), Margin = new Thickness(4, 4) };
        grid.Children.Add(badge);
        var text = new StackPanel { Children = { title, detail } };
        Grid.SetColumn(text, 1); grid.Children.Add(text);
        Grid.SetColumn(group, 2); grid.Children.Add(group);
        return grid;
    }
}
