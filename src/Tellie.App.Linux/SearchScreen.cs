using System.Collections.Specialized;
using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Tellie.App.Controls;
using Tellie.App.ViewModels;
using Tellie.Core.Models;

namespace Tellie.App.Linux;

/// <summary>One wide search box, then a row of tiles for channels, films, series and the TV guide. As <c>SearchView</c> on Windows.</summary>
public sealed class SearchScreen : Panel, ITvPage
{
    private readonly SearchViewModel _vm;
    private readonly DockPanel _body = new() { Margin = new Thickness(24, 64, 24, 0) };
    private readonly TextBox _box = new() { FontSize = 18, Padding = new Thickness(46, 6, 100, 6), VerticalContentAlignment = VerticalAlignment.Center };
    private readonly Button _filter;
    private readonly ScrollViewer _scroll;
    private readonly StackPanel _sections = new() { Margin = new Thickness(0, 0, 0, 24) };
    private readonly List<StackPanel> _rows = new();
    private bool _queued;

    public SearchScreen(SearchViewModel vm)
    {
        _vm = vm;
        this.Brush(BackgroundProperty, "TvPage");
        Children.Add(_body);

        _box.Classes.Add("tvfield");
        _box.Classes.Add("search");
        _box.Text = vm.Query;
        _box.TextChanged += (_, _) => { if (_vm.Query != (_box.Text ?? "")) _vm.Query = _box.Text ?? ""; };
        var icon = new Border { Width = 18, Height = 18, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(20, 0, 0, 0), IsHitTestVisible = false, Child = Tv.Icon(Icons.Search, 18) };
        _filter = Tv.Button("pill", "Filter ▾", ShowFilter, new Thickness(0, 0, 7, 0));
        _filter.HorizontalAlignment = HorizontalAlignment.Right;
        _filter.VerticalAlignment = VerticalAlignment.Center;
        _filter.Padding = new Thickness(12, 5);
        var top = new Grid { Height = 42, Children = { _box, icon, _filter } };
        DockPanel.SetDock(top, Dock.Top);
        _body.Children.Add(top);

        _scroll = new ScrollViewer { Content = _sections, Focusable = false, Margin = new Thickness(0, 6, 0, 0), VerticalScrollBarVisibility = ScrollBarVisibility.Hidden };
        _body.Children.Add(_scroll);

        vm.Results.CollectionChanged += (_, _) => Queue();
        vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(SearchViewModel.Summary)) Queue();
            else if (e.PropertyName == nameof(SearchViewModel.Query) && (_box.Text ?? "") != vm.Query) _box.Text = vm.Query;
        };
        Build();
    }

    private void Queue()
    {
        if (_queued) return;
        _queued = true;
        Dispatcher.UIThread.Post(() => { _queued = false; Build(); }, DispatcherPriority.Background);
    }

    private void Build()
    {
        _sections.Children.Clear();
        _rows.Clear();
        _scroll.Offset = default;
        if (_vm.Query.Trim().Length < 2)
        {
            _sections.Children.Add(Tv.Muted(_vm.Summary, 15).With(margin: new Thickness(0, 8, 0, 0)));
            return;
        }

        List<SearchResult> Of(string group) => _vm.Results.Where(r => r.Group == group).ToList();
        if (_vm.IncludeChannels) Section("Channels", Of("Channels"), "channels", ChannelTile);
        if (_vm.IncludeMovies) Section("Movies", Of("Movies"), "movies", PosterTile);
        if (_vm.IncludeSeries) Section("Series", Of("Series"), "series", PosterTile);
        if (!_vm.IncludeGuide) return;

        var guide = Of("On TV");
        _sections.Children.Add(Tv.Text("TV guide (EPG)", 18, FontWeight.SemiBold).With(margin: new Thickness(0, 14, 0, 0)));
        var today = DateTime.Today;
        var now = DateTimeOffset.UtcNow;
        Section("Today", guide.Where(r => r.Programme!.IsOn(now) || r.Programme.StartTime.LocalDateTime.Date <= today).OrderBy(r => r.Programme!.Start).ToList(), "programmes today", ProgrammeTile);
        Section("Later", guide.Where(r => !r.Programme!.IsOn(now) && r.Programme.StartTime.LocalDateTime.Date > today).OrderBy(r => r.Programme!.Start).ToList(), "later programmes", ProgrammeTile);
    }

    private void Section(string title, List<SearchResult> results, string noun, Func<SearchResult, Button> tile)
    {
        var heading = Tv.Row(
            Tv.Text(title, 16, FontWeight.SemiBold),
            Tv.Text(results.Count.ToString(), 16, FontWeight.SemiBold).With(margin: new Thickness(10, 0, 0, 0)));
        heading.Margin = new Thickness(0, 14, 0, 8);
        _sections.Children.Add(heading);
        if (results.Count == 0)
        {
            _sections.Children.Add(Tv.Muted(_vm.Busy ? "Searching…" : $"No {noun} found", 13));
            return;
        }
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var r in results)
        {
            var button = tile(r);
            button.Margin = new Thickness(0, 0, 10, 0);
            button.Tag = r;
            AddMenu(button, r);
            row.Children.Add(button);
        }
        _rows.Add(row);
        // Room above and below for the frame a highlighted poster grows.
        row.Margin = new Thickness(0, 6);
        _sections.Children.Add(new ScrollViewer
        {
            Content = row, Focusable = false, Margin = new Thickness(0, -6),
            HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
        });
    }

    /// <summary>Right-click (or the menu key) on a result: favourites, as on the other pages.</summary>
    private void AddMenu(Button button, SearchResult r)
    {
        async void Menu()
        {
            var fav = await _vm.IsFavouriteAsync(r);
            if (fav == null) return;
            var what = r.Group == "On TV" ? "channel " : "";
            TvMenu.Show(r.Title, new[]
            {
                new MenuEntry("Open", () => _ = _vm.OpenCommand.ExecuteAsync(r)),
                new MenuEntry(fav == true ? $"Remove {what}from favourites" : $"Add {what}to favourites", () => _ = _vm.ToggleFavouriteAsync(r)),
            });
        }
        button.PointerReleased += (_, e) => { if (e.InitialPressMouseButton == MouseButton.Right) { e.Handled = true; Menu(); } };
        button.KeyDown += (_, e) => { if (e.Key is Key.Apps or Key.Delete) { e.Handled = true; Menu(); } };
    }

    private Button Tile(SearchResult r, Control content, double width)
    {
        var button = Tv.Button("base", content, () => _ = _vm.OpenCommand.ExecuteAsync(r));
        button.Classes.Add("wash");
        button.CornerRadius = new CornerRadius(10);
        button.Width = width;
        button.VerticalContentAlignment = VerticalAlignment.Top;
        return button;
    }

    private Button ChannelTile(SearchResult r)
    {
        var logo = Tv.Box("TvCard", 6, LogoImage.For(r.Logo, 280));
        logo.Height = 72;
        logo.Padding = new Thickness(6);
        var content = Tv.Column(logo,
            Tv.Text(r.Title, 13, FontWeight.Medium).With(margin: new Thickness(0, 6, 0, 0)),
            Tv.Text(r.Detail.Length > 0 ? r.Detail : " ", 11, opacity: 0.65));
        var button = Tile(r, content, 168);
        button.Padding = new Thickness(8);
        return button;
    }

    private Button PosterTile(SearchResult r)
    {
        var box = new Border { Width = 110, Height = 165, CornerRadius = new CornerRadius(6), ClipToBounds = true };
        box.Brush(Border.BackgroundProperty, "TvCard");
        var name = Tv.Text(r.Title, 11, FontWeight.Bold).With(v: VerticalAlignment.Bottom, margin: new Thickness(7));
        name.TextWrapping = TextWrapping.Wrap;
        name.MaxHeight = 48;
        box.Child = new Panel { Children = { name, LogoImage.For(r.Logo, 240, Stretch.UniformToFill) } };
        return Tv.Button("frame", box, () => _ = _vm.OpenCommand.ExecuteAsync(r));
    }

    private Button ProgrammeTile(SearchResult r)
    {
        var p = r.Programme!;
        var on = p.IsOn(DateTimeOffset.UtcNow);
        var start = p.StartTime.LocalDateTime;
        var when = on ? "On now" : start.Date == DateTime.Today ? start.ToString("HH:mm") : start.ToString("ddd d/M HH:mm");
        var time = Tv.Text(when, 12, FontWeight.SemiBold);
        time.Classes.Add("accent"); // by class, so that it turns dark on the white highlight
        var title = Tv.Text(r.Title, 14, FontWeight.Medium).With(margin: new Thickness(0, 4, 0, 0), height: 36);
        title.TextWrapping = TextWrapping.Wrap;
        var channel = r.Detail.Split(" · ")[0];
        var content = Tv.Column(time, title,
            Tv.Text(channel, 12, opacity: 0.65).With(margin: new Thickness(0, 4, 0, 0)),
            Tv.Text(string.IsNullOrWhiteSpace(p.Desc) ? " " : p.Desc.ReplaceLineEndings(" "), 11, opacity: 0.65));
        var button = Tile(r, content, 240);
        button.Padding = new Thickness(10);
        return button;
    }

    private void ShowFilter()
    {
        MenuEntry Toggle(string label, bool on, Action<bool> set) => new(label, () => { set(!on); Queue(); Tv.FocusLater(_filter); }, Ticked: on);
        TvMenu.Show("Search in", new[]
        {
            Toggle("Channels", _vm.IncludeChannels, v => _vm.IncludeChannels = v),
            Toggle("Movies", _vm.IncludeMovies, v => _vm.IncludeMovies = v),
            Toggle("Series", _vm.IncludeSeries, v => _vm.IncludeSeries = v),
            Toggle("TV guide", _vm.IncludeGuide, v => _vm.IncludeGuide = v),
        });
    }

    public bool HandleKey(Key key, KeyModifiers mods)
    {
        if (TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() is not Button { Parent: StackPanel row } tile || !_rows.Contains(row)) return false;
        var r = _rows.IndexOf(row);
        var i = row.Children.IndexOf(tile);
        switch (key)
        {
            case Key.Left: if (i > 0) FocusIn(r, i - 1); else (TopLevel.GetTopLevel(this) as MainWindow)?.LeftOfPage(); return true;
            case Key.Right: if (i < row.Children.Count - 1) FocusIn(r, i + 1); return true;
            case Key.Up:
                if (r == 0) _box.Focus(NavigationMethod.Directional); else FocusIn(r - 1, i);
                return true;
            case Key.Down: if (r < _rows.Count - 1) FocusIn(r + 1, i); return true;
        }
        return false;
    }

    private void FocusIn(int row, int index)
    {
        var target = (Button)_rows[row].Children[Math.Min(index, _rows[row].Children.Count - 1)];
        target.Focus(NavigationMethod.Directional);
        target.BringIntoView();
    }

    public bool HandleBack()
    {
        if (string.IsNullOrEmpty(_box.Text)) return false;
        _box.Text = "";
        _box.Focus(NavigationMethod.Directional);
        return true;
    }

    public void FocusDefault() => _box.Focus(NavigationMethod.Directional);
}
