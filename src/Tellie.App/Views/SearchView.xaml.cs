using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Tellie.App.Controls;
using Tellie.App.ViewModels;
using Tellie.Core.Models;

namespace Tellie.App.Views;

/// <summary>One wide search box, then a row of tiles for channels, films, series and the TV guide.</summary>
public partial class SearchView : UserControl, ITvPage
{
    private SearchViewModel? _vm;
    private readonly List<StackPanel> _rows = new();
    private bool _queued;

    public SearchView()
    {
        InitializeComponent();
        BoxIcon.Content = Tv.Icon(Icons.Search, 18);
        Box.TextChanged += (_, _) => { if (_vm != null) _vm.Query = Box.Text; };
        Filter.Click += (_, _) => ShowFilter();
        DataContextChanged += (_, _) =>
        {
            if (_vm != null || DataContext is not SearchViewModel vm) return;
            _vm = vm;
            Box.Text = vm.Query;
            vm.Results.CollectionChanged += (_, _) => Queue();
            vm.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(SearchViewModel.Summary)) Queue();
                else if (e.PropertyName == nameof(SearchViewModel.Query) && Box.Text != vm.Query) Box.Text = vm.Query;
            };
            Queue();
        };
    }

    private void Queue()
    {
        if (_queued) return;
        _queued = true;
        Dispatcher.BeginInvoke(() => { _queued = false; Build(); }, DispatcherPriority.Background);
    }

    private void Build()
    {
        var vm = _vm!;
        Sections.Children.Clear();
        _rows.Clear();
        Scroll.ScrollToTop();
        Motion.Pulse(Sections);
        if (vm.Query.Trim().Length < 2)
        {
            Sections.Children.Add(Tv.Muted(vm.Summary, 15).With(margin: new Thickness(0, 8, 0, 0)));
            return;
        }

        List<SearchResult> Of(string group) => vm.Results.Where(r => r.Group == group).ToList();
        if (vm.IncludeChannels) Section("Channels", Of("Channels"), "channels", ChannelTile);
        if (vm.IncludeMovies) Section("Movies", Of("Movies"), "movies", PosterTile);
        if (vm.IncludeSeries) Section("Series", Of("Series"), "series", PosterTile);
        if (!vm.IncludeGuide) return;

        var guide = Of("On TV");
        Sections.Children.Add(Tv.Text("TV guide (EPG)", 18, FontWeights.SemiBold).With(margin: new Thickness(0, 14, 0, 0)));
        var today = DateTime.Today;
        var now = DateTimeOffset.UtcNow;
        Section("Today", guide.Where(r => r.Programme!.IsOn(now) || r.Programme.StartTime.LocalDateTime.Date <= today).OrderBy(r => r.Programme!.Start).ToList(), "programmes today", ProgrammeTile);
        Section("Later", guide.Where(r => !r.Programme!.IsOn(now) && r.Programme.StartTime.LocalDateTime.Date > today).OrderBy(r => r.Programme!.Start).ToList(), "later programmes", ProgrammeTile);
    }

    private void Section(string title, List<SearchResult> results, string noun, Func<SearchResult, Button> tile)
    {
        var heading = Tv.Row(
            Tv.Text(title, 16, FontWeights.SemiBold),
            Tv.Text(results.Count.ToString(), 16, FontWeights.SemiBold).With(margin: new Thickness(10, 0, 0, 0)));
        heading.Margin = new Thickness(0, 14, 0, 8);
        Sections.Children.Add(heading);
        if (results.Count == 0)
        {
            Sections.Children.Add(Tv.Muted(_vm!.Busy ? "Searching…" : $"No {noun} found", 13));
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
        var scroll = new ScrollViewer
        {
            Content = row, HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false,
        };
        Tv.SidewaysWheel(scroll);
        Sections.Children.Add(scroll);
    }

    /// <summary>Right-click (or the menu key) on a result: favourites, as on the other pages.</summary>
    private void AddMenu(Button button, SearchResult r)
    {
        async void Menu()
        {
            var fav = await _vm!.IsFavouriteAsync(r);
            if (fav == null) return;
            var what = r.Group == "On TV" ? "channel " : "";
            TvMenu.Show(r.Title, new[]
            {
                new MenuEntry("Open", () => _ = _vm.OpenCommand.ExecuteAsync(r)),
                new MenuEntry(fav == true ? $"Remove {what}from favourites" : $"Add {what}to favourites", () => _ = _vm.ToggleFavouriteAsync(r)),
            });
        }
        button.MouseRightButtonUp += (_, e) => { e.Handled = true; Menu(); };
        button.KeyDown += (_, e) => { if (e.Key is Key.Apps or Key.Delete) { e.Handled = true; Menu(); } };
    }

    private Button Tile(SearchResult r, UIElement content, double width)
    {
        var button = Tv.Button("TvBase", content, () => _ = _vm!.OpenCommand.ExecuteAsync(r));
        button.SetResourceReference(BackgroundProperty, "TvWash");
        Tv.SetRadius(button, new CornerRadius(10));
        button.Width = width;
        button.VerticalContentAlignment = VerticalAlignment.Top;
        return button;
    }

    private Button ChannelTile(SearchResult r)
    {
        var logo = Tv.Box("TvCard", 6, LogoImage.For(r.Logo, 280, Stretch.Uniform));
        logo.Height = 72;
        logo.Padding = new Thickness(6);
        var content = Tv.Column(logo,
            Tv.Text(r.Title, 13, FontWeights.Medium).With(margin: new Thickness(0, 6, 0, 0)),
            Tv.Text(r.Detail.Length > 0 ? r.Detail : " ", 11, opacity: 0.65));
        var button = Tile(r, content, 168);
        button.Padding = new Thickness(8);
        return button;
    }

    private Button PosterTile(SearchResult r)
    {
        var box = new Grid { Width = 110, Height = 165, Clip = new RectangleGeometry(new Rect(0, 0, 110, 165), 6, 6) };
        box.SetResourceReference(Panel.BackgroundProperty, "TvCard");
        box.Children.Add(new TextBlock
        {
            Text = r.Title, FontSize = 11, FontWeight = FontWeights.Bold, TextWrapping = TextWrapping.Wrap, MaxHeight = 48,
            TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(7),
        });
        box.Children.Add(LogoImage.For(r.Logo, 240, Stretch.UniformToFill));
        return Tv.Button("TvFrame", box, () => _ = _vm!.OpenCommand.ExecuteAsync(r));
    }

    private Button ProgrammeTile(SearchResult r)
    {
        var p = r.Programme!;
        var on = p.IsOn(DateTimeOffset.UtcNow);
        var start = p.StartTime.LocalDateTime;
        var when = on ? "On now" : start.Date == DateTime.Today ? start.ToString("HH:mm") : start.ToString("ddd d/M HH:mm");
        var time = Tv.Text(when, 12, FontWeights.SemiBold, "TvAccent");
        var title = Tv.Text(r.Title, 14, FontWeights.Medium).With(margin: new Thickness(0, 4, 0, 0), height: 36);
        title.TextWrapping = TextWrapping.Wrap;
        var channel = r.Detail.Split(" · ")[0];
        var content = Tv.Column(time, title,
            Tv.Text(channel, 12, opacity: 0.65).With(margin: new Thickness(0, 4, 0, 0)),
            Tv.Text(string.IsNullOrWhiteSpace(p.Desc) ? " " : p.Desc.ReplaceLineEndings(" "), 11, opacity: 0.65));
        var button = Tile(r, content, 240);
        button.Padding = new Thickness(10);
        button.GotKeyboardFocus += (_, _) => time.ClearValue(TextBlock.ForegroundProperty);
        button.LostKeyboardFocus += (_, _) => time.SetResourceReference(TextBlock.ForegroundProperty, "TvAccent");
        return button;
    }

    private void ShowFilter()
    {
        var vm = _vm!;
        MenuEntry Toggle(string label, bool on, Action<bool> set) => new(label, () => { set(!on); Queue(); Tv.FocusLater(Filter); }, Ticked: on);
        TvMenu.Show("Search in", new[]
        {
            Toggle("Channels", vm.IncludeChannels, v => vm.IncludeChannels = v),
            Toggle("Movies", vm.IncludeMovies, v => vm.IncludeMovies = v),
            Toggle("Series", vm.IncludeSeries, v => vm.IncludeSeries = v),
            Toggle("TV guide", vm.IncludeGuide, v => vm.IncludeGuide = v),
        });
    }

    public bool HandleKey(Key key, ModifierKeys mods)
    {
        if (Keyboard.FocusedElement is not Button { Parent: StackPanel row } tile || !_rows.Contains(row)) return false;
        var r = _rows.IndexOf(row);
        var i = row.Children.IndexOf(tile);
        switch (key)
        {
            case Key.Left: if (i > 0) ((Button)row.Children[i - 1]).Focus(); else (Window.GetWindow(this) as ShellWindow)?.LeftOfPage(); return true;
            case Key.Right: if (i < row.Children.Count - 1) ((Button)row.Children[i + 1]).Focus(); return true;
            case Key.Up:
                if (r == 0) Box.Focus(); else FocusIn(r - 1, i);
                return true;
            case Key.Down: if (r < _rows.Count - 1) FocusIn(r + 1, i); return true;
        }
        return false;
    }

    private void FocusIn(int row, int index)
    {
        var target = (Button)_rows[row].Children[Math.Min(index, _rows[row].Children.Count - 1)];
        target.Focus();
        target.BringIntoView();
    }

    public bool HandleBack()
    {
        if (Box.Text.Length == 0) return false;
        Box.Text = "";
        Box.Focus();
        return true;
    }

    public void FocusDefault() => Box.Focus();

    public void Debug(string what)
    {
        if (what.StartsWith("q=")) Box.Text = what[2..];
        else if (what == "tile" && _rows.Count > 0) ((Button)_rows[0].Children[0]).Focus();
    }
}
