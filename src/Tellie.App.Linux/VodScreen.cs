using System.Collections.Specialized;
using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Microsoft.Extensions.DependencyInjection;
using Tellie.Core.Vod;
using Tellie.App.Controls;
using Tellie.App.Infrastructure;
using Tellie.App.Services;
using Tellie.App.ViewModels;
using Tellie.Core.Input;
using Tellie.Core.Models;
using Tellie.Core.Settings;

namespace Tellie.App.Linux;

/// <summary>Movies and Series: artwork, the focused title, a row of posters per category, and the detail screen. As <c>VodView</c> on Windows.</summary>
public sealed class VodScreen : Panel, ITvPage
{
    private readonly VodViewModel _vm;
    private readonly IServiceProvider? _services;
    private PosterLayout _size = PosterLayout.For(PosterSize.Large);
    private PosterSize _sizeShown = PosterSize.Large;
    private VodSort _sortShown;
    private CategoryItem? _picked;                 // a category chosen from the rail; null = rows of all of them
    private readonly List<Row> _rows = new();
    private int _rowTicket, _rebuild, _detailTicket;
    private (long Id, string Cast)? _moreFor; // the film whose cast or "More like this" row has been made
    private Control? _more;   // and the row itself, kept while that page is open: rebuilt at every refresh, it blinked
    private bool _gridDirty, _detailQueued, _focusFirst;
    private readonly DispatcherTimer _detailDelay = new() { Interval = TimeSpan.FromMilliseconds(500) };
    private VodItem? _focused;
    private Button? _lastPoster;
    private bool _rowsStale;
    private readonly WheelPace _pace = new();

    private readonly Panel _backdrop = new() { Width = 700, Height = 410, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top };
    private readonly Border _backdropImage = new();
    private string? _backdropShown;
    private readonly Panel _browse = new(), _detail = new() { IsVisible = false }, _rail = new() { IsVisible = false };
    // A film or an episode that was backed out of plays on top right, as live TV does in the guide.
    private readonly Panel _preview = new() { Width = 320, Height = 180, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Background = Brushes.Transparent, Cursor = new Cursor(StandardCursorType.Hand), IsVisible = false };
    private readonly TextBlock _previewKind = new() { FontSize = 10, FontWeight = FontWeight.SemiBold, Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Center };
    private PlaybackService? _playback;
    private readonly Button _sizePill, _sortPill, _categoryPill, _resumePill, _backPill, _detailBack;
    private readonly StackPanel _pills;
    private Border? _pictureSide, _pictureBottom;
    private Control? _pictureShade;
    private IBrush? _sideFade, _bottomFade;
    private readonly TextBox _search = new() { FontSize = 13, CornerRadius = new CornerRadius(13), Padding = new Thickness(28, 2, 10, 2), VerticalContentAlignment = VerticalAlignment.Center };
    private readonly TextBlock _searchHint = Tv.Muted("", 13);
    private readonly StackPanel _hero = new() { Width = 410, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(50, 92, 0, 0) };
    private readonly Panel _listArea = new() { Margin = new Thickness(42, 188, 0, 0), ClipToBounds = true };
    private readonly ScrollViewer _rowScroll, _gridScroll, _railScroll;
    private readonly StackPanel _rowStack = new();
    private readonly WrapPanel _posterGrid = new() { ItemWidth = 124, ItemHeight = 189, Width = 868, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 4, 0, 20) };
    private readonly TextBlock _empty = Tv.Muted("", 15);
    private readonly StackPanel _detailHead = new() { Width = 430, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(50, 55, 0, 0) };
    private readonly StackPanel _detailBottom = new() { VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(50, 0, 0, 16) };
    private readonly StackPanel _railItems = new();

    private Button? _download;
    private Func<string>? _downloadLabel;

    private sealed class Row
    {
        public required CategoryItem Category;
        public required StackPanel Host;
        public required StackPanel Posters;
        public List<VodItem>? Items;
        public bool Loading;
        public Button? SeeAll;   // the first tile, which opens the whole category
        public int Current;
        public Action? Build;     // makes the row's title and strip; null once made
    }

    private static ScrollViewer Scroller(Control content, bool sideways = false) => new()
    {
        Content = content, Focusable = false,
        HorizontalScrollBarVisibility = sideways ? ScrollBarVisibility.Hidden : ScrollBarVisibility.Disabled,
        VerticalScrollBarVisibility = sideways ? ScrollBarVisibility.Disabled : ScrollBarVisibility.Hidden,
    };

    public VodScreen(VodViewModel vm, IServiceProvider? services = null)
    {
        _vm = vm; _services = services;
        // No fill of its own: the app's background shows, as behind the guide, and the artwork fades to see-through over it.
        _backdrop.OpacityMask = Fade(false, (0, 0), (0.15, 0.22), (0.8, 0.6), (1, 1));
        var art = new Panel { OpacityMask = Fade(true, (1, 0.45), (0.4, 0.75), (0, 1)), Children = { _backdropImage } };
        _backdrop.Children.Add(art);
        _backdrop.ClipToBounds = true;
        Children.Add(_backdrop);
        BuildPreview();

        Button Pill(Action click, Thickness margin)
        {
            var b = Tv.Button("item", "", click);
            b.CornerRadius = new CornerRadius(10); b.Padding = new Thickness(8, 3); b.Margin = margin; b.FontSize = 11; b.FontWeight = FontWeight.Medium;
            b.Classes.Add("wash");
            return b;
        }
        _sizePill = Pill(ShowSizeMenu, new Thickness(4, 0, 16, 0));
        _sortPill = Pill(ShowSortMenu, new Thickness(4, 0, 16, 0));
        _categoryPill = Pill(OpenRail, new Thickness(4, 0, 0, 0));
        TextBlock Label(string text) => Tv.Muted(text, 11).With(v: VerticalAlignment.Center);
        var pills = Tv.Row(Label("Size"), _sizePill, Label("Sort"), _sortPill, Label("Category"), _categoryPill);
        pills.HorizontalAlignment = HorizontalAlignment.Right; pills.VerticalAlignment = VerticalAlignment.Top; pills.Margin = new Thickness(0, 66, 50, 0);
        _browse.Children.Add(pills);
        _pills = pills;

        _resumePill = Tv.Button("resume", "", () => _ = _vm.ResumeLastAsync());
        _resumePill.Padding = new Thickness(12, 5); _resumePill.Margin = new Thickness(0, 104, 50, 0); _resumePill.MaxWidth = 360; _resumePill.IsVisible = false;
        _resumePill.HorizontalAlignment = HorizontalAlignment.Right; _resumePill.VerticalAlignment = VerticalAlignment.Top;
        _resumePill.FontSize = 12; _resumePill.FontWeight = FontWeight.Bold;
        _browse.Children.Add(_resumePill);

        _backPill = BackButton(() => { _search.Text = ""; Pick(null); Dispatcher.UIThread.Post(FocusDefault, DispatcherPriority.Background); });
        _backPill.Margin = new Thickness(0, 0, 8, 0); _backPill.IsVisible = false;
        ToolTip.SetTip(_backPill, "Back to all categories");
        _search.Classes.Add("tvfield");
        var glass = Tv.Icon(Icons.Search, 12).With(h: HorizontalAlignment.Left, margin: new Thickness(12, 0, 0, 0));
        glass.Bind(Avalonia.Controls.Shapes.Shape.FillProperty, glass.GetResourceObservable("TvMuted"));
        glass.IsHitTestVisible = false;
        _searchHint.VerticalAlignment = VerticalAlignment.Center; _searchHint.Margin = new Thickness(33, 0, 0, 0); _searchHint.IsHitTestVisible = false;
        var box = new Panel { Width = 300, Height = 26, Children = { _search, glass, _searchHint } };
        var top = Tv.Row(_backPill, box);
        top.HorizontalAlignment = HorizontalAlignment.Left; top.VerticalAlignment = VerticalAlignment.Top; top.Margin = new Thickness(50, 60, 0, 0);
        _browse.Children.Add(top);
        _browse.Children.Add(_hero);

        _rowScroll = Scroller(_rowStack);
        _gridScroll = Scroller(_posterGrid);
        _gridScroll.IsVisible = false;
        // The next page of titles as the end comes near: the wheel and dragging move no focus to ask for it.
        _gridScroll.ScrollChanged += (_, _) =>
        {
            TrimGrid();
            if (!_gridDirty && _gridScroll.Offset.Y > 0 && _gridScroll.Offset.Y + _gridScroll.Viewport.Height > _gridScroll.Extent.Height - 600 && _vm!.CanShowMore)
                _vm.ShowMoreCommand.Execute(null);
        };
        _empty.Margin = new Thickness(8, 4, 0, 0); _empty.HorizontalAlignment = HorizontalAlignment.Left; _empty.VerticalAlignment = VerticalAlignment.Top; _empty.IsHitTestVisible = false;
        _listArea.Children.Add(_rowScroll); _listArea.Children.Add(_gridScroll); _listArea.Children.Add(_empty);
        _browse.Children.Add(_listArea);
        Children.Add(_browse);

        _detailBack = BackButton(() => HandleBack());
        _detailBack.Margin = new Thickness(50, 18, 0, 0); _detailBack.HorizontalAlignment = HorizontalAlignment.Left; _detailBack.VerticalAlignment = VerticalAlignment.Top;
        _detail.Children.Add(_detailBack); _detail.Children.Add(_detailHead); _detail.Children.Add(_detailBottom);
        Children.Add(_detail);

        var shade = new Border { Background = new SolidColorBrush(Color.Parse("#33000000")) };
        shade.PointerPressed += (_, _) => CloseRail();
        var panel = new Border { Width = 260, HorizontalAlignment = HorizontalAlignment.Left, Padding = new Thickness(20, 35) };
        panel.Brush(Border.BackgroundProperty, "TvPanel");
        var dock = new DockPanel();
        var head = Tv.Muted("CATEGORIES", 12, FontWeight.SemiBold).With(margin: new Thickness(0, 0, 0, 2));
        var drag = Tv.Muted("Hold and drag to reorder", 10).With(margin: new Thickness(0, 0, 0, 10));
        DockPanel.SetDock(head, Dock.Top); DockPanel.SetDock(drag, Dock.Top);
        _railScroll = Scroller(_railItems);
        dock.Children.Add(head); dock.Children.Add(drag); dock.Children.Add(_railScroll);
        panel.Child = dock;
        _rail.Children.Add(shade); _rail.Children.Add(panel);
        Children.Add(_rail);

        _search.TextChanged += (_, _) =>
        {
            _searchHint.IsVisible = string.IsNullOrEmpty(_search.Text);
            _vm.Filter = _search.Text ?? "";
            ShowList();
        };
        _search.KeyDown += (_, e) => { if (e.Key == Key.Down) { FocusDefault(); e.Handled = true; } };
        _rowScroll.ScrollChanged += (_, _) => FillVisibleRows();
        AddHandler(PointerWheelChangedEvent, OnWheel, RoutingStrategies.Tunnel);
        HoldReorder.Attach(_railItems,
            line => (line as Button)?.Tag is CategoryItem { Category: { } c } ? c.ProviderId.ToString() : null,
            () => _ = _vm.ReorderCategoriesAsync(_railItems.Children.OfType<Button>().Select(b => b.Tag).OfType<CategoryItem>().Where(c => c.Category != null).ToList()));
        SizeChanged += (_, _) => { ArrangePicture(); PadRows(); FillVisibleRows(); };
        _detailDelay.Tick += async (_, _) =>
        {
            _detailDelay.Stop();
            if (_focused?.Model is not Movie m) return;
            var item = _focused;
            var full = await _vm.DetailAsync(m);
            if (ReferenceEquals(item, _focused)) ShowHero(full.Name, TitleYear.Resolve(full.Year, full.Name), full.Rating, full.Genre, full.DurationSecs, full.Plot, full.Backdrop ?? full.Poster, item.Tmdb);
        };

        var downloads = Service<DownloadService>();
        AttachedToVisualTree += (_, _) =>
        {
            _ = _vm.RefreshProgressAsync(); // something may have been watched since
            ApplySort(); ApplySize();       // either may have been changed on the other tab or in Settings
            if (downloads != null) downloads.Changed += DownloadsChanged;
        };
        DetachedFromVisualTree += (_, _) => { if (downloads != null) downloads.Changed -= DownloadsChanged; };

        _sortShown = vm.SortOrder;
        _sortPill.Content = SortName(vm.SortOrder);
        _sizePill.Content = _sizeShown.ToString();
        vm.ContinueChanged += () => _ = RefreshContinueRowAsync();
        vm.Categories.CollectionChanged += (_, e) => { if (!IsHiddenEntry(e)) Dispatcher.UIThread.Post(RebuildRowsOnce, DispatcherPriority.Background); };
        vm.Items.CollectionChanged += OnItemsChanged;
        vm.PropertyChanged += (_, e) => Ui.Post(() => OnVmChanged(e));
        _searchHint.Text = $"Search {AllName}…";
        ShowCategory(AllName);
        ShowResume();
        ApplySize();
        RebuildRowsOnce();
    }

    /// <summary>The artwork behind the title, cropped from the top as on Windows.</summary>
    private async void Backdrop(string? address)
    {
        _backdropShown = address;
        _backdropImage.Background = null;
        if (string.IsNullOrWhiteSpace(address)) return;
        var image = await LogoCache.LoadAsync(address, 1280);
        Ui.Post(() =>
        {
            if (image != null && _backdropShown == address)
                _backdropImage.Background = new ImageBrush(image) { Stretch = Stretch.UniformToFill, AlignmentX = AlignmentX.Left, AlignmentY = AlignmentY.Top };
        });
    }

    private T Service<T>() where T : class => (_services ?? App.Services)?.GetService<T>()!;

    private Button BackButton(Action click)
    {
        var b = Tv.Button("item", "◀ Back", click);
        b.CornerRadius = new CornerRadius(13); b.Height = 26; b.Padding = new Thickness(12, 0); b.FontSize = 12; b.FontWeight = FontWeight.Bold;
        b.VerticalContentAlignment = VerticalAlignment.Center;
        b.Classes.Add("wash");
        return b;
    }

    private MainWindow? Window => TopLevel.GetTopLevel(this) as MainWindow;
    private object? Focus_ => TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement();

    /// <summary>An opacity mask running across or down, from (how solid, how far along) pairs.</summary>
    private static LinearGradientBrush Fade(bool down, params (double Alpha, double At)[] stops)
    {
        var b = new LinearGradientBrush { StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative), EndPoint = new RelativePoint(down ? 0 : 1, down ? 1 : 0, RelativeUnit.Relative) };
        foreach (var (alpha, at) in stops) b.GradientStops.Add(new GradientStop(Color.FromArgb((byte)(alpha * 255), 0, 0, 0), at));
        return b;
    }

    public static string SortName(VodSort sort) => sort switch
    {
        VodSort.Az => "A–Z", VodSort.Added => "Newest added", VodSort.Year => "Newest release", VodSort.Rating => "Top rated", _ => "Provider order",
    };

    private void ShowSortMenu() =>
        TvMenu.Show("Sort by", new[] { VodSort.Playlist, VodSort.Added, VodSort.Year, VodSort.Rating, VodSort.Az }
            .Select(s => new MenuEntry(SortName(s), () => { _vm.SetSort(s); ApplySort(); }, Ticked: s == _vm.SortOrder, Current: s == _vm.SortOrder)).ToList());

    private void ApplySort()
    {
        if (_vm.SortOrder == _sortShown) return;
        _sortShown = _vm.SortOrder;
        _sortPill.Content = SortName(_sortShown);
        _vm.Resort();
        RebuildRowsOnce();
    }

    private void ShowSizeMenu() =>
        TvMenu.Show("Poster size", Enum.GetValues<PosterSize>()
            .Select(s => new MenuEntry(s.ToString(), () => { _vm.SetPosterSize(s); ApplySize(); }, Ticked: s == _vm.PosterSize, Current: s == _vm.PosterSize)).ToList());

    private void ApplySize()
    {
        if (_vm.PosterSize == _sizeShown) return;
        _sizeShown = _vm.PosterSize;
        _size = PosterLayout.For(_sizeShown);
        _sizePill.Content = _sizeShown.ToString();
        (_posterGrid.ItemWidth, _posterGrid.ItemHeight, _posterGrid.Width) = (_size.CellWidth, _size.CellHeight, _size.Columns * _size.CellWidth);
        _posterGrid.Children.Clear();
        RebuildRowsOnce();
    }

    /// <summary>A long name is cut short, so the pills stay clear of the search box.</summary>
    private void ShowCategory(string name) => _categoryPill.Content = new TextBlock { Text = "◀ " + name, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 150 };

    private string Noun => _vm.IsSeries ? "series" : "movies";
    private string AllName => _vm.IsSeries ? "All Series" : "All Movies";

    private void OnVmChanged(PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(VodViewModel.DetailOpen): if (_vm.DetailOpen) ShowDetail(); else HideDetail(); ShowPreviewBadge(); ArrangePicture(); break;
            case nameof(VodViewModel.DetailLoading) or nameof(VodViewModel.Movie) or nameof(VodViewModel.People) or nameof(VodViewModel.Trailer) or nameof(VodViewModel.Season) or nameof(VodViewModel.ResumeText) or nameof(VodViewModel.DetailFavourite):
                if (_vm.DetailOpen) QueueDetail(); break;
            case nameof(VodViewModel.NoContent): ShowList(); break;
            case nameof(VodViewModel.ResumeLabel): ShowResume(); break;
            case nameof(VodViewModel.Filter): if ((_search.Text ?? "") != _vm.Filter) _search.Text = _vm.Filter; break;
        }
    }

    private void ShowResume()
    {
        var label = _vm.ResumeLabel ?? "";
        _resumePill.Content = new TextBlock { Text = label, TextTrimming = TextTrimming.CharacterEllipsis };
        ToolTip.SetTip(_resumePill, label);
        _resumePill.IsVisible = label.Length > 0 && _playback?.IsOnDemand != true; // it would lie over the picture of what is playing
    }

    internal bool PreviewShown => _preview.IsVisible;
    internal bool PictureShown => _preview.IsVisible && _pictureSide?.IsVisible == true;
    internal bool CoverShown => _backdrop.IsVisible;
    internal Control PreviewBox => _preview;
    internal Control Pills => _pills;
    internal Panel DetailBottom => _detailBottom;
    internal Panel DetailHead => _detailHead;
    internal bool PreviewBadgeShown => _previewBadge?.IsVisible == true;
    internal VodViewModel ViewModel => _vm;
    private Border? _previewBadge;

    private void BuildPreview()
    {
        _playback = Service<PlaybackService>();
        if (_playback == null || Service<Tellie.Playback.PlayerService>() is not { } engine) return;

        var right = new RelativePoint(1, 0, RelativeUnit.Relative);
        _bottomFade = LiveScreen.Fade(new RelativePoint(0, 1, RelativeUnit.Relative), Tellie.Core.Video.SoftRamp.Foot, 1, 1, 0);
        _sideFade = LiveScreen.Fade(right, 0, Tellie.Core.Video.SoftRamp.Side, 0, 1);
        var bottom = _pictureBottom = new Border { Child = new VideoImage(engine), OpacityMask = _bottomFade };
        var side = _pictureSide = new Border { Child = bottom, OpacityMask = _sideFade };
        var shade = _pictureShade = new Avalonia.Controls.Shapes.Rectangle { Height = 96, VerticalAlignment = VerticalAlignment.Top, IsHitTestVisible = false, OpacityMask = LiveScreen.Fade(right, 0, Tellie.Core.Video.SoftRamp.Side, 0, 1) };
        shade.Brush(Avalonia.Controls.Shapes.Shape.FillProperty, "TvTopShade");

        var icon = new Avalonia.Controls.Shapes.Path { Width = 8, Height = 8, Stretch = Stretch.Uniform, Fill = Brushes.White, Data = Geometry.Parse(Icons.Stop) };
        var stop = new Border { Width = 18, Height = 14, Margin = new Thickness(5, 0, -3, 0), Background = Brushes.Transparent, VerticalAlignment = VerticalAlignment.Center, Child = icon };
        ToolTip.SetTip(stop, "Stop");
        stop.PointerReleased += (_, e) => { e.Handled = true; _playback.Stop(); }; // handled: the picture below opens full screen
        var badge = _previewBadge = new Border
        {
            HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 100, 30, 0),
            CornerRadius = new CornerRadius(10), Padding = new Thickness(7, 3), Background = new SolidColorBrush(Color.Parse("#99000000")), Child = Tv.Row(_previewKind, stop),
        };
        _preview.Children.Add(side); _preview.Children.Add(shade); _preview.Children.Add(badge);
        _preview.PointerReleased += (_, e) => { if (!e.Handled) Service<IPlayerHost>()?.ShowFull(); };
        Children.Add(_preview);

        void Changed(NowPlaying? now) => Ui.Post(ShowPlaying);
        AttachedToVisualTree += (_, _) => { _playback.NowPlayingChanged += Changed; ShowPlaying(); };
        DetachedFromVisualTree += (_, _) => _playback.NowPlayingChanged -= Changed;
    }

    /// <summary>MOVIE and Stop on the picture, for a title's page only: elsewhere the menu has them, where the keys reach.</summary>
    private void ShowPreviewBadge() { if (_previewBadge != null) _previewBadge.IsVisible = _vm.DetailOpen; }

    /// <summary>The picture top right while a film or an episode plays on; the rows then start below it.</summary>
    private void ShowPlaying()
    {
        var playing = _playback?.IsOnDemand == true;
        _preview.IsVisible = playing;
        ShowPreviewBadge();
        ArrangePicture();
        ShowResume();
        PadRows();
        FillVisibleRows();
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
        var settings = Service<SettingsStore>()?.Current;
        var playing = _playback?.IsOnDemand == true;
        var card = settings?.ModernLayout == true;
        // A title's own page keeps its cover art, and what plays on is only heard, unless Settings asks for the video there.
        var cover = playing && _vm.DetailOpen && settings?.TitlePageVideo != true;
        var picture = playing && !cover;
        _backdrop.IsVisible = !picture;
        _preview.Background = cover ? null : Brushes.Transparent; // over the art only the badge takes a click
        _previewKind.Text = (_playback?.Current?.Kind == PlaybackKind.Movie ? "MOVIE" : "SERIES") + (cover ? "  ·  Full screen" : "");
        // In the normal view it is Live TV's picture, in the same place, among the posters and on a title's own page alike.
        var (width, height) = card ? PictureCard.Size(settings!.GuideRows, Bounds.Height) : (PictureCard.FlushWidth, PictureCard.FlushHeight);
        var onTitle = !card && _vm.DetailOpen;
        _preview.Width = width;
        _preview.Height = height;
        if (_pictureShade != null) _pictureShade.Height = 96;
        _preview.Margin = card ? new Thickness(0, PictureCard.Top, PictureCard.Right, 0) : new Thickness(0);
        _preview.Clip = card ? new RectangleGeometry(new Rect(0, 0, width, height), PictureCard.Corner, PictureCard.Corner) : null;
        if (_pictureSide != null)
        {
            _pictureSide.OpacityMask = card ? null : _sideFade;
            _pictureBottom!.OpacityMask = card ? null : _bottomFade;
            // The tabs and the window's buttons run across the flush picture.
            _pictureShade!.IsVisible = !card && !cover;
            _pictureSide.IsVisible = !cover;
        }
        if (_previewBadge != null) _previewBadge.Margin = card ? new Thickness(0, 9, 9, 0) : new Thickness(0, 52, 45, 0);

        // The box is solid, so what stood over the faded picture moves below it.
        var boxed = playing && card;
        var under = PictureCard.Top + height;
        // Over the faded picture they were in its way: while it plays they sit on the left, between the text and the first row.
        var beside = playing && !card;
        _pills.HorizontalAlignment = beside ? HorizontalAlignment.Left : HorizontalAlignment.Right;
        _pills.Margin = boxed ? new Thickness(0, under + PictureCard.PillsGap, PictureCard.Right, 0)
            : beside ? new Thickness(50, PictureCard.PillsBesideTop, 0, 0) : new Thickness(0, 66, 50, 0);
        _hero.Width = boxed && Bounds.Width > 0 ? Math.Clamp(Bounds.Width - width - PictureCard.Right - 24 - 16, 360, 410) : 410;
        _buttonRoom = Bounds.Width <= 0 || !picture ? double.PositiveInfinity
            : boxed ? Bounds.Width - width - PictureCard.Right : onTitle ? Bounds.Width - width : double.PositiveInfinity;
        FitDetailButtons();
        // Otherwise the first heading lies over the picture's faded foot. A grid has no heading to share the line with the buttons.
        _listArea.Margin = new Thickness(42, !playing ? 188 : boxed ? PictureCard.ListTop(height) : PictureCard.VodListTop, 0, 0);
    }

    /// <summary>The Hidden category coming or going: the rows never show it, and drawing them again would move the focus.</summary>
    private static bool IsHiddenEntry(NotifyCollectionChangedEventArgs e) =>
        (e.NewItems ?? e.OldItems) is { Count: 1 } one && one[0] is CategoryItem { Key: "hidden" };

    // ---- Rows of posters -----------------------------------------------------------------------------------------

    private async void RebuildRowsOnce()
    {
        var ticket = ++_rebuild;
        if (ticket > 1) await Task.Delay(60); // later builds gather the changes made in quick succession
        if (ticket != _rebuild) return;

        _rows.Clear();
        _rowStack.Children.Clear();
        _rowTicket++;
        foreach (var category in _vm.Categories.Where(c => c.Key is "fav" or "continue" or "recent").ToList())
        {
            var items = await _vm.QueryAsync(category);
            if (ticket != _rebuild) return;
            if (items.Count > 0) AddRow(category, items);
        }
        foreach (var category in _vm.Categories.Where(c => c.Category != null && c.Count > 0)) AddRow(category, null);
        PadRows();
        ShowList();
        Dispatcher.UIThread.Post(() =>
        {
            FillVisibleRows();
            if (IsVisible && this.IsAttachedToVisualTree() && (Tv.HasFocusWithin(this) || Focus_ == null)) FocusDefault();
        }, DispatcherPriority.Background);
    }

    /// <summary>Continue watching again, after a title was marked: the rest of the page stays as it was.</summary>
    private async Task RefreshContinueRowAsync()
    {
        var ticket = _rowTicket;
        var category = _vm.Categories.FirstOrDefault(c => c.Key == "continue");
        if (category == null) return;
        var items = await _vm.QueryAsync(category);
        if (ticket != _rowTicket) return; // the rows are being built afresh, with this in them
        var at = _rows.FindIndex(r => r.Category.Key == "continue");
        if (at >= 0) { _rowStack.Children.Remove(_rows[at].Host); _rows.RemoveAt(at); }
        if (items.Count > 0)
        {
            AddRow(category, items);
            var row = _rows[^1];
            _rows.RemoveAt(_rows.Count - 1); _rows.Insert(0, row); // it leads the page
            _rowStack.Children.Remove(row.Host); _rowStack.Children.Insert(0, row.Host);
        }
        PadRows();
    }

    private void AddRow(CategoryItem category, List<VodItem>? items)
    {
        var posters = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 4, 40, 4) };
        // The title and the scrolling strip are made only when the row is near the screen.
        var host = Tv.Column();
        host.Height = _size.RowHeight;
        var row = new Row { Category = category, Host = host, Posters = posters, Items = items };
        row.Build = () =>
        {
            row.Build = null;
            var scroll = Scroller(posters, sideways: true);
            scroll.Height = _size.Height + 12;
            // More titles as the end comes into view, however the row is being moved.
            scroll.ScrollChanged += (_, e) =>
            {
                if (e.OffsetDelta.X > 0 && scroll.Offset.X + scroll.Viewport.Width > scroll.Extent.Width - 600) AddPosters(row, posters.Children.Count + 14);
            };
            var title = Tv.Text(category.Name.Length == 0 ? "Uncategorised" : category.Name, 14, FontWeight.SemiBold).With(margin: new Thickness(8, 0, 0, 0), height: 18);
            host.Children.Add(title);
            host.Children.Add(scroll);
        };
        _rows.Add(row);
        _rowStack.Children.Add(host);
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
            poster.GotFocus += (_, e) =>
            {
                row.Current = index;
                AddPosters(row, index + 14);
                var at = _rows.IndexOf(row);
                // Only for the keyboard: under the pointer it would pull the row away before it could be clicked.
                if (e.NavigationMethod == NavigationMethod.Directional)
                    Dispatcher.UIThread.Post(() => { _rowScroll.Offset = new Vector(0, at * _size.RowHeight); poster.BringIntoView(); }, DispatcherPriority.Background);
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
        if (row.Items == null || row.Items.Count == 0 || row.Category.Key is "continue" or "recent") return;
        if (row.SeeAll == null)
        {
            var box = new Border { Width = _size.Width, Height = _size.Height, CornerRadius = new CornerRadius(6) };
            box.Brush(Border.BackgroundProperty, "TvCard");
            var inner = Tv.Column(Tv.Icon(Icons.Chevron, 16).With(h: HorizontalAlignment.Center), Tv.Text("See all", 12, FontWeight.SemiBold).With(h: HorizontalAlignment.Center, margin: new Thickness(0, 8, 0, 0)));
            inner.VerticalAlignment = VerticalAlignment.Center; inner.HorizontalAlignment = HorizontalAlignment.Center;
            box.Child = inner;
            var tile = Tv.Button("frame", box, () => Pick(row.Category));
            tile.VerticalAlignment = VerticalAlignment.Top;
            tile.Margin = new Thickness(3, 0, 3, 0);
            ToolTip.SetTip(tile, "Show every title in " + row.Category.Name);
            row.SeeAll = tile;
        }
        if (!row.Posters.Children.Contains(row.SeeAll)) row.Posters.Children.Insert(0, row.SeeAll);
    }

    /// <summary>The wheel works wherever the pointer is on the page: it moves the posters a row at a time. Shift moves a row sideways.</summary>
    private void OnWheel(object? sender, PointerWheelEventArgs e)
    {
        if (_vm.DetailOpen) return;
        if (e.KeyModifiers == KeyModifiers.Shift) return;
        if (e.Delta.Y == 0) return;
        e.Handled = true;
        if (_rail.IsVisible) { _railScroll.Offset = new Vector(0, Math.Max(0, _railScroll.Offset.Y - e.Delta.Y * 108)); return; }
        var rows = _pace.Rows((int)Math.Round(e.Delta.Y * 120), Environment.TickCount64);
        if (rows == 0) return;
        var (list, step) = GridMode ? (_gridScroll, _posterGrid.ItemHeight) : (_rowScroll, _size.RowHeight);
        list.Offset = new Vector(0, Math.Max(0, (Math.Round(list.Offset.Y / step) - rows) * step));
    }

    private void PadRows() => _rowStack.Margin = new Thickness(0, 0, 0, Math.Max(0, Bounds.Height - _listArea.Margin.Top - _size.RowHeight));

    private void FillVisibleRows()
    {
        if (_rows.Count == 0) return;
        var first = (int)(_rowScroll.Offset.Y / _size.RowHeight);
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
        var height = (double)_posterGrid.ItemHeight;
        if (!(height > 0)) return;
        var columns = Math.Max(1, _size.Columns);
        var from = ((int)(_gridScroll.Offset.Y / height) - 6) * columns;
        var to = ((int)((_gridScroll.Offset.Y + _gridScroll.Viewport.Height) / height) + 7) * columns;
        for (var i = 0; i < _posterGrid.Children.Count; i++) Pictures(_posterGrid.Children[i], i >= from && i < to);
    }

    private static void Pictures(Control poster, bool show)
    {
        if (poster is not Button { Content: Border { Child: Panel box } }) return;
        foreach (var image in box.Children.OfType<LogoImage>())
            if (show) image.Wake(); else image.Rest();
    }

    private async void FillRows(int first, int last)
    {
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
                row.Posters.Children.Add(Tv.Button("btn", "Locked — enter PIN", () => Pick(row.Category), new Thickness(8, 60, 0, 0)));
            else AddPosters(row, 14);
            if (i == 0) Introduce(items.FirstOrDefault());
        }
    }

    private Button Poster(VodItem item)
    {
        var box = new Panel { Width = _size.Width, Height = _size.Height };
        box.Brush(Panel.BackgroundProperty, "TvCard");
        box.Children.Add(new TextBlock
        {
            Text = item.Name, FontSize = 11, FontWeight = FontWeight.Bold, TextWrapping = TextWrapping.Wrap, MaxHeight = 48,
            TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(7),
        });
        box.Children.Add(LogoImage.For(item.Poster, 240, Stretch.UniformToFill));
        if (item.Tmdb is > 0)
            box.Children.Add(new Border
            {
                Background = new SolidColorBrush(Color.FromArgb(0xC0, 0, 0, 0)), CornerRadius = new CornerRadius(4), Padding = new Thickness(4, 0, 4, 1),
                HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(4),
                Child = new TextBlock { Text = item.Tmdb.Value.ToString("0.0"), FontSize = 10.5, FontWeight = FontWeight.Bold, Foreground = Brushes.White },
            });
        if (item.Progress > 0)
        {
            var bar = new Panel { Height = 3, VerticalAlignment = VerticalAlignment.Bottom };
            bar.Children.Add(new Border { Background = new SolidColorBrush(Color.FromArgb(0x66, 255, 255, 255)) });
            var fill = new Border { HorizontalAlignment = HorizontalAlignment.Left, Width = _size.Width * item.Progress };
            fill.Brush(Border.BackgroundProperty, "TvAccent");
            bar.Children.Add(fill);
            box.Children.Add(bar);
        }
        var button = Tv.Button("frame", new Border { CornerRadius = new CornerRadius(6), ClipToBounds = true, Child = box }, () => _ = _vm.OpenCommand.ExecuteAsync(item));
        button.Tag = item;
        button.VerticalAlignment = VerticalAlignment.Top;
        button.GotFocus += (_, _) => { _lastPoster = button; Focused(item); };
        button.PointerReleased += (_, e) =>
        {
            if (e.InitialPressMouseButton != MouseButton.Right) return;
            e.Handled = true;
            PosterMenu(item);
        };
        button.KeyDown += (_, e) => { if (e.Key == Key.Apps) { e.Handled = true; PosterMenu(item); } };
        return button;
    }

    private void PosterMenu(VodItem item) => TvMenu.Show(item.Name, new[]
    {
        new MenuEntry("Open", () => _ = _vm.OpenCommand.ExecuteAsync(item)),
        new MenuEntry(item.IsFavourite ? "Remove from Favourites" : "Add to Favourites", () => _ = ToggleFavouriteAsync(item)),
        IsHidden(item) ? new MenuEntry("Show again", () => _ = SetHiddenAsync(item, false)) : new MenuEntry("Hide", () => _ = SetHiddenAsync(item, true)),
    });

    private static bool IsHidden(VodItem item) => item.Model is Movie m ? m.Hidden : ((Series)item.Model).Hidden;

    /// <summary>Takes the poster out of the grid and moves to the one that takes its place.</summary>
    private async Task SetHiddenAsync(VodItem item, bool hidden)
    {
        var at = -1;
        if (GridMode && _posterGrid.Children.OfType<Button>().FirstOrDefault(b => (b.Tag as VodItem)?.Id == item.Id) is { } poster)
        {
            at = _posterGrid.Children.IndexOf(poster);
            _posterGrid.Children.Remove(poster);
        }
        await _vm.SetHiddenAsync(item, hidden);
        AfterHiding();
        if (at >= 0 && GridMode && _posterGrid.Children.Count > 0) Tv.FocusLater((Control)_posterGrid.Children[Math.Min(at, _posterGrid.Children.Count - 1)]);
    }

    private async Task SetDetailHiddenAsync(bool hidden)
    {
        await _vm.SetDetailHiddenAsync(hidden);
        AfterHiding();
    }

    /// <summary>The rows are drawn again without it; while a grid is up that waits, so that the focus stays in the grid.</summary>
    private void AfterHiding()
    {
        if (_picked != null && !_vm.Categories.Any(c => c.Key == _picked.Key)) Pick(null); // the last hidden one was shown again
        if (GridMode) _rowsStale = true; else RebuildRowsOnce();
    }

    private async Task ToggleFavouriteAsync(VodItem item)
    {
        await _vm.ToggleFavouriteItemAsync(item);
        RebuildRowsOnce();
    }

    // ---- What is showing: rows, or the grid for one category or a search --------------------------------------------

    private bool GridMode => _picked != null || (_search.Text ?? "").Trim().Length > 0;

    private void ShowList()
    {
        var grid = GridMode;
        _rowScroll.IsVisible = !grid;
        _gridScroll.IsVisible = grid;
        if (!grid && _rowsStale) { _rowsStale = false; RebuildRowsOnce(); }
        ArrangePicture();
        _backPill.IsVisible = _picked != null;
        _empty.Text = _vm.NoContent ? $"There are no {Noun} in your playlists."
            : grid && _vm.Items.Count == 0 && !_vm.Loading ? _picked != null && _vm.EmptyText.Length > 0 ? _vm.EmptyText : "No matches" : "";
        if (grid) FillGrid();
        Introduce(grid ? _vm.Items.FirstOrDefault() : _rows.FirstOrDefault()?.Items?.FirstOrDefault());
    }

    private void OnItemsChanged(object? s, NotifyCollectionChangedEventArgs e)
    {
        if (_gridDirty) return;
        _gridDirty = true;
        Dispatcher.UIThread.Post(() => { _gridDirty = false; if (GridMode) ShowList(); }, DispatcherPriority.Background);
    }

    private void FillGrid()
    {
        var items = _vm.Items;
        var same = _posterGrid.Children.Count <= items.Count && _posterGrid.Children.OfType<Button>().Select((b, i) => ReferenceEquals(b.Tag, items[i])).All(x => x);
        if (!same)
        {
            if (Tv.HasFocusWithin(_posterGrid)) _focusFirst = true; // the poster under the keyboard is about to go
            _posterGrid.Children.Clear();
            _gridScroll.Offset = default;
        }
        for (var i = _posterGrid.Children.Count; i < items.Count; i++)
        {
            var poster = Poster(items[i]);
            var index = i;
            poster.HorizontalAlignment = HorizontalAlignment.Center;
            poster.GotFocus += (_, _) => { if (index > _vm.Items.Count - 30 && _vm.CanShowMore) _vm.ShowMoreCommand.Execute(null); };
            _posterGrid.Children.Add(poster);
        }
        TrimGrid();
        if (!_focusFirst || _posterGrid.Children.Count == 0) return;
        _focusFirst = false;
        // Not if the user has moved somewhere else in the meantime.
        if (Focus_ is not Control { IsEffectivelyVisible: true } now || now == _categoryPill) Tv.FocusLater((Control)_posterGrid.Children[0]);
    }

    // ---- Hero -------------------------------------------------------------------------------------------------------

    /// <summary>The space above the posters describes the highlighted title; before there is one, the first.</summary>
    private void Introduce(VodItem? first) { if (first != null && _hero.Children.Count == 0) Focused(first); }

    private void Focused(VodItem item)
    {
        if (ReferenceEquals(item, _focused)) return;
        _focused = item;
        if (item.Model is Movie m) ShowHero(m.Name, TitleYear.Resolve(m.Year, m.Name), m.Rating, m.Genre, m.DurationSecs, m.Plot, m.Backdrop ?? m.Poster, item.Tmdb);
        else if (item.Model is Series s) ShowHero(s.Name, TitleYear.Resolve(s.Year, s.Name), s.Rating, s.Genre, null, s.Plot, s.Backdrop ?? s.Poster, item.Tmdb);
        _detailDelay.Stop(); _detailDelay.Start();
    }

    private void ShowHero(string name, int? year, double? rating, string? genre, int? seconds, string? plot, string? backdrop, double? tmdb = null)
    {
        _hero.Children.Clear();
        AddHeading(_hero, name, year, rating, genre, seconds, plot, titleLines: 1, compact: true, tmdb: tmdb);
        Backdrop(backdrop);
    }

    private static string? With(string? fact, string? playlist) => playlist == null ? fact : fact == null ? playlist : $"{fact} · {playlist}";

    private static void AddHeading(Panel into, string name, int? year, double? rating, string? genre, int? seconds, string? plot, int titleLines, string? extra = null, bool compact = false, double? tmdb = null)
    {
        into.Children.Add(new TextBlock
        {
            // Above the posters it is kept small, to leave them the screen; a title's own page has room.
            Text = name, FontSize = compact ? 26 : 40, FontWeight = FontWeight.ExtraBold, LineHeight = compact ? 30 : 44,
            TextWrapping = titleLines > 1 ? TextWrapping.Wrap : TextWrapping.NoWrap, MaxLines = titleLines, TextTrimming = TextTrimming.CharacterEllipsis,
        });
        var meta = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, compact ? 4 : 8, 0, 0) };
        void Dot() { if (meta.Children.Count > 0) meta.Children.Add(Tv.Muted("·", 14, FontWeight.Bold).With(v: VerticalAlignment.Center, margin: new Thickness(9, 0))); }
        void Add(string text) { Dot(); meta.Children.Add(Tv.Text(text, 12.5, FontWeight.Medium).With(v: VerticalAlignment.Center)); }
        void Tag(string text)
        {
            Dot();
            var tag = new Border { BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(4), Padding = new Thickness(6, 1), VerticalAlignment = VerticalAlignment.Center, Child = Tv.Text(text, 12, FontWeight.SemiBold, "TvAccent") };
            tag.Brush(Border.BorderBrushProperty, "TvAccent");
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
                Text = plot, FontSize = compact ? 11.5 : 12.5, LineHeight = compact ? 16 : 18, MaxLines = compact ? 2 : 3,
                TextWrapping = TextWrapping.Wrap, TextTrimming = TextTrimming.CharacterEllipsis, Opacity = 0.84, Margin = new Thickness(0, compact ? 4 : 9, 0, 0),
            });
    }

    // ---- Detail -----------------------------------------------------------------------------------------------------

    private void ShowDetail()
    {
        _detail.IsVisible = true;
        _browse.IsVisible = false;
        Window?.ShowNav(false);
        QueueDetail();
    }

    private void HideDetail()
    {
        (_moreFor, _more) = (null, null);
        _detail.IsVisible = false;
        _browse.IsVisible = true;
        _detailHead.Children.Clear(); _detailBottom.Children.Clear(); _download = null;
        Window?.ShowNav(true);
        if (_focused != null) { var f = _focused; _focused = null; Focused(f); }
        if (_lastPoster != null && TopLevel.GetTopLevel(_lastPoster) == null) { _lastPoster = null; FocusDefault(); } // its row was redrawn
        else Tv.FocusLater(_lastPoster);
    }

    private void QueueDetail()
    {
        if (_detailQueued) return;
        _detailQueued = true;
        Dispatcher.UIThread.Post(() => { _detailQueued = false; if (_vm.DetailOpen) _ = BuildDetailAsync(); }, DispatcherPriority.Background);
    }

    private async Task BuildDetailAsync()
    {
        var item = _vm.Selected;
        if (item == null) return;
        var ticket = ++_detailTicket;
        var watched = await _vm.IsMovieWatchedAsync();
        if (ticket != _detailTicket) return;

        var film = _vm.Movie != null && !_vm.IsSeries;
        // Who is in it, or more of its category when nobody is named. Not until that is known, or one would flash up.
        var people = film ? _vm.People : null;
        (long Id, string Cast) under = (item.Id, string.Join(",", people?.Select(p => p.Name + p.Photo) ?? []));
        if (people != null && _moreFor != under)
        {
            Control? built = null;
            if (people.Count > 0) built = CastRow(people);
            else
            {
                var category = _vm.CategoryOf(item);
                var more = category == null ? new() : (await _vm.QueryAsync(category)).Where(x => x.Id != item.Id).Take(20).ToList();
                if (ticket != _detailTicket) return;
                if (more.Count > 0) built = MoreLikeThis(more);
            }
            (_moreFor, _more) = (under, built);
        }
        var block = people != null && _moreFor == under ? _more : null;
        var kept = block != null && _detailBottom.Children.Count == 1 && ReferenceEquals(_detailBottom.Children[0], block);

        var had = Tv.HasFocusWithin(_detail);
        var focusedLabel = (Focus_ as Button)?.Content as string;
        _detailHead.Children.Clear();
        _download = null;
        if (!kept) _detailBottom.Children.Clear();
        Button? primary = null;
        var buttons = _detailButtons = new WrapPanel { Orientation = Orientation.Horizontal };   // wider than the text above
        FitDetailButtons();
        Button Add(string label, Action click)
        {
            var b = Tv.Button("btn", label, click, new Thickness(0, 0, 8, 6));
            buttons.Children.Add(b);
            primary ??= b;
            return b;
        }
        var favourite = _vm.DetailFavourite ? "★" : "☆";
        var favouriteTip = _vm.DetailFavourite ? "Remove from favourites" : "Add to favourites";

        if (_vm.Movie is { } m && !_vm.IsSeries)
        {
            AddHeading(_detailHead, m.Name, TitleYear.Resolve(m.Year, m.Name), m.Rating, m.Genre, m.DurationSecs, m.Plot, titleLines: 2, extra: _vm.DetailPlaylist, tmdb: _vm.DetailScore);
            Backdrop(m.Backdrop ?? m.Poster);
            if (!string.IsNullOrWhiteSpace(m.Director)) _detailHead.Children.Add(Tv.Muted("Director: " + m.Director, 10.5).With(margin: new Thickness(0, 9, 0, 0)));
            var resume = _vm.ResumeText.Length > 0;
            Add(resume ? "▶  " + _vm.ResumeText : "▶  Play", () => _ = _vm.PlayMovieCommand.ExecuteAsync(null));
            if (resume) Add("From start", () => _ = _vm.PlayMovieFromStartCommand.ExecuteAsync(null));
            if (_vm.Trailer != null) Add("Trailer", () => _ = _vm.PlayTrailerCommand.ExecuteAsync(null));
            if (_vm.CanRemoveFromContinue) Add("Remove from Continue Watching", () => _ = RemoveFromContinueAsync());
            if (!string.IsNullOrEmpty(m.StreamUrl)) FollowDownload(Add("", () => { }), m.ProviderId, DownloadTitle(m), m.StreamUrl, "Download");
            ToolTip.SetTip(Add(favourite, () => _ = _vm.ToggleFavouriteCommand.ExecuteAsync(null)), favouriteTip);
            Add(_vm.DetailHidden ? "Show again" : "Hide", () => _ = SetDetailHiddenAsync(!_vm.DetailHidden));
            var marking = Service<SettingsStore>()?.Current.MarkWatchedButtons == true;
            if (marking) Add(watched ? "✓  Watched" : "Mark watched", () => _ = MarkMovieAsync(!watched));
            _detailHead.Children.Add(buttons);

            if (block != null && !kept) _detailBottom.Children.Add(block);
        }
        else if (_vm.Series is { } s)
        {
            var seasons = _vm.Seasons.Count;
            AddHeading(_detailHead, s.Name, TitleYear.Resolve(s.Year, s.Name), s.Rating, s.Genre, null, s.Plot, titleLines: 2, extra: With(seasons == 0 ? null : seasons == 1 ? "1 season" : $"{seasons} seasons", _vm.DetailPlaylist), tmdb: _vm.DetailScore);
            Backdrop(s.Backdrop ?? s.Poster);
            var next = _vm.NextEpisode;
            Add(next == null ? "▶  Play" : $"▶  {(next.Progress > 0 ? "Resume" : "Play")} S{next.Episode.Season} E{next.Episode.Number}", () => _ = _vm.ContinueSeriesCommand.ExecuteAsync(null));
            if (_vm.Trailer != null) Add("Trailer", () => _ = _vm.PlayTrailerCommand.ExecuteAsync(null));
            if (_vm.CanRemoveFromContinue) Add("Remove from Continue Watching", () => _ = RemoveFromContinueAsync());
            ToolTip.SetTip(Add(favourite, () => _ = _vm.ToggleFavouriteCommand.ExecuteAsync(null)), favouriteTip);
            Add(_vm.DetailHidden ? "Show again" : "Hide", () => _ = SetDetailHiddenAsync(!_vm.DetailHidden));
            if (next != null && Service<SettingsStore>()?.Current.MarkWatchedButtons == true) Add($"Mark E{next.Episode.Number} watched", () => _ = MarkEpisodeAsync(next));
            if (next != null) FollowDownload(Add("", () => { }), s.ProviderId, DownloadTitle(s, next.Episode), next.Episode.StreamUrl, $"Download E{next.Episode.Number}");
            _detailHead.Children.Add(buttons);

            if (_vm.DetailLoading) _detailBottom.Children.Add(Tv.Muted("Loading episodes…", 12));
            else
            {
                var tabs = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 10) };
                foreach (var n in _vm.Seasons)
                {
                    var season = n;
                    var tab = Tv.Button("pill", $"Season {n}", () => _vm.Season = season, new Thickness(0, 0, 6, 0));
                    tab.Classes.Set("selected", n == _vm.Season);
                    tab.GotFocus += (_, _) => _vm.Season = season;
                    tabs.Children.Add(tab);
                }
                _detailBottom.Children.Add(tabs);
                var episodes = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(-5, 0, 40, 0) };
                foreach (var e in _vm.SeasonEpisodes) episodes.Children.Add(EpisodeCard(e, s.Backdrop));
                _detailBottom.Children.Add(Scroller(episodes, sideways: true));
            }
        }

        // Keep the focus where it was through a refresh; otherwise it starts on Play.
        if (_detailBack.IsFocused) return;
        if (kept && Tv.HasFocusWithin(block)) return; // still on a poster that was left where it was
        if (!had) Tv.FocusLater(primary);
        else Tv.FocusLater(buttons.Children.OfType<Button>().Concat(_detailBottom.GetLogicalButtons()).FirstOrDefault(b => (b.Content as string) == focusedLabel) ?? primary);
    }

    /// <summary>Who is in the film: one row, as many as fit. Nothing to press, so no key has to reach it.</summary>
    internal Control CastRow(IReadOnlyList<CastMember> cast)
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
            var initials = Tv.Text(CastList.Initials(member.Name), 13, FontWeight.SemiBold);
            initials.HorizontalAlignment = HorizontalAlignment.Center; initials.VerticalAlignment = VerticalAlignment.Center;
            var circle = new Border { CornerRadius = new CornerRadius(face / 2), Child = initials };
            circle.Bind(Border.BackgroundProperty, circle.GetResourceObservable("TvWash"));
            var picture = new Grid { Width = face, Height = face, HorizontalAlignment = HorizontalAlignment.Center };
            picture.Children.Add(circle); // shows until the photo arrives, and stays if it never does
            if (member.Photo != null)
                picture.Children.Add(new Border { CornerRadius = new CornerRadius(face / 2), ClipToBounds = true, Child = LogoImage.For(member.Photo, 185, Stretch.UniformToFill) });
            var person = new StackPanel { Width = width, Height = height };
            person.Children.Add(picture);
            person.Children.Add(Line(member.Name, 11, false).With(margin: new Thickness(2, 6, 2, 0)));
            if (member.Role != null) person.Children.Add(Line(member.Role, 10, true).With(margin: new Thickness(2, 1, 2, 0)));
            people.Children.Add(person);
        }
        var block = new StackPanel();
        block.Children.Add(Tv.Text("Cast", 14, FontWeight.SemiBold));
        block.Children.Add(people);
        Motion.Reveal(block);
        return block;
    }

    private Control MoreLikeThis(List<VodItem> more)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(-8, 6, 40, 4) };
        foreach (var other in more) { var p = Poster(other); p.Margin = new Thickness(3, 4, 3, 4); row.Children.Add(p); }
        var block = new StackPanel { IsVisible = false };
        block.Children.Add(Tv.Text("More like this", 14, FontWeight.SemiBold));
        block.Children.Add(Scroller(row, sideways: true));
        Motion.Reveal(block); // it arrives after the page, so it fades in rather than popping
        return block;
    }

    private async Task MarkMovieAsync(bool watched) { await _vm.SetMovieWatchedAsync(watched); QueueDetail(); }
    private async Task RemoveFromContinueAsync() { await _vm.RemoveFromContinueAsync(); QueueDetail(); }
    private async Task MarkEpisodeAsync(EpisodeItem episode) { await _vm.MarkWatchedCommand.ExecuteAsync(episode); QueueDetail(); }

    // ---- Downloads ---------------------------------------------------------------------------------------------------

    /// <summary>A button that follows one download: start it, watch it (press to cancel), then play the file.</summary>
    private void FollowDownload(Button button, long providerId, string title, string url, string tip)
    {
        var service = Service<DownloadService>();
        if (service == null) { button.IsVisible = false; return; }
        var path = service.PathFor(title, url);
        _download = button;
        ToolTip.SetTip(button, tip); // the icon says what, the tip says which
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

    private void DownloadsChanged() => Ui.Post(() => { if (_download != null && _downloadLabel != null) _download.Content = _downloadLabel(); });

    private static string DownloadTitle(Movie m) => m.Year is int y && !m.Name.Contains(y.ToString()) ? $"{m.Name} ({y})" : m.Name;

    private static string DownloadTitle(Series s, Episode e) =>
        $"{s.Name} S{e.Season:00}E{e.Number:00}" + (string.IsNullOrWhiteSpace(e.Title) ? "" : " " + e.Title);

    private Control EpisodeCard(EpisodeItem e, string? fallback)
    {
        var thumb = new Panel { Width = 210, Height = 118 };
        thumb.Brush(Panel.BackgroundProperty, "TvCard");
        thumb.Children.Add(LogoImage.For(e.Thumb ?? fallback, 420, Stretch.UniformToFill));
        Border Chip(string text, HorizontalAlignment h, VerticalAlignment v)
        {
            var label = Tv.Text(text, 9, FontWeight.Bold);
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
            fill.Brush(Border.BackgroundProperty, "TvAccent");
            thumb.Children.Add(fill);
        }
        var button = Tv.Button("frame", new Border { CornerRadius = new CornerRadius(6), ClipToBounds = true, Child = thumb }, () => _ = _vm.PlayEpisodeCommand.ExecuteAsync(e));
        button.PointerReleased += (_, args) =>
        {
            if (args.InitialPressMouseButton != MouseButton.Right) return;
            args.Handled = true;
            var entries = new List<MenuEntry>
            {
                new MenuEntry("Play", () => _ = _vm.PlayEpisodeCommand.ExecuteAsync(e)),
                new MenuEntry("Download", () => { if (_vm.Series is { } series && Service<DownloadService>() is { } d) _ = d.AddAsync(series.ProviderId, DownloadTitle(series, e.Episode), e.Episode.StreamUrl); }),
            };
            if (Service<SettingsStore>()?.Current.MarkWatchedButtons == true) entries.Insert(1, new MenuEntry(e.Watched ? "Mark unwatched" : "Mark watched", () => _ = MarkEpisodeAsync(e)));
            TvMenu.Show($"Season {e.Episode.Season} · Episode {e.Episode.Number}", entries.ToArray());
        };
        var title = Tv.Text(e.Title, 12, FontWeight.SemiBold).With(margin: new Thickness(5, 6, 0, 2), width: 210);
        var plot = new TextBlock { Text = e.Plot ?? "", FontSize = 9.5, LineHeight = 13, MaxLines = 2, Width = 210, TextWrapping = TextWrapping.Wrap, TextTrimming = TextTrimming.CharacterEllipsis, Opacity = 0.62, Margin = new Thickness(5, 0, 0, 0) };
        var card = Tv.Column(button, title, plot);
        card.Width = 224;
        return card;
    }

    // ---- Category rail ------------------------------------------------------------------------------------------------

    private void OpenRail()
    {
        _railItems.Children.Clear();
        if (_vm.PlaylistOptions.Count > 0) _railItems.Children.Add(PlaylistDropDown());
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
            var button = Tv.Button("item", row, () => { Pick(category); CloseRail(); });
            button.Tag = category;
            if (category?.Key == _picked?.Key) { current = button; button.Classes.Add("selected"); }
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
                button.PointerReleased += (_, e) => { if (e.InitialPressMouseButton != MouseButton.Right) return; e.Handled = true; Menu(); };
                button.KeyDown += (_, e) => { if (e.Key is Key.Apps or Key.Delete) { e.Handled = true; Menu(); } };
            }
            _railItems.Children.Add(button);
        }
        Add("All", 0, null);
        foreach (var c in _vm.Categories.Where(c => c.Key != "all")) Add(c.Name.Length == 0 ? "Uncategorised" : c.Name, c.Count, c);
        _rail.IsVisible = true;
        Window?.ShowNav(false);
        Tv.FocusLater(current ?? _railItems.Children.OfType<Button>().FirstOrDefault());
    }

    private void Pick(CategoryItem? category)
    {
        _picked = category;
        ShowCategory(category?.Name ?? AllName);
        _searchHint.Text = $"Search {category?.Name ?? AllName}…";
        _posterGrid.Children.Clear();
        _vm.SelectedCategory = category ?? _vm.Categories.FirstOrDefault(c => c.Key == "all");
        ShowList();
    }

    /// <summary>"Playlist: All playlists" at the top of the list: all of them together, or one.</summary>
    private Button PlaylistDropDown()
    {
        var button = Tv.Button("pill", Tv.Text(PlaylistPick.Label(_vm!.PlaylistOptions), 13), () => TvMenu.Show("Playlist",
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
        await _vm.ToggleCategoryLockAsync(category);
        OpenRail(); // shows the padlock
    }

    private async Task RenameAsync(CategoryItem category, TextBlock label)
    {
        var before = category.Name;
        await _vm.RenameCategoryAsync(category);
        if (category.Name == before) return;
        label.Text = category.Name;
        if (_picked?.Key == category.Key) Pick(category); // the headings carry the name too
        else if (_picked == null) Pick(null);
    }

    private async Task HideAsync(CategoryItem category, Button line)
    {
        var open = _picked?.Key == category.Key;
        await _vm.HideCategoryAsync(category);
        if (open) Pick(null); // what was on screen has just been hidden
        var at = _railItems.Children.IndexOf(line);
        if (at < 0) return;
        _railItems.Children.RemoveAt(at);
        Tv.FocusLater(_railItems.Children.Skip(at).OfType<Button>().FirstOrDefault() ?? _railItems.Children.OfType<Button>().LastOrDefault());
    }

    private void CloseRail()
    {
        _rail.IsVisible = false;
        Window?.ShowNav(true);
        Dispatcher.UIThread.Post(FocusDefault, DispatcherPriority.Background);
    }

    // ---- Keys -----------------------------------------------------------------------------------------------------------

    private static void Focus(Control c) => c.Focus(NavigationMethod.Directional);

    /// <summary>Steps along a row of buttons.</summary>
    private static bool Step(IList<Button> buttons, int at, int by)
    {
        if (at + by < 0 || at + by >= buttons.Count) return false;
        Focus(buttons[at + by]);
        buttons[at + by].BringIntoView();
        return true;
    }

    public void CloseCategories() { if (_rail.IsVisible) CloseRail(); }

    public bool HandleKey(Key key, KeyModifiers mods)
    {
        var arrow = key is Key.Left or Key.Right or Key.Up or Key.Down;
        if (_rail.IsVisible)
        {
            if (key == Key.Right) { CloseRail(); return true; }
            if (key is Key.Up or Key.Down)
            {
                var lines = _railItems.Children.OfType<Button>().ToList();
                Step(lines, lines.FindIndex(b => b.IsFocused), key == Key.Down ? 1 : -1);
                return true;
            }
            if (key != Key.Left) return false;
            Window?.LeftOfPage();
            return true;
        }
        if (_detail.IsVisible || !arrow) return false; // the detail screen moves as the system's focus does
        // An arrow with nothing highlighted starts again at the first poster.
        if (Focus_ is not Control { IsEffectivelyVisible: true }) { FocusDefault(); return true; }
        if (Focus_ is not Button { Tag: VodItem } poster) return false;

        if (GridMode)
        {
            var all = _posterGrid.Children.OfType<Button>().ToList();
            var at = all.IndexOf(poster);
            if (at < 0) return false;
            if (key == Key.Left && at % _size.Columns == 0) { OpenRail(); return true; }
            if (key == Key.Up && at < _size.Columns) { Focus(_search); return true; }
            Step(all, at, key switch { Key.Left => -1, Key.Right => 1, Key.Up => -_size.Columns, _ => _size.Columns });
            return true;
        }

        var r = _rows.FindIndex(x => x.Posters.Children.Contains(poster));
        if (r < 0) return false;
        var row = _rows[r];
        var i = row.Posters.Children.IndexOf(poster);
        switch (key)
        {
            case Key.Left when i == 0: OpenRail(); return true;
            case Key.Left or Key.Right: Step(row.Posters.Children.OfType<Button>().ToList(), i, key == Key.Right ? 1 : -1); return true;
            case Key.Up when r == 0: Focus(_search); return true;
            case Key.Up: FocusRow(r - 1); return true;
            default: FocusRow(r + 1); return true;
        }
    }

    private void FocusRow(int index)
    {
        if (index < 0 || index >= _rows.Count) return;
        var row = _rows[index];
        var posters = row.Posters.Children.OfType<Button>().Where(b => b != row.SeeAll).ToList(); // the "See all" tile is not a title
        if (posters.Count > 0) { Focus(posters[Math.Min(row.Current, posters.Count - 1)]); return; }
        FillRows(index, index + 1);
        _rowScroll.Offset = new Vector(0, index * _size.RowHeight);
    }

    public bool HandleBack()
    {
        if (_rail.IsVisible) { CloseRail(); return true; }
        if (_vm.DetailOpen) { _vm.CloseDetailCommand.Execute(null); return true; }
        if (!string.IsNullOrEmpty(_search.Text)) { _search.Text = ""; FocusDefault(); return true; }
        if (_picked != null) { Pick(null); Dispatcher.UIThread.Post(FocusDefault, DispatcherPriority.Background); return true; }
        return false;
    }

    public void FocusDefault()
    {
        if (_vm.DetailOpen) return;
        var target = GridMode
            ? _posterGrid.Children.OfType<Button>().FirstOrDefault()
            : _rows.SelectMany(r => r.Posters.Children.OfType<Button>().Where(b => b != r.SeeAll)).FirstOrDefault();
        if (target != null) Focus(target);
        else { _focusFirst = GridMode; Focus(_categoryPill); }
    }
}

internal static class LogicalButtons
{
    /// <summary>The buttons inside, whether or not they have been laid out yet.</summary>
    public static IEnumerable<Button> GetLogicalButtons(this Control root) =>
        Avalonia.LogicalTree.LogicalExtensions.GetLogicalDescendants(root).OfType<Button>();
}
