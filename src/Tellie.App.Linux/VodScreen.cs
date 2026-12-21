using System.Collections.Specialized;
using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Tellie.App.ViewModels;

namespace Tellie.App.Linux;

/// <summary>Movies or Series: the categories down the left, the posters on the right, and a detail page for the one you open.</summary>
public sealed class VodScreen : Grid
{
    private readonly VodViewModel _vm;
    private readonly ListBox _categories = new() { Background = Brushes.Transparent };
    private readonly ListBox _grid = new() { Background = Brushes.Transparent };
    private readonly TextBox _filter = new() { Watermark = "Search this list", FontSize = 15, MinWidth = 320, HorizontalAlignment = HorizontalAlignment.Left };
    private readonly Button _more = new() { Content = "Show more", HorizontalAlignment = HorizontalAlignment.Center, Padding = new Thickness(24, 9), Margin = new Thickness(0, 8, 0, 0) };
    private readonly TextBlock _empty = new() { FontSize = 18, TextWrapping = TextWrapping.Wrap, MaxWidth = 560, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
    private readonly ContentControl _detail = new() { IsVisible = false };
    private bool _syncing, _queued;

    public VodScreen(VodViewModel vm)
    {
        _vm = vm;
        ColumnDefinitions = new ColumnDefinitions("260,*");
        Margin = new Thickness(24, 8, 24, 12);

        _categories.ItemsSource = vm.Categories;
        _categories.ItemTemplate = new FuncDataTemplate<CategoryItem>((c, _) =>
        {
            var t = new TextBlock { Text = (string.IsNullOrEmpty(c?.Icon) ? "" : c.Icon + "  ") + c?.Name, FontSize = 15, TextTrimming = TextTrimming.CharacterEllipsis };
            return t;
        });
        _categories.SelectionChanged += (_, _) => { if (!_syncing && _categories.SelectedItem is CategoryItem c) _vm.SelectedCategory = c; };
        Children.Add(new Border { Child = _categories, Margin = new Thickness(0, 0, 16, 0) });

        _grid.ItemsSource = vm.Items;
        _grid.ItemsPanel = new FuncTemplate<Panel?>(() => new WrapPanel());
        _grid.ItemTemplate = new FuncDataTemplate<VodItem>((item, _) => Tile(item!));
        _grid.KeyDown += (_, e) => { if (e.Key == Key.Enter && _grid.SelectedItem is VodItem i) { _ = _vm.Open(i); e.Handled = true; } };
        _grid.DoubleTapped += (_, _) => { if (_grid.SelectedItem is VodItem i) _ = _vm.Open(i); };
        ScrollViewer.SetHorizontalScrollBarVisibility(_grid, Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled);

        _filter.TextChanged += (_, _) => { if (_vm.Filter != (_filter.Text ?? "")) _vm.Filter = _filter.Text ?? ""; };
        _more.Classes.Add("action");
        _more.Click += (_, _) => _vm.ShowMoreCommand.Execute(null);
        _empty.Bind(TextBlock.ForegroundProperty, _empty.GetResourceObservable("Dim"));

        var right = new Grid { RowDefinitions = new RowDefinitions("Auto,*,Auto") };
        right.Children.Add(_filter);
        SetRow(_grid, 1); right.Children.Add(_grid);
        SetRow(_empty, 1); right.Children.Add(_empty);
        SetRow(_more, 2); right.Children.Add(_more);
        SetColumn(right, 1); Children.Add(right);
        SetColumn(_detail, 1); Children.Add(_detail);

        vm.PropertyChanged += OnChanged;
        vm.Items.CollectionChanged += (_, _) => Queue();
        vm.Categories.CollectionChanged += (_, _) => Queue();
        vm.Episodes.CollectionChanged += (_, _) => Queue();
        KeyDown += (_, e) =>
        {
            if (e.Key is Key.Escape or Key.Back or Key.BrowserBack && _vm.DetailOpen) { _vm.CloseDetailCommand.Execute(null); e.Handled = true; }
        };
        AttachedToVisualTree += (_, _) => { Update(); Dispatcher.UIThread.Post(() => (_vm.DetailOpen ? _detail : (Control)_grid).Focus()); };
        Update();
    }

    private void OnChanged(object? s, PropertyChangedEventArgs e) => Queue();

    private void Queue()
    {
        if (_queued) return;
        _queued = true;
        Dispatcher.UIThread.Post(() => { _queued = false; Update(); }, DispatcherPriority.DataBind);
    }

    private Control Tile(VodItem item)
    {
        var poster = new Border { Width = 150, Height = 225, CornerRadius = new CornerRadius(8), ClipToBounds = true, Child = new PosterImage(item.Poster) };
        poster.Bind(Border.BackgroundProperty, poster.GetResourceObservable("Panel2"));
        var name = new TextBlock { Text = item.Name + (item.YearText.Length > 0 ? " (" + item.YearText + ")" : ""), FontSize = 13, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 150, Margin = new Thickness(0, 4, 0, 0) };
        var stack = new StackPanel { Children = { poster, name }, Margin = new Thickness(4) };
        if (item.Progress > 0) stack.Children.Insert(1, new ProgressBar { Minimum = 0, Maximum = 1, Value = item.Progress, Height = 4, Width = 150 });
        if (item.IsFavourite) name.Text = "★ " + name.Text;
        return stack;
    }

    private void Update()
    {
        _syncing = true;
        if (!ReferenceEquals(_categories.SelectedItem, _vm.SelectedCategory)) _categories.SelectedItem = _vm.SelectedCategory;
        _syncing = false;
        if ((_filter.Text ?? "") != _vm.Filter && !_filter.IsFocused) _filter.Text = _vm.Filter;
        _empty.Text = _vm.NoContent && _vm.Items.Count == 0 ? "Nothing here yet. Add a source with " + _vm.Title.ToLowerInvariant() + " in Settings, Playlists." : _vm.Items.Count == 0 && !_vm.Loading ? _vm.EmptyText : "";
        _empty.IsVisible = _empty.Text.Length > 0;
        _more.IsVisible = _vm.CanShowMore;
        _detail.IsVisible = _vm.DetailOpen;
        _detail.Content = _vm.DetailOpen ? BuildDetail() : null;
    }

    // ---- The detail page ----------------------------------------------------------------------------------------

    private static Button Action(string text, Action click)
    {
        var b = new Button { Content = text, Padding = new Thickness(18, 9), FontSize = 15 };
        b.Classes.Add("action");
        b.Click += (_, _) => click();
        return b;
    }

    private TextBlock Text(string text, double size, bool dim = false, bool bold = false)
    {
        var t = new TextBlock { Text = text, FontSize = size, TextWrapping = TextWrapping.Wrap, FontWeight = bold ? FontWeight.SemiBold : FontWeight.Normal };
        t.Bind(TextBlock.ForegroundProperty, t.GetResourceObservable(dim ? "Dim" : "TextBrush"));
        return t;
    }

    private Control BuildDetail()
    {
        var root = new Border { Padding = new Thickness(8) };
        root.Bind(Border.BackgroundProperty, root.GetResourceObservable("Bg"));
        if (_vm.DetailLoading) { root.Child = Text("Loading…", 18, dim: true); return root; }

        var movie = _vm.Movie; var series = _vm.Series;
        var name = movie?.Name ?? series?.Name ?? "";
        var poster = movie?.Poster ?? series?.Poster;
        var bits = new List<string>();
        if (_vm.Selected?.YearText is { Length: > 0 } y) bits.Add(y);
        if ((movie?.Genre ?? series?.Genre) is { Length: > 0 } g) bits.Add(g);
        if (movie?.DurationSecs is > 0) bits.Add(movie.DurationSecs / 60 + " min");
        var plot = movie?.Plot ?? series?.Plot ?? "";

        var info = new StackPanel { Spacing = 8, MaxWidth = 760 };
        info.Children.Add(Text(name, 28, bold: true));
        if (bits.Count > 0) info.Children.Add(Text(string.Join("  ·  ", bits), 15, dim: true));
        if (plot.Length > 0) info.Children.Add(Text(plot, 16));
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(0, 6, 0, 0) };
        if (movie != null)
        {
            buttons.Children.Add(Action(_vm.PlayLabel, () => _vm.PlayMovieCommand.Execute(null)));
            if (!string.IsNullOrEmpty(_vm.ResumeText)) buttons.Children.Add(Action("From the start", () => _vm.PlayMovieFromStartCommand.Execute(null)));
        }
        else if (series != null && _vm.Episodes.Count > 0) buttons.Children.Add(Action(string.IsNullOrEmpty(_vm.ResumeText) ? "Play" : _vm.ResumeText, () => _vm.ContinueSeriesCommand.Execute(null)));
        buttons.Children.Add(Action(_vm.DetailFavourite ? "Remove from favourites" : "Add to favourites", () => _vm.ToggleFavouriteCommand.Execute(null)));
        buttons.Children.Add(Action("Back", () => _vm.CloseDetailCommand.Execute(null)));
        info.Children.Add(buttons);

        if (series != null && _vm.Seasons.Count > 0)
        {
            var seasons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Margin = new Thickness(0, 8, 0, 0) };
            foreach (var n in _vm.Seasons)
            {
                var s = Action("Season " + n, () => _vm.Season = n);
                if (n == _vm.Season) s.Classes.Add("chosen");
                seasons.Children.Add(s);
            }
            info.Children.Add(seasons);
            foreach (var ep in _vm.SeasonEpisodes) info.Children.Add(EpisodeRow(ep));
        }

        var head = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*") };
        var pic = new Border { Width = 200, Height = 300, CornerRadius = new CornerRadius(10), ClipToBounds = true, Margin = new Thickness(0, 0, 24, 0), VerticalAlignment = VerticalAlignment.Top, Child = new PosterImage(poster, 400) };
        pic.Bind(Border.BackgroundProperty, pic.GetResourceObservable("Panel2"));
        head.Children.Add(pic);
        SetColumn(info, 1); head.Children.Add(info);
        root.Child = new ScrollViewer { Content = head };
        return root;
    }

    private Control EpisodeRow(EpisodeItem ep)
    {
        var row = new Border { Focusable = true, Padding = new Thickness(14, 9), CornerRadius = new CornerRadius(8), Margin = new Thickness(0, 0, 0, 3) };
        row.Classes.Add("setting");
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto") };
        var label = Text(ep.Label, 14, dim: true); label.Margin = new Thickness(0, 0, 12, 0); label.VerticalAlignment = VerticalAlignment.Center;
        var title = Text(ep.Title, 16); title.VerticalAlignment = VerticalAlignment.Center;
        var tail = Text((ep.Watched ? "✓ " : ep.Progress > 0 ? $"{(int)(ep.Progress * 100)}%  " : "") + ep.Duration, 13, dim: true); tail.VerticalAlignment = VerticalAlignment.Center;
        SetColumn(title, 1); SetColumn(tail, 2);
        grid.Children.Add(label); grid.Children.Add(title); grid.Children.Add(tail);
        row.Child = grid;
        row.KeyDown += (_, e) => { if (e.Key is Key.Enter or Key.Space) { _vm.PlayEpisodeCommand.Execute(ep); e.Handled = true; } else if (e.Key == Key.W) { _vm.MarkWatchedCommand.Execute(ep); e.Handled = true; } };
        row.PointerPressed += (_, e) => { row.Focus(); _vm.PlayEpisodeCommand.Execute(ep); e.Handled = true; };
        return row;
    }
}
