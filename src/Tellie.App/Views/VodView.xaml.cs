using System.Collections.Specialized;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Tellie.Core.Vod;
using Tellie.App.Controls;
using Tellie.App.Services;
using Tellie.App.ViewModels;
using Tellie.Core.Input;
using Tellie.Core.Models;
using Tellie.Core.Settings;
using Microsoft.Extensions.DependencyInjection;

namespace Tellie.App.Views;

/// <summary>Movies and Series: artwork, the focused title, a row of posters per category, and the detail screen.</summary>
public partial class VodView : UserControl, ITvPage
{
    private PosterLayout _size = PosterLayout.For(PosterSize.Large);
    private PosterSize _sizeShown = PosterSize.Large;

    private VodViewModel? _vm;
    private CategoryItem? _picked;                 // a category chosen from the rail; null = rows of all of them
    private readonly List<Row> _rows = new();
    private int _rowTicket;
    private bool _gridDirty;
    private readonly DispatcherTimer _detailDelay = new() { Interval = TimeSpan.FromMilliseconds(500) };
    private VodItem? _focused;
    private Button? _lastPoster;
    private bool _rowsStale;

    private sealed class Row
    {
        public required CategoryItem Category;
        public required StackPanel Host;
        public required StackPanel Posters;
        public List<VodItem>? Items;
        public bool Loading;
        public Button? SeeAll;   // the last tile, which opens the whole category
        public int Current;
        public Action? Build;     // makes the row's title and strip; null once made
    }

    public VodView()
    {
        InitializeComponent();
        PreviewShade.OpacityMask = VideoStage.Fade(new Point(0, 0), new Point(1, 0), 0, Tellie.Core.Video.SoftRamp.Side, 0, 1);
        SearchIcon.Content = Tv.Icon(Icons.Search, 12);
        Search.TextChanged += (_, _) =>
        {
            SearchHint.Visibility = Search.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            if (_vm != null) { _vm.Filter = Search.Text; ShowList(); }
        };
        CategoryPill.Click += (_, _) => OpenRail();
        BackPill.Click += (_, _) => { Search.Text = ""; Pick(null); Dispatcher.BeginInvoke(FocusDefault, DispatcherPriority.Loaded); };
        ResumePill.Click += (_, _) => _ = _vm!.ResumeLastAsync();
        Loaded += (_, _) => _ = _vm?.RefreshProgressAsync(); // something may have been watched since
        SortPill.Click += (_, _) => ShowSortMenu();
        Loaded += (_, _) => ApplySort(); // the order may have been changed on the other tab or in Settings
        SizePill.Click += (_, _) => ShowSizeMenu();
        SizePill.Content = _sizeShown.ToString();
        Loaded += (_, _) => ApplySize();
        RailShade.MouseLeftButtonDown += (_, _) => CloseRail();
        DetailBack.Click += (_, _) => HandleBack();
        RowScroll.ScrollChanged += (_, _) => FillVisibleRows();
        // The next page of titles as the end comes near: the wheel and dragging move no focus to ask for it.
        GridScroll.ScrollChanged += (_, _) =>
        {
            TrimGrid();
            if (!_gridDirty && GridScroll.VerticalOffset > 0 && GridScroll.VerticalOffset + GridScroll.ViewportHeight > GridScroll.ExtentHeight - 600 && _vm is { CanShowMore: true })
                _vm.ShowMoreCommand.Execute(null);
        };
        PreviewMouseWheel += OnWheel;
        HoldReorder.Attach(RailItems,
            line => (line as Button)?.Tag is CategoryItem { Category: { } c } ? c.ProviderId.ToString() : null,
            () => _ = _vm!.ReorderCategoriesAsync(RailItems.Children.OfType<Button>().Select(b => b.Tag).OfType<CategoryItem>().Where(c => c.Category != null).ToList()));
        SizeChanged += (_, _) => { ArrangePicture(); PadRows(); FillVisibleRows(); };
        _detailDelay.Tick += async (_, _) =>
        {
            _detailDelay.Stop();
            if (_focused?.Model is not Movie m || _vm == null) return;
            var item = _focused;
            var full = await _vm.DetailAsync(m);
            if (ReferenceEquals(item, _focused)) ShowHero(full.Name, TitleYear.Resolve(full.Year, full.Name), full.Rating, full.Genre, full.DurationSecs, full.Plot, full.Backdrop ?? full.Poster, item.Tmdb);
        };
        DataContextChanged += (_, _) => Attach(DataContext as VodViewModel);
        Loaded += (_, _) => Service<DownloadService>().Changed += DownloadsChanged;
        Unloaded += (_, _) => Service<DownloadService>().Changed -= DownloadsChanged;

        Picture.Feather = true;
        PreviewStopIcon.Data = Geometry.Parse(Icons.Stop);
        Preview.MouseLeftButtonUp += (_, _) => Service<IPlayerHost>().ShowFull();
        PreviewStop.MouseLeftButtonUp += (_, e) => { e.Handled = true; Playback.Stop(); }; // handled: the picture below opens full screen
        Loaded += (_, _) => { Playback.NowPlayingChanged += OnNowPlaying; ShowPlaying(); };
        Unloaded += (_, _) => Playback.NowPlayingChanged -= OnNowPlaying;
    }

    private PlaybackService Playback => Service<PlaybackService>();

    private void OnNowPlaying(NowPlaying? now) => Dispatcher.BeginInvoke(ShowPlaying);

    private void ShowPreviewBadge() => PreviewBadge.Visibility = _vm?.DetailOpen == true ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>A film or an episode still playing shows top right, and the rows start below it.</summary>
    private void ShowPlaying()
    {
        var playing = Playback.IsOnDemand;
        Preview.Visibility = playing ? Visibility.Visible : Visibility.Collapsed;
        ShowPreviewBadge();
        ArrangePicture();
        ShowResume();
        PadRows();
        FillVisibleRows();
    }

    private void Attach(VodViewModel? vm)
    {
        if (vm == null || _vm != null) return;
        _vm = vm;
        _sortShown = vm.SortOrder;
        SortPill.Content = SortName(vm.SortOrder);
        ApplySize();
        vm.ContinueChanged += () => _ = RefreshContinueRowAsync();
        vm.Categories.CollectionChanged += (_, e) => { if (!IsHiddenEntry(e)) Dispatcher.BeginInvoke(RebuildRowsOnce, DispatcherPriority.DataBind); };
        vm.Items.CollectionChanged += OnItemsChanged;
        vm.PropertyChanged += OnVmChanged;
        SearchHint.Text = $"Search {AllName}…";
        ShowCategory(AllName);
        ShowResume();
        RebuildRowsOnce();
    }

    private VodSort _sortShown;

    public static string SortName(VodSort sort) => sort switch
    {
        VodSort.Az => "A\u2013Z", VodSort.Added => "Newest added", VodSort.Year => "Newest release", VodSort.Rating => "Top rated", _ => "Provider order",
    };

    private void ShowSortMenu()
    {
        if (_vm == null) return;
        var vm = _vm;
        TvMenu.Show("Sort by", new[] { VodSort.Playlist, VodSort.Added, VodSort.Year, VodSort.Rating, VodSort.Az }
            .Select(s => new MenuEntry(SortName(s), () => { vm.SetSort(s); ApplySort(); }, Ticked: s == vm.SortOrder, Current: s == vm.SortOrder)).ToList());
    }

    private void ApplySort()
    {
        if (_vm == null || _vm.SortOrder == _sortShown) return;
        _sortShown = _vm.SortOrder;
        SortPill.Content = SortName(_sortShown);
        _vm.Resort();
        RebuildRowsOnce();
    }

    private void ShowSizeMenu()
    {
        if (_vm == null) return;
        var vm = _vm;
        TvMenu.Show("Poster size", Enum.GetValues<PosterSize>()
            .Select(s => new MenuEntry(s.ToString(), () => { vm.SetPosterSize(s); ApplySize(); }, Ticked: s == vm.PosterSize, Current: s == vm.PosterSize)).ToList());
    }

    private void ApplySize()
    {
        if (_vm == null || _vm.PosterSize == _sizeShown) return;
        _sizeShown = _vm.PosterSize;
        _size = PosterLayout.For(_sizeShown);
        SizePill.Content = _sizeShown.ToString();
        (PosterGrid.ItemWidth, PosterGrid.ItemHeight, PosterGrid.Width) = (_size.CellWidth, _size.CellHeight, _size.Columns * _size.CellWidth);
        PosterGrid.Children.Clear();
        RebuildRowsOnce();
    }

    /// <summary>A long name is cut short, so the pills stay clear of the search box.</summary>
    private void ShowCategory(string name) =>
        CategoryPill.Content = new TextBlock { Text = "◀ " + name, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 150 };

    private string Noun => _vm?.IsSeries == true ? "series" : "movies";
    private string AllName => _vm?.IsSeries == true ? "All Series" : "All Movies";

    private void OnVmChanged(object? s, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(VodViewModel.DetailOpen): if (_vm!.DetailOpen) ShowDetail(); else HideDetail(); ShowPreviewBadge(); ArrangePicture(); break;
            case nameof(VodViewModel.DetailLoading) or nameof(VodViewModel.Movie) or nameof(VodViewModel.People) or nameof(VodViewModel.Trailer) or nameof(VodViewModel.Season) or nameof(VodViewModel.ResumeText) or nameof(VodViewModel.DetailFavourite):
                if (_vm!.DetailOpen) QueueDetail(); break;
            case nameof(VodViewModel.NoContent): ShowList(); break;
            case nameof(VodViewModel.ResumeLabel): ShowResume(); break;
            case nameof(VodViewModel.Filter): if (Search.Text != _vm!.Filter) Search.Text = _vm.Filter; break;
        }
    }

    private void ShowResume()
    {
        var label = _vm?.ResumeLabel ?? "";
        ResumePill.Content = new TextBlock { Text = label, TextTrimming = TextTrimming.CharacterEllipsis };
        ResumePill.ToolTip = label;
        // It would lie over the picture of what is playing.
        ResumePill.Visibility = label.Length > 0 && !Playback.IsOnDemand ? Visibility.Visible : Visibility.Collapsed;
    }

    private WrapPanel? _detailButtons;
    private double _buttonRoom = double.PositiveInfinity; // where a solid picture box starts, when one is showing

    /// <summary>The buttons run past the text's 430, but not behind the picture box: there they wrap.</summary>
    private void FitDetailButtons()
    {
        if (_detailButtons == null) return;
        var room = Math.Min(730, Math.Max(200, _buttonRoom - 50 - 12));
        _detailButtons.Margin = new Thickness(0, 16, 430 - room, 0);
    }

    /// <summary>The picture: flush and faded as in the original, or in the Alternative UI the same rounded box as on Live.</summary>
    private void ArrangePicture()
    {
        var settings = Service<SettingsStore>().Current;
        var playing = Playback.IsOnDemand;
        var card = settings.ModernLayout;
        // A title's own page keeps its cover art, and what plays on is only heard, unless Settings asks for the video there.
        var cover = playing && _vm?.DetailOpen == true && !settings.TitlePageVideo;
        var picture = playing && !cover;
        Backdrop.Visibility = picture ? Visibility.Collapsed : Visibility.Visible;
        Picture.Visibility = cover ? Visibility.Hidden : Visibility.Visible;
        Preview.Background = cover ? null : Brushes.Transparent; // over the art only the badge takes a click
        PreviewKind.Text = (Playback.Current?.Kind == PlaybackKind.Movie ? "MOVIE" : "SERIES") + (cover ? "  ·  Full screen" : "");
        // In the normal view it is Live TV's picture, in the same place, among the posters and on a title's own page alike.
        var (width, height) = card ? PictureCard.Size(settings.GuideRows, ActualHeight) : (PictureCard.FlushWidth, PictureCard.FlushHeight);
        Picture.Feather = !card;
        Picture.Corner = card ? PictureCard.Corner : 0;
        var onTitle = !card && _vm?.DetailOpen == true;
        Preview.Width = width;
        Preview.Height = height;
        PreviewShade.Height = 96;
        Preview.Margin = card ? new Thickness(0, PictureCard.Top, PictureCard.Right, 0) : new Thickness(0);
        Preview.Clip = card ? new RectangleGeometry(new Rect(0, 0, width, height), PictureCard.Corner, PictureCard.Corner) : null;
        // The tabs and the window's buttons run across the flush picture.
        PreviewShade.Visibility = card || cover ? Visibility.Collapsed : Visibility.Visible;
        PreviewBadge.Margin = card ? new Thickness(0, 9, 9, 0) : new Thickness(0, 52, 45, 0);

        // The box is solid, so what stood over the faded picture moves below it.
        var boxed = playing && card;
        var under = PictureCard.Top + height;
        // Over the faded picture they were in its way: while it plays they sit on the left, between the text and the first row.
        var beside = playing && !card;
        Pills.HorizontalAlignment = beside ? HorizontalAlignment.Left : HorizontalAlignment.Right;
        Pills.Margin = boxed ? new Thickness(0, under + PictureCard.PillsGap, PictureCard.Right, 0)
            : beside ? new Thickness(50, PictureCard.PillsBesideTop, 0, 0) : new Thickness(0, 66, 50, 0);
        Hero.Width = boxed && ActualWidth > 0 ? Math.Clamp(ActualWidth - width - PictureCard.Right - 24 - 16, 360, 410) : 410;
        // Otherwise the first heading lies over the picture's faded foot. A grid has no heading to share the line with the buttons.
        _buttonRoom = ActualWidth <= 0 || !picture ? double.PositiveInfinity
            : boxed ? ActualWidth - width - PictureCard.Right : onTitle ? ActualWidth - width : double.PositiveInfinity;
        FitDetailButtons();
        ListArea.Margin = new Thickness(42, !playing ? 188 : boxed ? PictureCard.ListTop(height) : PictureCard.VodListTop, 0, 0);
    }

    // ---- Rows of posters -----------------------------------------------------------------------------------------

    private int _rebuild;

    private async void RebuildRowsOnce()
    {
        if (_vm == null) return;
        var ticket = ++_rebuild;
        if (ticket > 1) await Task.Delay(60); // the first build is not waited on; later ones gather the changes made in quick succession
        if (ticket != _rebuild) return;

        _rows.Clear();
        RowStack.Children.Clear();
        _rowTicket++;
        var special = _vm.Categories.Where(c => c.Key is "fav" or "continue" or "recent").ToList();
        foreach (var category in special)
        {
            var items = await _vm.QueryAsync(category);
            if (ticket != _rebuild) return;
            if (items.Count > 0) AddRow(category, items);
        }
        foreach (var category in _vm.Categories.Where(c => c.Category != null && c.Count > 0)) AddRow(category, null);
        PadRows();
        ShowList();
        _ = Dispatcher.BeginInvoke(() => { FillVisibleRows(); if (IsKeyboardFocusWithin || Keyboard.FocusedElement is Window) FocusDefault(); }, DispatcherPriority.Loaded);
    }

    /// <summary>Continue watching again, after a title was marked: the rest of the page stays as it was.</summary>
    private async Task RefreshContinueRowAsync()
    {
        var ticket = _rowTicket;
        var category = _vm!.Categories.FirstOrDefault(c => c.Key == "continue");
        if (category == null) return;
        var items = await _vm!.QueryAsync(category);
        if (ticket != _rowTicket) return; // the rows are being built afresh, with this in them
        var at = _rows.FindIndex(r => r.Category.Key == "continue");
        if (at >= 0) { RowStack.Children.Remove(_rows[at].Host); _rows.RemoveAt(at); }
        if (items.Count > 0)
        {
            AddRow(category, items);
            var row = _rows[^1];
            _rows.RemoveAt(_rows.Count - 1); _rows.Insert(0, row); // it leads the page
            RowStack.Children.Remove(row.Host); RowStack.Children.Insert(0, row.Host);
        }
        PadRows();
    }

    private void AddRow(CategoryItem category, List<VodItem>? items)
    {
        var posters = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 4, 40, 4) };
        // The title and the scrolling strip are made only when the row is near the screen: hundreds of categories laid out at once
        // took a fifth of a second every time the page was shown.
        var host = Tv.Column();
        host.Height = _size.RowHeight;
        var row = new Row { Category = category, Host = host, Posters = posters, Items = items };
        row.Build = () =>
        {
            row.Build = null;
            var scroll = new ScrollViewer
            {
                Content = posters, HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
                Focusable = false, Height = _size.Height + 12,
            };
            Tv.SidewaysWheel(scroll);
            // More titles as the end comes into view, however the row is being moved.
            scroll.ScrollChanged += (_, e) =>
            {
                if (e.HorizontalChange > 0 && e.HorizontalOffset + e.ViewportWidth > e.ExtentWidth - 600 && _rows.FirstOrDefault(r => r.Posters == posters) is { } here)
                    AddPosters(here, posters.Children.Count + 14);
            };
            var title = Tv.Text(category.Name.Length == 0 ? "Uncategorised" : category.Name, 14, FontWeights.SemiBold).With(margin: new Thickness(8, 0, 0, 0), height: 18);
            host.Children.Add(title);
            host.Children.Add(scroll);
        };
        _rows.Add(row);
        RowStack.Children.Add(host);
        if (items != null) { row.Build(); AddPosters(row, 14); }
    }

    private void AddPosters(Row row, int upTo)
    {
        if (row.Items == null) return;
        var loaded = row.Posters.Children.Count - (row.SeeAll != null && row.Posters.Children.Contains(row.SeeAll) ? 1 : 0); // the "See all" tile is not a title
        for (var i = loaded; i < Math.Min(upTo, row.Items.Count); i++)
        {
            var poster = Poster(row.Items[i]);
            var index = i;
            poster.GotKeyboardFocus += (_, _) =>
            {
                row.Current = index;
                AddPosters(row, index + 14);
                var at = _rows.IndexOf(row);
                // Only for the keyboard: under the pointer it would pull the row away before it could be clicked.
                if (!Tv.ByPointer && Mouse.LeftButton != MouseButtonState.Pressed)
                    Dispatcher.BeginInvoke(() => RowScroll.ScrollToVerticalOffset(at * _size.RowHeight), DispatcherPriority.Input);
                FillRows(at, at + 2);
            };
            poster.Margin = new Thickness(3, 0, 3, 0);
            row.Posters.Children.Add(poster);
        }
        SeeAllTile(row);
    }

    /// <summary>"See all" at the start of the row, opening the category as a grid.</summary>
    private void SeeAllTile(Row row)
    {
        if (row.Items == null || row.Items.Count == 0 || row.Category.Key is "continue" or "recent") return; // Continue Watching is short and is not a list to browse
        if (row.SeeAll == null)
        {
            var box = new Grid { Width = _size.Width, Height = _size.Height, Clip = new RectangleGeometry(new Rect(0, 0, _size.Width, _size.Height), 6, 6) };
            box.SetResourceReference(Panel.BackgroundProperty, "TvCard");
            box.Children.Add(Tv.Column(Tv.Icon(Icons.Chevron, 16).With(h: HorizontalAlignment.Center), Tv.Text("See all", 12, FontWeights.SemiBold).With(h: HorizontalAlignment.Center, margin: new Thickness(0, 8, 0, 0)))
                .With(v: VerticalAlignment.Center, h: HorizontalAlignment.Center));
            var tile = Tv.Button("TvFrame", box, () => Pick(row.Category));
            tile.VerticalAlignment = VerticalAlignment.Top;
            tile.Margin = new Thickness(3, 0, 3, 0);
            tile.ToolTip = "Show every title in " + row.Category.Name;
            row.SeeAll = tile;
        }
        // On the left, before the first title; it stays there as more posters are added after the others.
        if (!row.Posters.Children.Contains(row.SeeAll)) row.Posters.Children.Insert(0, row.SeeAll);
    }

    private readonly WheelPace _pace = new();
    private int _wheel; // part of a notch not yet used on the category list

    /// <summary>
    /// The wheel works wherever the pointer is on the page, not only over the list: it moves the posters a row at a time,
    /// at a steady pace (or a few categories a notch while the category list is open). Shift is left to move a row sideways.
    /// </summary>
    private void OnWheel(object sender, MouseWheelEventArgs e)
    {
        if (_vm == null || _vm.DetailOpen || Keyboard.Modifiers == ModifierKeys.Shift) return;
        e.Handled = true;
        if (Rail.Visibility == Visibility.Visible)
        {
            _wheel += e.Delta;
            var notches = _wheel / Mouse.MouseWheelDeltaForOneLine;
            if (notches == 0) return; // a touchpad sends a notch in small pieces
            _wheel -= notches * Mouse.MouseWheelDeltaForOneLine;
            RailScroll.ScrollToVerticalOffset(RailScroll.VerticalOffset - notches * 108);
            RailScroll.UpdateLayout();
            return;
        }
        var rows = _pace.Rows(e.Delta, Environment.TickCount64);
        if (rows == 0) return;
        var (list, step) = GridMode ? (GridScroll, PosterGrid.ItemHeight) : (RowScroll, _size.RowHeight);
        list.ScrollToVerticalOffset((Math.Round(list.VerticalOffset / step) - rows) * step);
        list.UpdateLayout(); // so that the next notch counts from here
    }

    private void PadRows() => RowStack.Margin = new Thickness(0, 0, 0, Math.Max(0, ActualHeight - ListArea.Margin.Top - _size.RowHeight));

    private void FillVisibleRows()
    {
        if (_rows.Count == 0) return;
        var first = (int)(RowScroll.VerticalOffset / _size.RowHeight);
        FillRows(first - 1, first + 4);
        TrimRows(first);
    }

    // Posters keep their pictures only near what is on screen: every row and page drawn stays in place, and hundreds of
    // decoded pictures were more than a gigabyte after scrolling down a long list.
    private void TrimRows(int first)
    {
        for (var i = 0; i < _rows.Count; i++)
            foreach (var poster in _rows[i].Posters.Children) Pictures(poster, i >= first - 4 && i <= first + 8);
    }

    private void TrimGrid()
    {
        var height = (double)PosterGrid.ItemHeight;
        if (!(height > 0)) return;
        var columns = Math.Max(1, _size.Columns);
        var from = ((int)(GridScroll.VerticalOffset / height) - 6) * columns;
        var to = ((int)((GridScroll.VerticalOffset + GridScroll.ViewportHeight) / height) + 7) * columns;
        for (var i = 0; i < PosterGrid.Children.Count; i++) Pictures(PosterGrid.Children[i], i >= from && i < to);
    }

    private static void Pictures(object poster, bool show)
    {
        if (poster is not Button { Content: Panel box }) return;
        foreach (var image in box.Children.OfType<LogoImage>())
            if (show) image.Wake(); else image.Rest();
    }

    private async void FillRows(int first, int last)
    {
        if (_vm == null) return;
        var ticket = _rowTicket;
        for (var i = Math.Max(0, first); i <= last && i < _rows.Count; i++)
        {
            var row = _rows[i];
            row.Build?.Invoke();
            if (row.Items != null || row.Loading) continue;
            row.Loading = true;
            var items = await _vm.CanShowAsync(row.Category) ? await _vm.QueryAsync(row.Category) : new List<VodItem>();
            if (ticket != _rowTicket) return;
            row.Items = items;
            if (items.Count == 0)
                row.Posters.Children.Add(Tv.Button("TvButton", "Locked — enter PIN", () => Pick(row.Category), new Thickness(8, 60, 0, 0)));
            else AddPosters(row, 14);
            if (i == 0) Introduce(items.FirstOrDefault());
        }
    }

    private Button Poster(VodItem item)
    {
        var box = new Grid { Width = _size.Width, Height = _size.Height, Clip = new RectangleGeometry(new Rect(0, 0, _size.Width, _size.Height), 6, 6) };
        box.SetResourceReference(Panel.BackgroundProperty, "TvCard");
        box.Children.Add(new TextBlock
        {
            Text = item.Name, FontSize = 11, FontWeight = FontWeights.Bold, TextWrapping = TextWrapping.Wrap, MaxHeight = 48,
            TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(7),
        });
        box.Children.Add(LogoImage.For(item.Poster, 240, Stretch.UniformToFill));
        if (item.Tmdb is > 0)
            box.Children.Add(new Border
            {
                Background = new SolidColorBrush(Color.FromArgb(0xC0, 0, 0, 0)), CornerRadius = new CornerRadius(4), Padding = new Thickness(4, 0, 4, 1),
                HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(4),
                Child = new TextBlock { Text = item.Tmdb.Value.ToString("0.0"), FontSize = 10.5, FontWeight = FontWeights.Bold, Foreground = Brushes.White },
            });
        if (item.Progress > 0)
        {
            var bar = new Grid { Height = 3, VerticalAlignment = VerticalAlignment.Bottom };
            bar.Children.Add(new Border { Background = new SolidColorBrush(Color.FromArgb(0x66, 255, 255, 255)) });
            var fill = new Border { HorizontalAlignment = HorizontalAlignment.Left, Width = _size.Width * item.Progress };
            fill.SetResourceReference(Border.BackgroundProperty, "TvAccent");
            bar.Children.Add(fill);
            box.Children.Add(bar);
        }
        var button = Tv.Button("TvFrame", box, () => _ = _vm!.OpenCommand.ExecuteAsync(item));
        button.Tag = item;
        button.VerticalAlignment = VerticalAlignment.Top;
        button.GotKeyboardFocus += (_, _) => { _lastPoster = button; Focused(item); };
        button.MouseRightButtonUp += (_, e) =>
        {
            e.Handled = true;
            TvMenu.Show(item.Name, new[]
            {
                new MenuEntry("Open", () => _ = _vm!.OpenCommand.ExecuteAsync(item)),
                new MenuEntry(item.IsFavourite ? "Remove from Favourites" : "Add to Favourites", () => _ = ToggleFavouriteAsync(item)),
                IsHidden(item) ? new MenuEntry("Show again", () => _ = SetHiddenAsync(item, false)) : new MenuEntry("Hide", () => _ = SetHiddenAsync(item, true)),
            });
        };
        // The menu key on a keyboard or remote opens the same menu as the right button.
        button.KeyDown += (_, e) =>
        {
            if (e.Key != Key.Apps) return;
            e.Handled = true;
            button.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, e.Timestamp, MouseButton.Right) { RoutedEvent = UIElement.MouseRightButtonUpEvent });
        };
        return button;
    }

    private static bool IsHidden(VodItem item) => item.Model is Movie m ? m.Hidden : ((Series)item.Model).Hidden;

    /// <summary>Takes the poster out of the grid and moves to the one that takes its place.</summary>
    private async Task SetHiddenAsync(VodItem item, bool hidden)
    {
        var at = -1;
        if (GridMode && PosterGrid.Children.OfType<Button>().FirstOrDefault(b => (b.Tag as VodItem)?.Id == item.Id) is { } poster)
        {
            at = PosterGrid.Children.IndexOf(poster);
            PosterGrid.Children.Remove(poster);
        }
        await _vm!.SetHiddenAsync(item, hidden);
        AfterHiding();
        if (at >= 0 && GridMode && PosterGrid.Children.Count > 0) Tv.FocusLater((FrameworkElement)PosterGrid.Children[Math.Min(at, PosterGrid.Children.Count - 1)]);
    }

    private async Task SetDetailHiddenAsync(bool hidden)
    {
        await _vm!.SetDetailHiddenAsync(hidden);
        AfterHiding();
    }

    /// <summary>The rows are drawn again without it; while a grid is up that waits, so that the focus stays in the grid.</summary>
    private void AfterHiding()
    {
        if (_picked != null && !_vm!.Categories.Any(c => c.Key == _picked.Key)) Pick(null); // the last hidden one was shown again
        if (GridMode) _rowsStale = true; else RebuildRowsOnce();
    }

    /// <summary>The Hidden category coming or going: the rows never show it, and drawing them again would move the focus.</summary>
    private static bool IsHiddenEntry(NotifyCollectionChangedEventArgs e) =>
        (e.NewItems ?? e.OldItems) is { Count: 1 } one && one[0] is CategoryItem { Key: "hidden" };

    private async Task ToggleFavouriteAsync(VodItem item)
    {
        await _vm!.ToggleFavouriteItemAsync(item);
        RebuildRowsOnce();
    }

    // ---- What is showing: rows, or the grid for one category or a search --------------------------------------------

    private bool GridMode => _picked != null || Search.Text.Trim().Length > 0;

    private void ShowList()
    {
        if (_vm == null) return;
        var grid = GridMode;
        RowScroll.Visibility = grid ? Visibility.Collapsed : Visibility.Visible;
        GridScroll.Visibility = grid ? Visibility.Visible : Visibility.Collapsed;
        if (!grid && _rowsStale) { _rowsStale = false; RebuildRowsOnce(); }
        ArrangePicture();
        BackPill.Visibility = _picked != null ? Visibility.Visible : Visibility.Collapsed;
        Empty.Text = _vm.NoContent ? $"There are no {Noun} in your playlists."
            : grid && _vm.Items.Count == 0 && !_vm.Loading ? _picked != null && _vm.EmptyText.Length > 0 ? _vm.EmptyText : "No matches" : "";
        if (grid) FillGrid();
        Introduce(grid ? _vm.Items.FirstOrDefault() : _rows.FirstOrDefault()?.Items?.FirstOrDefault());
    }

    private void OnItemsChanged(object? s, NotifyCollectionChangedEventArgs e)
    {
        if (_gridDirty) return;
        _gridDirty = true;
        Dispatcher.BeginInvoke(() => { _gridDirty = false; if (GridMode) ShowList(); }, DispatcherPriority.DataBind);
    }

    private void FillGrid()
    {
        var items = _vm!.Items;
        var same = PosterGrid.Children.Count <= items.Count && PosterGrid.Children.OfType<Button>().Select((b, i) => ReferenceEquals(b.Tag, items[i])).All(x => x);
        if (!same)
        {
            if (PosterGrid.IsKeyboardFocusWithin) _focusFirst = true; // the poster under the keyboard is about to go
            PosterGrid.Children.Clear();
            GridScroll.ScrollToTop();
        }
        for (var i = PosterGrid.Children.Count; i < items.Count; i++)
        {
            var poster = Poster(items[i]);
            var index = i;
            poster.HorizontalAlignment = HorizontalAlignment.Center;
            poster.GotKeyboardFocus += (_, _) => { if (index > _vm.Items.Count - 30 && _vm.CanShowMore) _vm.ShowMoreCommand.Execute(null); };
            PosterGrid.Children.Add(poster);
        }
        TrimGrid();
        if (!_focusFirst || PosterGrid.Children.Count == 0) return;
        _focusFirst = false;
        // Not if the user has moved somewhere else in the meantime.
        if (Keyboard.FocusedElement is not UIElement { IsVisible: true } now || now == CategoryPill || now is Window)
            Tv.FocusLater((FrameworkElement)PosterGrid.Children[0]);
    }

    /// <summary>The keyboard is waiting for posters that are still being read.</summary>
    private bool _focusFirst;

    // ---- Hero -------------------------------------------------------------------------------------------------------

/// <summary>The space above the posters describes the highlighted title; before there is one, the first.</summary>
    private void Introduce(VodItem? first)
    {
        if (first != null && Hero.Children.Count == 0) Focused(first);
    }

        private void Focused(VodItem item)
    {
        if (ReferenceEquals(item, _focused)) return;
        _focused = item;
        if (item.Model is Movie m) ShowHero(m.Name, TitleYear.Resolve(m.Year, m.Name), m.Rating, m.Genre, m.DurationSecs, m.Plot, m.Backdrop ?? m.Poster, item.Tmdb);
        else if (item.Model is Series s) ShowHero(s.Name, TitleYear.Resolve(s.Year, s.Name), s.Rating, s.Genre, null, s.Plot, s.Backdrop ?? s.Poster, item.Tmdb);
        _detailDelay.Stop(); _detailDelay.Start();
    }

    private string? _heroShown;

    private void ShowHero(string name, int? year, double? rating, string? genre, int? seconds, string? plot, string? backdrop, double? tmdb = null)
    {
        Hero.Children.Clear();
        AddHeading(Hero, name, year, rating, genre, seconds, plot, titleLines: 1, compact: true, tmdb: tmdb);
        BackdropImage.Address = backdrop;
        // The same title again (the grid's copy after the row's, say) is redrawn without a fade.
        var shown = name + "|" + backdrop;
        if (shown != _heroShown) { _heroShown = shown; Motion.Pulse(Hero); }
    }

    private static string? With(string? fact, string? playlist) => playlist == null ? fact : fact == null ? playlist : $"{fact} · {playlist}";

    private void AddHeading(Panel into, string name, int? year, double? rating, string? genre, int? seconds, string? plot, int titleLines, string? extra = null, bool compact = false, double? tmdb = null)
    {
        into.Children.Add(new TextBlock
        {
            // Above the posters it is kept small, to leave them the screen; a title's own page has room.
            Text = name, FontSize = compact ? 26 : 40, FontWeight = FontWeights.ExtraBold, LineHeight = compact ? 30 : 44, LineStackingStrategy = LineStackingStrategy.BlockLineHeight,
            TextWrapping = titleLines > 1 ? TextWrapping.Wrap : TextWrapping.NoWrap, MaxHeight = (compact ? 30 : 44) * titleLines, TextTrimming = TextTrimming.CharacterEllipsis,
        });
        var meta = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, compact ? 4 : 8, 0, 0)};
        // Facts separated by a dot with room either side, the rating as a small outlined tag: one cramped straight line read poorly.
        void Dot() { if (meta.Children.Count > 0) meta.Children.Add(Tv.Muted("·", 14, FontWeights.Bold).With(v: VerticalAlignment.Center, margin: new Thickness(9, 0, 9, 0))); }
        void Add(string text) { Dot(); meta.Children.Add(Tv.Text(text, 12.5, FontWeights.Medium).With(v: VerticalAlignment.Center)); }
        void Tag(string text)
        {
            Dot();
            var tag = new Border { BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(4), Padding = new Thickness(6, 1, 6, 1), VerticalAlignment = VerticalAlignment.Center, Child = Tv.Text(text, 12, FontWeights.SemiBold, "TvAccent") };
            tag.SetResourceReference(Border.BorderBrushProperty, "TvAccent");
            meta.Children.Add(tag);
        }
        if (year != null) Add(year.ToString()!);
        if (extra != null) Add(extra);
        if (seconds is > 0) Add(seconds >= 3600 ? $"{seconds / 3600}h {seconds % 3600 / 60}m" : $"{seconds / 60}m");
        if (tmdb is > 0) Tag($"TMDB {tmdb:0.0}");
        else if (rating is > 0) Tag($"★ {rating:0.0}");
        if (!string.IsNullOrWhiteSpace(genre)) Add(genre.Replace(", ", " · "));
        into.Children.Add(meta);
        if (!string.IsNullOrWhiteSpace(plot))
            into.Children.Add(new TextBlock
            {
                Text = plot, FontSize = compact ? 11.5 : 12.5, LineHeight = compact ? 16 : 18, LineStackingStrategy = LineStackingStrategy.BlockLineHeight, MaxHeight = compact ? 32 : 54,
                TextWrapping = TextWrapping.Wrap, TextTrimming = TextTrimming.CharacterEllipsis, Opacity = 0.84, Margin = new Thickness(0, compact ? 4 : 9, 0, 0),
            });
    }

    // ---- Detail -----------------------------------------------------------------------------------------------------

    private bool _detailQueued;

    private void ShowDetail()
    {
        Detail.Visibility = Visibility.Visible;
        Browse.Visibility = Visibility.Collapsed;
        (Window.GetWindow(this) as ShellWindow)?.ShowNav(false);
        QueueDetail();
    }

    private void HideDetail()
    {
        (_moreFor, _more) = (null, null);
        Detail.Visibility = Visibility.Collapsed;
        Browse.Visibility = Visibility.Visible;
        (Window.GetWindow(this) as ShellWindow)?.ShowNav(true);
        if (_focused != null) { var f = _focused; _focused = null; Focused(f); }
        if (_lastPoster != null && PresentationSource.FromVisual(_lastPoster) == null) { _lastPoster = null; FocusDefault(); } // its row was redrawn
        else Tv.FocusLater(_lastPoster);
    }

    private void QueueDetail()
    {
        if (_detailQueued) return;
        _detailQueued = true;
        Dispatcher.BeginInvoke(() => { _detailQueued = false; if (_vm!.DetailOpen) _ = BuildDetailAsync(); }, DispatcherPriority.Background);
    }

    private int _detailTicket;
    private (long Id, string Cast)? _moreFor; // the film whose cast or "More like this" row has been made
    private FrameworkElement? _more;     // and the row itself, kept while that page is open: rebuilt at every refresh, it blinked

    private async Task BuildDetailAsync()
    {
        var vm = _vm!;
        var item = vm.Selected;
        if (item == null) return;
        var ticket = ++_detailTicket;
        var watched = await vm.IsMovieWatchedAsync();
        if (ticket != _detailTicket) return;

        var film = vm.Movie != null && !vm.IsSeries;
        // Who is in it, or more of its category when nobody is named. Not until that is known, or one would flash up.
        var people = film ? vm.People : null;
        (long Id, string Cast) under = (item.Id, string.Join(",", people?.Select(p => p.Name + p.Photo) ?? []));
        if (people != null && _moreFor != under)
        {
            FrameworkElement? built = null;
            if (people.Count > 0) built = CastRow(people);
            else
            {
                var category = vm.CategoryOf(item);
                var more = category == null ? new() : (await vm.QueryAsync(category)).Where(x => x.Id != item.Id).Take(20).ToList();
                if (ticket != _detailTicket) return;
                if (more.Count > 0) built = MoreLikeThis(more);
            }
            (_moreFor, _more) = (under, built);
        }
        var block = people != null && _moreFor == under ? _more : null;
        var kept = block != null && DetailBottom.Children.Count == 1 && ReferenceEquals(DetailBottom.Children[0], block);

        var had = Detail.IsKeyboardFocusWithin;
        var focusedLabel = (Keyboard.FocusedElement as Button)?.Content as string;
        DetailHead.Children.Clear();
        _download = null;
        if (!kept) DetailBottom.Children.Clear();
        Button? primary = null;
        var buttons = _detailButtons = new WrapPanel { Orientation = Orientation.Horizontal };   // wider than the text above
        FitDetailButtons();
        Button Add(string label, Action click)
        {
            var b = Tv.Button("TvButton", label, click, new Thickness(0, 0, 8, 6));
            buttons.Children.Add(b);
            primary ??= b;
            return b;
        }
        var favourite = vm.DetailFavourite ? "★" : "☆";
        var favouriteTip = vm.DetailFavourite ? "Remove from favourites" : "Add to favourites";

        if (vm.Movie is { } m && !vm.IsSeries)
        {
            AddHeading(DetailHead, m.Name, TitleYear.Resolve(m.Year, m.Name), m.Rating, m.Genre, m.DurationSecs, m.Plot, titleLines: 2, extra: vm.DetailPlaylist, tmdb: vm.DetailScore);
            BackdropImage.Address = m.Backdrop ?? m.Poster;
            if (!string.IsNullOrWhiteSpace(m.Director)) DetailHead.Children.Add(Tv.Muted("Director: " + m.Director, 10.5).With(margin: new Thickness(0, 9, 0, 0)));
            var resume = vm.ResumeText.Length > 0;
            Add(resume ? "▶  " + vm.ResumeText : "▶  Play", () => _ = vm.PlayMovieCommand.ExecuteAsync(null));
            if (resume) Add("From start", () => _ = vm.PlayMovieFromStartCommand.ExecuteAsync(null));
            if (vm.Trailer != null) Add("Trailer", () => _ = vm.PlayTrailerCommand.ExecuteAsync(null));
            if (vm.CanRemoveFromContinue) Add("Remove from Continue Watching", () => _ = RemoveFromContinueAsync());
            if (!string.IsNullOrEmpty(m.StreamUrl)) FollowDownload(Add("", () => { }), m.ProviderId, DownloadTitle(m), m.StreamUrl, "Download");
            Add(favourite, () => _ = vm.ToggleFavouriteCommand.ExecuteAsync(null)).ToolTip = favouriteTip;
            Add(vm.DetailHidden ? "Show again" : "Hide", () => _ = SetDetailHiddenAsync(!vm.DetailHidden));
            var marking = Service<SettingsStore>().Current.MarkWatchedButtons;
            if (marking) Add(watched ? "✓  Watched" : "Mark watched", () => _ = MarkMovieAsync(!watched));
            DetailHead.Children.Add(buttons);

            if (block != null && !kept) DetailBottom.Children.Add(block);
        }
        else if (vm.Series is { } s)
        {
            var seasons = vm.Seasons.Count;
            AddHeading(DetailHead, s.Name, TitleYear.Resolve(s.Year, s.Name), s.Rating, s.Genre, null, s.Plot, titleLines: 2, extra: With(seasons == 0 ? null : seasons == 1 ? "1 season" : $"{seasons} seasons", vm.DetailPlaylist), tmdb: vm.DetailScore);
            BackdropImage.Address = s.Backdrop ?? s.Poster;
            var next = vm.NextEpisode;
            Add(next == null ? "▶  Play" : $"▶  {(next.Progress > 0 ? "Resume" : "Play")} S{next.Episode.Season} E{next.Episode.Number}", () => _ = vm.ContinueSeriesCommand.ExecuteAsync(null));
            if (vm.Trailer != null) Add("Trailer", () => _ = vm.PlayTrailerCommand.ExecuteAsync(null));
            if (vm.CanRemoveFromContinue) Add("Remove from Continue Watching", () => _ = RemoveFromContinueAsync());
            Add(favourite, () => _ = vm.ToggleFavouriteCommand.ExecuteAsync(null)).ToolTip = favouriteTip;
            Add(vm.DetailHidden ? "Show again" : "Hide", () => _ = SetDetailHiddenAsync(!vm.DetailHidden));
            if (next != null && Service<SettingsStore>().Current.MarkWatchedButtons) Add($"Mark E{next.Episode.Number} watched", () => _ = MarkEpisodeAsync(next));
            if (next != null) FollowDownload(Add("", () => { }), s.ProviderId, DownloadTitle(s, next.Episode), next.Episode.StreamUrl, $"Download E{next.Episode.Number}");
            DetailHead.Children.Add(buttons);

            if (vm.DetailLoading) DetailBottom.Children.Add(Tv.Muted("Loading episodes…", 12));
            else
            {
                var tabs = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 10) };
                foreach (var n in vm.Seasons)
                {
                    var season = n;
                    var tab = Tv.Button("TvPill", $"Season {n}", () => vm.Season = season, new Thickness(0, 0, 6, 0));
                    Tv.SetSelected(tab, n == vm.Season);
                    tab.GotKeyboardFocus += (_, _) => vm.Season = season;
                    tabs.Children.Add(tab);
                }
                DetailBottom.Children.Add(tabs);
                var episodes = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(-5, 0, 40, 0) };
                foreach (var e in vm.SeasonEpisodes) episodes.Children.Add(EpisodeCard(e, s.Backdrop));
                DetailBottom.Children.Add(new ScrollViewer { Content = episodes, HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false });
            }
        }

        // Keep the focus where it was through a refresh; otherwise it starts on Play.
        if (DetailBack.IsKeyboardFocused) return;
        if (kept && block.IsKeyboardFocusWithin) return; // still on a poster that was left where it was
        if (!had) Tv.FocusLater(primary);
        else
        {
            var again = buttons.Children.OfType<Button>().FirstOrDefault(b => (b.Content as string) == focusedLabel)
                ?? Tv.Descendant<Button>(DetailBottom, b => (b.Content as string) == focusedLabel);
            if (again != null) Tv.FocusLater(again);
            else _ = Dispatcher.BeginInvoke(() => (Tv.Descendant<Button>(DetailBottom, b => (b.Content as string) == focusedLabel) ?? primary)?.Focus(), DispatcherPriority.Loaded);
        }
    }

    /// <summary>Who is in the film: one row, as many as fit. Nothing to press, so no key has to reach it.</summary>
    private FrameworkElement CastRow(IReadOnlyList<CastMember> cast)
    {
        const double width = 84, face = 56, height = 100;
        // A second line would be out of sight, so whoever does not fit is left off.
        var people = new WrapPanel { Height = height, ClipToBounds = true, Margin = new Thickness(0, 10, 40, 4) };
        TextBlock Line(string text, double size, bool muted)
        {
            var line = muted ? Tv.Muted(text, size) : Tv.Text(text, size);
            line.TextAlignment = TextAlignment.Center; line.TextWrapping = TextWrapping.NoWrap; line.TextTrimming = TextTrimming.CharacterEllipsis;
            return line;
        }
        foreach (var member in cast)
        {
            var initials = Tv.Text(CastList.Initials(member.Name), 13, FontWeights.SemiBold);
            initials.HorizontalAlignment = HorizontalAlignment.Center; initials.VerticalAlignment = VerticalAlignment.Center;
            var circle = new Border { CornerRadius = new CornerRadius(face / 2), Child = initials };
            circle.SetResourceReference(Border.BackgroundProperty, "TvWash");
            var picture = new Grid { Width = face, Height = face, HorizontalAlignment = HorizontalAlignment.Center };
            picture.Children.Add(circle); // shows until the photo arrives, and stays if it never does
            if (member.Photo != null)
            {
                var photo = LogoImage.For(member.Photo, 185, Stretch.UniformToFill);
                photo.Width = face; photo.Height = face;
                photo.Clip = new EllipseGeometry(new Point(face / 2, face / 2), face / 2, face / 2);
                picture.Children.Add(photo);
            }
            var person = new StackPanel { Width = width, Height = height };
            person.Children.Add(picture);
            person.Children.Add(Line(member.Name, 11, false).With(margin: new Thickness(2, 6, 2, 0)));
            if (member.Role != null) person.Children.Add(Line(member.Role, 10, true).With(margin: new Thickness(2, 1, 2, 0)));
            people.Children.Add(person);
        }
        var block = new StackPanel();
        block.Children.Add(Tv.Text("Cast", 14, FontWeights.SemiBold));
        block.Children.Add(people);
        Motion.SetAppear(block, true);
        return block;
    }

    private FrameworkElement MoreLikeThis(List<VodItem> more)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(-8, 6, 40, 4) };
        foreach (var other in more) { var p = Poster(other); p.Margin = new Thickness(3, 4, 3, 4); row.Children.Add(p); }
        var block = new StackPanel();
        block.Children.Add(Tv.Text("More like this", 14, FontWeights.SemiBold));
        block.Children.Add(new ScrollViewer { Content = row, HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false });
        Motion.SetAppear(block, true); // it arrives after the page, so it fades in rather than popping
        return block;
    }

    private async Task MarkMovieAsync(bool watched)
    {
        await _vm!.SetMovieWatchedAsync(watched);
        QueueDetail();
    }

    private async Task RemoveFromContinueAsync()
    {
        await _vm!.RemoveFromContinueAsync();
        QueueDetail(); // the button goes; the focus falls back to Play
    }

    private async Task MarkEpisodeAsync(EpisodeItem episode)
    {
        await _vm!.MarkWatchedCommand.ExecuteAsync(episode);
        QueueDetail();
    }

    // ---- Downloads ---------------------------------------------------------------------------------------------------

    private static T Service<T>() where T : notnull => App.Services.GetRequiredService<T>();

    private Button? _download;
    private Func<string>? _downloadLabel;

    /// <summary>A button that follows one download: start it, watch it (press to cancel), then play the file.</summary>
    private void FollowDownload(Button button, long providerId, string title, string url, string tip)
    {
        var service = Service<DownloadService>();
        var path = service.PathFor(title, url);
        _download = button;
        button.ToolTip = tip; // the icon says what, the tip says which
        _downloadLabel = () => service.StateOf(path) switch
        {
            DownloadState.Done => "✓  Downloaded",
            DownloadState.Queued => "Waiting…",
            DownloadState.Active => service.Find(path) is { Total: > 0 } d ? $"Downloading {d.Done * 100 / d.Total}%" : "Downloading…",
            DownloadState.Failed => "Try download again",
            _ => "⤓",
        };
        button.Content = _downloadLabel();
        button.Click += (_, _) =>
        {
            switch (service.StateOf(path))
            {
                case DownloadState.Done:
                    _ = _vm!.PlayDownloadAsync(path, title);
                    break;
                case DownloadState.Queued or DownloadState.Active when service.Find(path) is { } running:
                    TvMenu.Show(title, new[] { new MenuEntry("Cancel download", () => service.Cancel(running)) });
                    break;
                default:
                    _ = service.AddAsync(providerId, title, url);
                    break;
            }
        };
    }

    private void DownloadsChanged()
    {
        if (_download != null && _downloadLabel != null) _download.Content = _downloadLabel();
    }

    private static string DownloadTitle(Movie m) => m.Year is int y && !m.Name.Contains(y.ToString()) ? $"{m.Name} ({y})" : m.Name;

    private static string DownloadTitle(Series s, Episode e) =>
        $"{s.Name} S{e.Season:00}E{e.Number:00}" + (string.IsNullOrWhiteSpace(e.Title) ? "" : " " + e.Title);

    private Button EpisodeCard(EpisodeItem e, string? fallback)
    {
        var thumb = new Grid { Width = 210, Height = 118, Clip = new RectangleGeometry(new Rect(0, 0, 210, 118), 6, 6) };
        thumb.SetResourceReference(Panel.BackgroundProperty, "TvCard");
        thumb.Children.Add(LogoImage.For(e.Thumb ?? fallback, 420, Stretch.UniformToFill));
        Border Chip(string text, HorizontalAlignment h, VerticalAlignment v)
        {
            var label = Tv.Text(text, 9, FontWeights.Bold);
            label.Foreground = Brushes.White; // on a dark chip over the picture, whatever the theme
            return new Border
            {
                Background = new SolidColorBrush(Color.FromArgb(0x99, 0, 0, 0)), CornerRadius = new CornerRadius(3), Padding = new Thickness(5, 1, 5, 2),
                Margin = new Thickness(7), HorizontalAlignment = h, VerticalAlignment = v, Child = label,
            };
        }
        thumb.Children.Add(Chip("E" + e.Episode.Number, HorizontalAlignment.Left, VerticalAlignment.Bottom));
        if (e.Duration.Length > 0) thumb.Children.Add(Chip(e.Duration, HorizontalAlignment.Right, VerticalAlignment.Bottom));
        if (e.Watched) thumb.Children.Add(Chip("✓", HorizontalAlignment.Right, VerticalAlignment.Top));
        if (e.Progress > 0)
        {
            var fill = new Border { Height = 3, Width = 210 * e.Progress, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Bottom };
            fill.SetResourceReference(Border.BackgroundProperty, "TvAccent");
            thumb.Children.Add(fill);
        }
        var button = Tv.Button("TvFrame", thumb, () => _ = _vm!.PlayEpisodeCommand.ExecuteAsync(e));
        button.MouseRightButtonUp += (_, args) =>
        {
            args.Handled = true;
            var entries = new List<MenuEntry>
            {
                new MenuEntry("Play", () => _ = _vm!.PlayEpisodeCommand.ExecuteAsync(e)),
                new MenuEntry("Download", () => { if (_vm!.Series is { } series) _ = Service<DownloadService>().AddAsync(series.ProviderId, DownloadTitle(series, e.Episode), e.Episode.StreamUrl); }),
            };
            if (Service<SettingsStore>().Current.MarkWatchedButtons) entries.Insert(1, new MenuEntry(e.Watched ? "Mark unwatched" : "Mark watched", () => _ = MarkEpisodeAsync(e)));
            TvMenu.Show($"Season {e.Episode.Season} · Episode {e.Episode.Number}", entries.ToArray());
        };
        var title = Tv.Text(e.Title, 12, FontWeights.SemiBold).With(margin: new Thickness(5, 6, 0, 2), width: 210);
        var plot = new TextBlock { Text = e.Plot ?? "", FontSize = 9.5, LineHeight = 13, LineStackingStrategy = LineStackingStrategy.BlockLineHeight, MaxHeight = 26, Width = 210, TextWrapping = TextWrapping.Wrap, TextTrimming = TextTrimming.CharacterEllipsis, Opacity = 0.62, Margin = new Thickness(5, 0, 0, 0) };
        var card = Tv.Column(button, title, plot);
        card.Width = 224;
        var holder = new Button { Content = card, Focusable = false };
        holder.Template = new ControlTemplate(typeof(Button)) { VisualTree = new FrameworkElementFactory(typeof(ContentPresenter)) };
        return holder;
    }

    // ---- Category rail ------------------------------------------------------------------------------------------------

    private void OpenRail()
    {
        if (_vm == null) return;
        RailItems.Children.Clear();
        if (_vm.PlaylistOptions.Count > 0) RailItems.Children.Add(PlaylistDropDown());
        Button? current = null;
        void Add(string label, int count, CategoryItem? category)
        {
            var row = new DockPanel();
            if (count > 0)
            {
                var n = Tv.Text(count.ToString(), 11, opacity: 0.65).With(v: VerticalAlignment.Center, margin: new Thickness(8, 0, 0, 0));
                DockPanel.SetDock(n, Dock.Right);
                row.Children.Add(n);
            }
            if (category?.Category?.ParentalLock == true)
            {
                var padlock = Tv.Text("🔒", 11).With(v: VerticalAlignment.Center, margin: new Thickness(8, 0, 0, 0));
                DockPanel.SetDock(padlock, Dock.Right);
                row.Children.Add(padlock);
            }
            var text = Tv.Text(label, 14);
            row.Children.Add(text);
            var button = Tv.Button("TvItem", row, () => { Pick(category); CloseRail(); });
            button.Tag = category;
            if (category?.Key == _picked?.Key) { current = button; button.SetResourceReference(BackgroundProperty, "TvWash"); }
            if (category?.Category != null)
            {
                void Menu()
                {
                    var entries = new List<MenuEntry>
                    {
                        new("Rename category", () => _ = RenameAsync(category, text)),
                        new("Hide category", () => _ = HideAsync(category, button)),
                    };
                    if (Service<ParentalService>().Enabled) entries.Add(new(category.Category.ParentalLock ? "Unlock category" : "Lock category", () => _ = LockAsync(category)));
                    TvMenu.Show(category.Name, entries);
                }
                button.MouseRightButtonUp += (_, e) => { e.Handled = true; Menu(); };
                button.KeyDown += (_, e) => { if (e.Key is Key.Apps or Key.Delete) { e.Handled = true; Menu(); } };
            }
            RailItems.Children.Add(button);
        }
        Add("All", 0, null);
        foreach (var c in _vm.Categories.Where(c => c.Key != "all")) Add(c.Name.Length == 0 ? "Uncategorised" : c.Name, c.Count, c);
        Rail.Visibility = Visibility.Visible;
        (Window.GetWindow(this) as ShellWindow)?.ShowNav(false);
        Tv.FocusLater(current ?? RailItems.Children.OfType<Button>().FirstOrDefault());
    }

    private void Pick(CategoryItem? category)
    {
        if (_vm == null) return;
        _picked = category;
        ShowCategory(category?.Name ?? AllName);
        SearchHint.Text = $"Search {category?.Name ?? AllName}…";
        PosterGrid.Children.Clear();
        _vm.SelectedCategory = category ?? _vm.Categories.FirstOrDefault(c => c.Key == "all");
        ShowList();
    }

    /// <summary>"Playlist: All playlists" at the top of the list: all of them together, or one.</summary>
    private Button PlaylistDropDown()
    {
        var button = Tv.Button("TvPill", Tv.Text(PlaylistPick.Label(_vm!.PlaylistOptions), 13), () => TvMenu.Show("Playlist",
        _vm!.PlaylistOptions.Select(o => new MenuEntry((o.Chosen ? "✓  " : "") + o.Name, () => _ = ShowPlaylistAsync(o.Id))).ToList()));
        button.Tag = "playlist"; // found by the screenshot aid
        return button;
    }

    private async Task ShowPlaylistAsync(long? id)
    {
        await _vm!.ShowPlaylistAsync(id);
        Pick(null); // the category that was open may be another playlist's
        OpenRail();
    }

    private async Task LockAsync(CategoryItem category)
    {
        await _vm!.ToggleCategoryLockAsync(category);
        OpenRail(); // shows the padlock
    }

    private async Task RenameAsync(CategoryItem category, TextBlock label)
    {
        var before = category.Name;
        await _vm!.RenameCategoryAsync(category);
        if (category.Name == before) return;
        label.Text = category.Name;
        if (_picked?.Key == category.Key) Pick(category); // the headings carry the name too
        else if (_picked == null) Pick(null);
    }

    private async Task HideAsync(CategoryItem category, Button line)
    {
        var open = _picked?.Key == category.Key;
        await _vm!.HideCategoryAsync(category);
        if (open) Pick(null); // what was on screen has just been hidden
        var at = RailItems.Children.IndexOf(line);
        if (at < 0) return;
        RailItems.Children.RemoveAt(at);
        Tv.FocusLater(RailItems.Children.OfType<Button>().ElementAtOrDefault(at) ?? RailItems.Children.OfType<Button>().LastOrDefault());
    }

    private void CloseRail()
    {
        Rail.Visibility = Visibility.Collapsed;
        (Window.GetWindow(this) as ShellWindow)?.ShowNav(true);
        Dispatcher.BeginInvoke(FocusDefault, DispatcherPriority.Loaded);
    }

    // ---- Keys -----------------------------------------------------------------------------------------------------------

    public void CloseCategories() { if (Rail.Visibility == Visibility.Visible) CloseRail(); }

    public bool HandleKey(Key key, ModifierKeys mods)
    {
        if (Rail.Visibility == Visibility.Visible)
        {
            if (key == Key.Right) { CloseRail(); return true; }
            if (key != Key.Left) return false;
            (Window.GetWindow(this) as ShellWindow)?.LeftOfPage();
            return true;
        }
        // An arrow with nothing highlighted (what was, has gone) starts again at the first poster.
        if (Detail.Visibility != Visibility.Visible && key is Key.Left or Key.Right or Key.Up or Key.Down
            && (Keyboard.FocusedElement is not UIElement { IsVisible: true } || Keyboard.FocusedElement is Window))
        {
            FocusDefault();
            return true;
        }
        if (Detail.Visibility == Visibility.Visible || Keyboard.FocusedElement is not Button { Tag: VodItem } poster) return false;

        if (GridMode)
        {
            var at = PosterGrid.Children.IndexOf(poster);
            if (key == Key.Left && at >= 0 && at % _size.Columns == 0) { OpenRail(); return true; }
            if (key == Key.Up && at >= 0 && at < _size.Columns) { Search.Focus(); return true; }
            return false;
        }

        var r = _rows.FindIndex(x => x.Posters.Children.Contains(poster));
        if (r < 0) return false;
        var row = _rows[r];
        var i = row.Posters.Children.IndexOf(poster);
        switch (key)
        {
            case Key.Left when i == 0: OpenRail(); return true;
            case Key.Right when i == row.Posters.Children.Count - 1: return true;
            case Key.Up when r == 0: Search.Focus(); return true;
            case Key.Up: FocusRow(r - 1); return true;
            case Key.Down: FocusRow(r + 1); return true;
        }
        return false;
    }

    private void FocusRow(int index)
    {
        if (index < 0 || index >= _rows.Count) return;
        var row = _rows[index];
        var posters = row.Posters.Children.OfType<Button>().Where(b => b != row.SeeAll).ToList(); // the "See all" tile is not a title
        if (posters.Count > 0) { posters[Math.Min(row.Current, posters.Count - 1)].Focus(); return; }
        FillRows(index, index + 1);
        RowScroll.ScrollToVerticalOffset(index * _size.RowHeight);
    }

    public bool HandleBack()
    {
        if (Rail.Visibility == Visibility.Visible) { CloseRail(); return true; }
        if (_vm?.DetailOpen == true) { _vm.CloseDetailCommand.Execute(null); return true; }
        if (Search.Text.Length > 0) { Search.Text = ""; FocusDefault(); return true; }
        if (_picked != null) { Pick(null); Dispatcher.BeginInvoke(FocusDefault, DispatcherPriority.Loaded); return true; }
        return false;
    }

    public void FocusDefault()
    {
        if (_vm?.DetailOpen == true) return;
        var target = GridMode
            ? PosterGrid.Children.OfType<Button>().FirstOrDefault()
            : _rows.SelectMany(r => r.Posters.Children.OfType<Button>().Where(b => b != r.SeeAll)).FirstOrDefault();
        if (target != null) target.Focus();
        else { _focusFirst = GridMode; CategoryPill.Focus(); }
    }

    public void Debug(string what)
    {
        switch (what)
        {
            case "rail": OpenRail(); break;
            case "flick": for (var n = 0; n < 8; n++) Tv.TurnWheel(this, -Mouse.MouseWheelDeltaForOneLine); break;
            case var w when w.StartsWith("byid="): _ = _vm!.OpenByIdAsync(long.Parse(w[5..])); break;
            case "playmovie": _ = _vm!.PlayMovieCommand.ExecuteAsync(null); break;
            case "resumelast": _ = _vm!.ResumeLastAsync(); break;
            // as the pointer would, on the second poster of the second row
            case "hover": if (_rows.Count > 1 && _rows[1].Posters.Children.Count > 1) Tv.PointAt((UIElement)_rows[1].Posters.Children[1]); break;
            case "drag": if (_rows.Count > 0 && _rows[0].Posters.Children.Count > 0) DragScroll.Nudge(_rows[0].Posters.Children[0], -900, 0); break;
            case "wheel": if (_rows.Count > 0 && _rows[0].Posters.Children.Count > 0) Tv.TurnWheel((UIElement)_rows[0].Posters.Children[0], -360); break;
            case "sort": ShowSortMenu(); break;
            // the first real category in the list, as a click on it would
            case "railpick": RailItems.Children.OfType<Button>().FirstOrDefault(b => b.Tag is CategoryItem { Category: not null })?.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent)); break;
            case "backpill": BackPill.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent)); break;
            case "detailback": DetailBack.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent)); break;
            case var w when w.StartsWith("size="): _vm!.SetPosterSize(Enum.Parse<PosterSize>(w[5..], true)); ApplySize(); break;
            case "grid" when _vm != null: Pick(_vm.Categories.FirstOrDefault(c => c.Category != null)); break;
            case "open" when _focused != null: _ = _vm!.OpenCommand.ExecuteAsync(_focused); break;
            case "focus": FocusDefault(); break;
            case "download": _download?.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent)); break;
        }
    }
}
