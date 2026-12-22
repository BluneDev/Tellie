using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;
using Tellie.App.Infrastructure;
using Tellie.App.ViewModels;
using Tellie.Core.Models;
using Tellie.Core.Recording;

namespace Tellie.App.Linux;

/// <summary>
/// The programme guide, drawn to the measurements of the Windows <c>GuideGrid</c>. The cursor and the arrow keys
/// follow <see cref="GuideNavigator"/>; this class draws and forwards input.
/// </summary>
public sealed class GuideControl : Control
{
    private double ChannelCol => ChannelColumn;
    private const double DpPerMin = 5.9, HeaderHeight = 29, HeaderGap = 4;
    public const double RowPitch = 38;

    private static readonly IBrush OnAir = new SolidColorBrush(Color.FromRgb(0x1E, 0x8E, 0x5A));
    private static readonly IBrush RecordingRed = new SolidColorBrush(Color.FromRgb(0xC6, 0x28, 0x28));
    private static readonly IBrush PartRed = new SolidColorBrush(Color.FromRgb(0xDB, 0x4F, 0x4F));
    private static readonly IBrush RecDot = new SolidColorBrush(Color.FromRgb(0xE5, 0x39, 0x35));
    private static readonly Pen OnAirEdge = new(new SolidColorBrush(Colors.White, 0.6), 1);
    private static readonly Geometry PlayShape = Geometry.Parse("M0,0 L8,5 L0,10 z");

    private readonly HashSet<long> _requested = new();
    private readonly HashSet<Key> _down = new();
    private int _generation;
    private bool _enterDown, _away, _dragging, _held, _carrying;
    private Point _lastPointer;
    private Point? _press;
    private int _pressTop;
    private DateTime _pressStart;
    private DispatcherTimer? _hold, _edge;
    private double _carryY;

    public GuideControl()
    {
        Focusable = true;
        FocusAdorner = null;
        ClipToBounds = true;
        Navigator = new GuideNavigator();
    }

    public GuideNavigator Navigator { get; }
    public Func<IReadOnlyCollection<long>, Task<Dictionary<long, List<Programme>>>>? Load { get; set; }
    public HashSet<(long Channel, long Start)> Reminders { get; } = new();
    public IReadOnlyList<RecordedSpan> Recordings { get; set; } = Array.Empty<RecordedSpan>();
    public bool WrapRows { get => Navigator.WrapRows; set => Navigator.WrapRows = value; }
    public bool ShowNumbers { get; set; } = true;
    /// <summary>The width of the channel column, from the Channel Name Width setting.</summary>
    public double ChannelColumn { get; set; } = 290;
    /// <summary>The number of rows asked for; they share the height there is.</summary>
    public int Rows { get; set; } = 7;
    /// <summary>The Alternative UI: rounder, borderless cells and a coloured now line.</summary>
    public bool Modern { get; set; }
    public Func<bool>? MayReorder { get; set; }

    public event Action? CursorChanged;
    public event Action<ChannelItem, Programme?>? Activated;
    /// <summary>The menu key, a held OK or a right-click: the options for what is under the cursor.</summary>
    public event Action<ChannelItem, Programme?>? MenuRequested;
    /// <summary>Left on what is on now: the category list opens.</summary>
    public event Action? LeftEdge;
    public event Action? TopEdge;
    public event Action<IReadOnlyList<ChannelItem>>? Reordered;

    public ChannelItem? Channel => Navigator.Channel;
    public Programme? Programme => Navigator.Programme;
    /// <summary>The pointer has left the guide, so no row is shown as selected.</summary>
    public bool PointerAway => _away;

    public Programme? OnNow(ChannelItem channel) => Navigator.At(channel.Id, DateTime.Now);

    private int VisibleRows => Math.Max(1, (int)Math.Round((Bounds.Height - HeaderHeight) / Pitch));
    private double Pitch => Math.Max(1, (Bounds.Height - HeaderHeight) / Math.Max(1, Math.Min(Rows, Math.Max(1, (int)((Bounds.Height - HeaderHeight + 2) / 30)))));

    public void SetChannels(IReadOnlyList<ChannelItem> channels) { Navigator.SetChannels(channels); Changed(); }
    public void SelectChannel(long id) { Navigator.SelectChannel(id); Changed(); }

    /// <summary>Forgets what was read so it is read again; what is shown stays until the new answer comes.</summary>
    public void Reload() { _generation++; _requested.Clear(); InvalidateVisual(); }

    /// <summary>Once a minute: moves the now line and keeps the window from falling behind.</summary>
    public void Tick() { Navigator.Tick(); InvalidateVisual(); }

    public void ResetTime() { Navigator.ResetTime(); Changed(); }

    private void Changed() { InvalidateVisual(); CursorChanged?.Invoke(); }

    private void Measure()
    {
        if (Bounds.Height <= HeaderHeight) return;
        Navigator.VisibleRows = VisibleRows;
        Navigator.VisibleMinutes = Math.Max(60, (Bounds.Width - ChannelCol) / DpPerMin);
        Navigator.EnsureVisible();
    }

    protected override void OnSizeChanged(SizeChangedEventArgs e) { base.OnSizeChanged(e); Measure(); InvalidateVisual(); }
    protected override void OnGotFocus(GotFocusEventArgs e) { base.OnGotFocus(e); InvalidateVisual(); }
    protected override void OnLostFocus(Avalonia.Interactivity.RoutedEventArgs e) { base.OnLostFocus(e); _down.Clear(); _enterDown = false; InvalidateVisual(); }

    // ---- Keyboard ---------------------------------------------------------------------------------------------

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (_away) { _away = false; Changed(); }
        var repeat = !_down.Add(e.Key);
        var handled = true;
        Measure();
        switch (e.Key)
        {
            case Key.Up:
                if (Navigator.Row > 0) { Navigator.MoveRow(-1); Changed(); }
                else if (WrapRows && repeat && Navigator.Channels.Count > 1) { Navigator.MoveRow(Navigator.Channels.Count); Changed(); }
                else if (!repeat) TopEdge?.Invoke();
                break;
            case Key.Down: Navigator.MoveRow(+1); Changed(); break;
            case Key.PageUp: Navigator.MoveRow(-VisibleRows); Changed(); break;
            case Key.PageDown: Navigator.MoveRow(+VisibleRows); Changed(); break;
            case Key.Home: Navigator.MoveRow(-Navigator.Channels.Count); Changed(); break;
            case Key.End: Navigator.MoveRow(Navigator.Channels.Count); Changed(); break;
            case Key.Left:
                if (repeat || Navigator.MoveTime(-1) == TimeResult.LeftEdge) LeftEdge?.Invoke(); else Changed();
                break;
            case Key.Right:
                if (repeat) Navigator.MoveRow(-Navigator.Channels.Count); else Navigator.MoveTime(+1);
                Changed();
                break;
            case Key.Enter:
                if (!repeat) _enterDown = true;
                else if (_enterDown) { _enterDown = false; Menu(); }
                break;
            case Key.Apps: Menu(); break;
            case Key.F10 when e.KeyModifiers == KeyModifiers.Shift: Menu(); break;
            default: handled = false; break;
        }
        if (handled) e.Handled = true; else base.OnKeyDown(e);
    }

    protected override void OnKeyUp(KeyEventArgs e)
    {
        _down.Remove(e.Key);
        if (e.Key == Key.Enter && _enterDown)
        {
            _enterDown = false;
            if (Channel is { } c) Activated?.Invoke(c, Programme);
            e.Handled = true;
        }
        base.OnKeyUp(e);
    }

    private void Menu() { if (Channel is { } c) { _down.Clear(); MenuRequested?.Invoke(c, Programme); } }

    // ---- Pointer ----------------------------------------------------------------------------------------------

    private bool Hit(Point p, out int row, out DateTime time)
    {
        time = DateTime.Now; row = -1;
        if (p.Y < HeaderHeight) return false;
        row = Navigator.Top + (int)((p.Y - HeaderHeight) / Pitch);
        if (row < 0 || row >= Navigator.Channels.Count || row >= Navigator.Top + VisibleRows) return false;
        if (p.X >= ChannelCol) time = Navigator.WindowStart.AddMinutes((p.X - ChannelCol) / DpPerMin);
        return true;
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        Focus();
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        var p = e.GetPosition(this);
        (_press, _pressTop, _pressStart, _dragging, _held) = (p, Navigator.Top, Navigator.WindowStart, false, false);
        _hold?.Stop();
        if (p.X >= ChannelCol || !Hit(p, out var row, out _)) return;
        _hold = new DispatcherTimer { Interval = HoldReorder.HoldFor };
        _hold.Tick += (_, _) => Lift(row);
        _hold.Start();
    }

    private void Lift(int row)
    {
        _hold?.Stop();
        if (_press == null || _dragging || row >= Navigator.Channels.Count) return;
        _held = true; // whatever happens next, letting go is not a click
        if (MayReorder?.Invoke() != true) return;
        _carrying = true;
        Navigator.Reorder(Navigator.Channels.ToList(), row);
        _carryY = _press.Value.Y;
        Cursor = new Cursor(StandardCursorType.SizeNorthSouth);
        _edge = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(120) };
        _edge.Tick += (_, _) => Carry(_carryY, scroll: true);
        _edge.Start();
        Changed();
    }

    private void Carry(double y, bool scroll = false)
    {
        if (!_carrying) return;
        var rows = VisibleRows;
        var count = Navigator.Channels.Count;
        var top = Navigator.Top;
        // Held at the top or bottom, the list runs on underneath.
        if (scroll)
        {
            if (y < HeaderHeight + Pitch * 0.6 && top > 0) top--;
            else if (y > Bounds.Height - Pitch * 0.6 && top + rows < count) top++;
            else return;
            Navigator.Show(top, Navigator.WindowStart);
        }
        var to = Math.Clamp(Navigator.Top + (int)Math.Floor((y - HeaderHeight) / Pitch), Navigator.Top, Math.Min(count, Navigator.Top + rows) - 1);
        if (to != Navigator.Row)
        {
            var list = (List<ChannelItem>)Navigator.Channels;
            var item = list[Navigator.Row];
            list.RemoveAt(Navigator.Row);
            list.Insert(to, item);
            Navigator.Reorder(list, to);
        }
        Changed();
    }

    private void PutDown()
    {
        if (!_carrying) return;
        _carrying = false;
        _edge?.Stop();
        Cursor = Cursor.Default;
        Reordered?.Invoke(Navigator.Channels);
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        if (_carrying || _dragging || _away) return;
        _away = true;
        Changed(); // the hero goes back to the channel that is playing
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var p = e.GetPosition(this);
        if (_carrying) { _carryY = p.Y; Carry(p.Y); return; }
        if (_press is { } from && e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            var by = p - from;
            if (_held || !_dragging && Math.Abs(by.X) + Math.Abs(by.Y) < 8) return;
            if (!_dragging) { _dragging = true; _hold?.Stop(); }
            // Pulls the guide: up and down through channels, sideways through time in half hours.
            Navigator.Show(_pressTop - (int)Math.Round(by.Y / Pitch), _pressStart.AddMinutes(-30 * (int)Math.Round(by.X / (30 * DpPerMin))));
            Changed();
            return;
        }
        if (Math.Abs(p.X - _lastPointer.X) + Math.Abs(p.Y - _lastPointer.Y) < 2) return;
        _lastPointer = p;
        if (!Hit(p, out var row, out var time)) return;
        if (!IsFocused) Focus();
        var back = _away; _away = false;
        var was = (Navigator.Row, Programme?.Start);
        Navigator.PlaceCursor(row, time);
        if (back || was != (Navigator.Row, Programme?.Start)) Changed();
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        _hold?.Stop();
        var (dragged, held) = (_dragging, _held);
        var pressed = _press != null;
        (_press, _dragging, _held) = (null, false, false);
        if (held) { PutDown(); e.Handled = true; return; }
        if (dragged) { e.Handled = true; return; } // a drag is not a click
        if (!Hit(e.GetPosition(this), out var row, out var time)) return;
        var right = e.InitialPressMouseButton == MouseButton.Right;
        if (!right && !(pressed && e.InitialPressMouseButton == MouseButton.Left)) return;
        Navigator.PlaceCursor(row, time);
        Changed();
        if (Channel is { } c) { if (right) MenuRequested?.Invoke(c, Programme); else Activated?.Invoke(c, Programme); }
        e.Handled = true;
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        e.Handled = true;
        // Shift turns the wheel sideways; some systems report that as a sideways wheel.
        var delta = e.Delta.Y != 0 ? e.Delta.Y : e.Delta.X;
        if (delta == 0) return;
        if (e.KeyModifiers == KeyModifiers.Shift) Navigator.Show(Navigator.Top, Navigator.WindowStart.AddMinutes(delta > 0 ? -30 : 30));
        else Navigator.Show(Navigator.Top + (delta > 0 ? -1 : 1), Navigator.WindowStart);
        Changed();
    }

    // ---- Drawing ----------------------------------------------------------------------------------------------

    private IBrush Res(string key) => this.TryFindResource(key, ActualThemeVariant, out var v) && v is IBrush b ? b : Brushes.Gray;
    private object? Value(string key) => this.TryFindResource(key, ActualThemeVariant, out var v) ? v : null;

    private FontFamily Font => Value("UiFont") as FontFamily ?? FontFamily.Default;

    private FormattedText Text(string s, double size, IBrush brush, FontWeight weight, double maxWidth = 0, int lines = 1)
    {
        var t = new FormattedText(s, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, new Typeface(Font, FontStyle.Normal, weight), size, brush);
        if (maxWidth > 0) { t.MaxTextWidth = maxWidth; t.MaxLineCount = lines; t.Trimming = TextTrimming.CharacterEllipsis; }
        return t;
    }

    private static DateTime Local(long ms) => DateTimeOffset.FromUnixTimeMilliseconds(ms).LocalDateTime;
    private static long Ms(DateTime t) => new DateTimeOffset(t).ToUnixTimeMilliseconds();

    private static void DrawMiddle(DrawingContext dc, FormattedText t, double x, double top, double height) => dc.DrawText(t, new Point(x, top + (height - t.Height) / 2));

    private static void PlayMark(DrawingContext dc, double x, double middle)
    {
        using (dc.PushTransform(Matrix.CreateTranslation(x, middle - 5))) dc.DrawGeometry(Brushes.White, null, PlayShape);
    }

    public override void Render(DrawingContext dc)
    {
        double width = Bounds.Width, height = Bounds.Height;
        // So the empty parts take the pointer too.
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(Bounds.Size));
        if (width < 1 || height <= HeaderHeight) return;
        Measure();
        var nav = Navigator;
        var text = Res("TvText");
        var muted = Res("TvMuted");
        var cell = Res("TvCell");
        var focus = Res("TvFocus");
        var onFocus = Res("TvOnFocus");
        var baseColour = Value("TvCellColor") is Color bc ? bc : Colors.SteelBlue;
        var ink = Value("TvTextColor") is Color ic ? ic : Colors.White;
        IBrush Tint(double alpha) => new SolidColorBrush(Color.FromArgb((byte)(alpha * 255), baseColour.R, baseColour.G, baseColour.B));
        IBrush Ink(byte alpha) => new SolidColorBrush(Color.FromArgb(alpha, ink.R, ink.G, ink.B));

        // Header: the day, then half hours.
        var start = nav.WindowStart;
        var day = start.Date == DateTime.Today ? "Today" : start.Date == DateTime.Today.AddDays(1) ? "Tomorrow" : start.ToString("ddd d MMM");
        var dayText = Text(day, 13, text, FontWeight.SemiBold);
        dc.DrawText(dayText, new Point(0, HeaderHeight - HeaderGap - 5 - dayText.Height));
        using (dc.PushClip(new Rect(ChannelCol, 0, Math.Max(0, width - ChannelCol), HeaderHeight)))
        {
            var times = start;
            for (var x = ChannelCol; x < width; x += 30 * DpPerMin, times = times.AddMinutes(30))
            {
                var label = Text(times.ToString("HH:mm"), 11, muted, FontWeight.Normal);
                dc.DrawText(label, new Point(x, HeaderHeight - HeaderGap - 4 - label.Height));
            }
        }
        if (!Modern) dc.DrawRectangle(Ink(0x33), null, new Rect(0, HeaderHeight - HeaderGap - 1, width, 1));

        var rows = VisibleRows;
        var pitch = Pitch;
        var rowHeight = pitch - (Modern ? 5 : rows > 5 ? 2 : 4);
        var round = Modern ? 9.0 : 4.0;
        var strength = Value("TvGuideStrength") is double g ? g : 0.35;
        var focused = IsFocused && !_away;
        var now = DateTime.Now;
        var missing = new List<long>();

        using (dc.PushClip(new Rect(0, HeaderHeight, width, Math.Max(0, height - HeaderHeight))))
        {
            for (var i = 0; i < rows; i++)
            {
                var index = nav.Top + i;
                if (index >= nav.Channels.Count) break;
                var channel = nav.Channels[index];
                var y = HeaderHeight + i * pitch + 1;
                var cursorRow = focused && index == nav.Row;

                DrawChannelCell(dc, channel, y, rowHeight, cursorRow, text, cell, focus, onFocus, muted);
                if (_requested.Add(channel.Id)) missing.Add(channel.Id);

                var from = Ms(start);
                var to = Ms(start.AddMinutes((width - ChannelCol) / DpPerMin));
                var list = nav.HasProgrammes(channel.Id) ? nav.ProgrammesOf(channel.Id).Where(p => p.Stop > from && p.Start < to).ToList() : null;
                using var rowClip = dc.PushClip(new Rect(ChannelCol, y - 1, Math.Max(0, width - ChannelCol), rowHeight + 2));
                if (list == null || list.Count == 0)
                {
                    var empty = new Rect(ChannelCol, y, width - ChannelCol - 2, rowHeight);
                    dc.DrawRectangle(channel.IsPlaying ? OnAir : cursorRow ? Res("TvCursor") : Tint(strength), cursorRow ? new Pen(Ink(0xCC), 1) : null, empty, round, round);
                    if (channel.IsPlaying) PlayMark(dc, ChannelCol + 10, y + rowHeight / 2);
                    if (list != null) DrawMiddle(dc, Text("No guide information", 12, channel.IsPlaying ? Brushes.White : muted, FontWeight.Normal), ChannelCol + (channel.IsPlaying ? 23 : 10), y, rowHeight);
                    continue;
                }

                foreach (var p in list)
                {
                    var ps = Local(p.Start);
                    var x = ChannelCol + (ps - start).TotalMinutes * DpPerMin;
                    var w = (Local(p.Stop) - ps).TotalMinutes * DpPerMin - 2;
                    if (x < ChannelCol) { w -= ChannelCol - x; x = ChannelCol; }
                    if (w < 2) continue;
                    var past = Local(p.Stop) <= now;
                    var here = cursorRow && p.Start <= Ms(nav.CursorTime) && p.Stop > Ms(nav.CursorTime);
                    var rect = new Rect(x + 0.5, y + 0.5, w - 1, rowHeight - 1);
                    var onAir = channel.IsPlaying && !past && ps <= now; // what is being watched this minute
                    IPen? edge = here ? new Pen(Ink(0xCC), onAir ? 2 : 1) : onAir ? OnAirEdge : Modern ? null : new Pen(Ink((byte)(past ? 0x14 : 0x29)), 1);
                    var rec = Recordings.Count == 0 ? GuideMark.None : GuideRecordings.For(Recordings, channel.Channel.ProviderId, channel.Id, p.Title, p.Start, p.Stop);
                    var fill = rec == GuideMark.Recording ? RecordingRed : rec == GuideMark.Part ? PartRed
                        : onAir ? OnAir : here ? Res("TvCursor") : Tint(past ? strength * 0.55 : strength);
                    if (rec == GuideMark.Recording) edge = new Pen(new SolidColorBrush(Color.FromRgb(0xFF, 0x6B, 0x6B)), 2);
                    else if (rec == GuideMark.Part) edge = new Pen(new SolidColorBrush(Color.FromRgb(0xFF, 0x9A, 0x9A)), 1.5);
                    dc.DrawRectangle(fill, edge, rect, round, round);
                    // How far through the current programme we are.
                    if (!past && ps <= now && (!onAir || rec == GuideMark.Recording) && rec != GuideMark.Part)
                    {
                        var played = ChannelCol + (now - start).TotalMinutes * DpPerMin - rect.X;
                        if (played > 0)
                        {
                            using var clip = dc.PushClip(new RoundedRect(rect, round));
                            using var faded = dc.PushOpacity(rec == GuideMark.Recording ? 0.34 : 0.28);
                            dc.DrawRectangle(rec == GuideMark.Recording ? Brushes.White : Res("TvAccent"), null, new Rect(rect.X, rect.Y, Math.Min(played, rect.Width), rect.Height));
                        }
                    }
                    if (w > 14)
                    {
                        var mark = onAir && w > 40 ? 13 : 0;
                        if (mark > 0) PlayMark(dc, x + 10, y + rowHeight / 2);
                        var title = Text(p.Title, 12.5, onAir || rec == GuideMark.Recording ? Brushes.White : past && !here ? Ink(0x8C) : text,
                            here || onAir ? FontWeight.SemiBold : FontWeight.Normal, Math.Max(1, w - (w > 40 ? 20 : 8) - mark));
                        DrawMiddle(dc, title, x + (w > 40 ? 10 : 4) + mark, y, rowHeight);
                    }
                    if (rec != GuideMark.None) dc.DrawEllipse(RecDot, null, new Point(x + w - 7, y + 7), 3, 3);
                    else if (Reminders.Contains((channel.Id, p.Start))) dc.DrawEllipse(Res("TvAccent"), null, new Point(x + w - 7, y + 7), 3, 3);
                }
            }
        }

        var nowX = ChannelCol + (now - start).TotalMinutes * DpPerMin;
        var drawn = Math.Min(rows, nav.Channels.Count - nav.Top);
        if (nowX >= ChannelCol && nowX < width && drawn > 0)
        {
            if (!Modern) dc.DrawRectangle(Ink(0xB3), null, new Rect(nowX, HeaderHeight, 1, drawn * pitch));
            else
            {
                dc.DrawRectangle(Res("TvAccent"), null, new Rect(nowX - 1, HeaderHeight - HeaderGap - 2, 2, drawn * pitch + HeaderGap));
                dc.DrawEllipse(Res("TvAccent"), null, new Point(nowX, HeaderHeight - HeaderGap - 2), 3.5, 3.5);
            }
        }
        if (missing.Count > 0) _ = FetchAsync(missing, _generation);
    }

    private void DrawChannelCell(DrawingContext dc, ChannelItem channel, double y, double rowHeight, bool cursor, IBrush text, IBrush cell, IBrush focus, IBrush onFocus, IBrush muted)
    {
        var rect = new Rect(0, y, ChannelCol - 5, rowHeight);
        Avalonia.Media.Imaging.Bitmap? logo = null;
        var hasLogo = !string.IsNullOrWhiteSpace(channel.Logo);
        if (hasLogo && !LogoCache.TryGet(channel.Logo!, 96, out logo)) _ = LogoThenRedraw(channel.Logo!);
        hasLogo = logo != null;

        var playing = channel.IsPlaying;
        var filled = cursor && !hasLogo && !playing;
        var round = Modern ? 9.0 : 5.0;
        dc.DrawRectangle(playing ? OnAir : filled ? focus : cell, playing ? OnAirEdge : null, rect, round, round);
        if (cursor && (hasLogo || playing)) dc.DrawRectangle(null, new Pen(focus, playing ? 2.5 : 1.5), new Rect(rect.X + 0.75, rect.Y + 0.75, rect.Width - 1.5, rect.Height - 1.5), round, round);
        var ink = filled ? onFocus : playing ? Brushes.White : text;

        var left = 11.0;
        var right = rect.Right - 11;
        if (hasLogo)
        {
            var boxHeight = Math.Max(8, rowHeight - 6);
            var box = new Rect(left, y + 3, boxHeight * 1.6, boxHeight);
            dc.DrawRectangle(Res("TvLogoBack"), null, new Rect(box.X - 3, box.Y, box.Width + 6, box.Height), 4, 4);
            var scale = Math.Min(box.Width / logo!.Size.Width, box.Height / logo.Size.Height);
            var w = logo.Size.Width * scale; var h = logo.Size.Height * scale;
            dc.DrawImage(logo, new Rect(box.X + (box.Width - w) / 2, box.Y + (box.Height - h) / 2, w, h));
            left = box.Right + 6;
        }
        if (ShowNumbers && channel.Number.Length > 0)
        {
            var number = Text(channel.Number, 12, filled ? onFocus : playing ? Brushes.White : muted, FontWeight.Normal);
            right -= number.Width;
            DrawMiddle(dc, number, right, y, rowHeight);
            right -= 5;
        }
        if (channel.HasCatchUp)
        {
            right -= 11;
            var centre = new Point(right + 5.5, y + rowHeight / 2);
            var pen = new Pen(ink, 1.3);
            dc.DrawEllipse(null, pen, centre, 4.8, 4.8);
            dc.DrawLine(pen, centre, new Point(centre.X, centre.Y - 3));
            dc.DrawLine(pen, centre, new Point(centre.X + 2.3, centre.Y));
            right -= 5;
        }
        var label = (channel.Locked ? "🔒 " : "") + (channel.IsFavourite ? "★ " : "") + channel.Name;
        if (playing) { PlayMark(dc, left, y + rowHeight / 2); left += 13; }
        var weight = playing ? FontWeight.Bold : FontWeight.Normal;
        var room = Math.Max(10, right - left);
        var name = Text(label, 14, ink, weight);
        // A name too long for one line goes onto two, a little smaller.
        if (name.Width > room) name = Text(label, 12, ink, weight, room, rowHeight >= 30 ? 2 : 1);
        DrawMiddle(dc, name, left, y, rowHeight);
    }

    private async Task LogoThenRedraw(string address)
    {
        await LogoCache.LoadAsync(address, 96);
        Dispatcher.UIThread.Post(InvalidateVisual);
    }

    private async Task FetchAsync(List<long> ids, int generation)
    {
        if (Load == null) return;
        Dictionary<long, List<Programme>> got;
        try { got = await Load(ids); } catch (Exception ex) { Serilog.Log.Warning(ex, "Could not read guide data"); got = new(); }
        Dispatcher.UIThread.Post(() =>
        {
            if (generation != _generation) return;
            foreach (var id in ids) Navigator.SetProgrammes(id, got.TryGetValue(id, out var l) ? l.OrderBy(p => p.Start).ToList() : new List<Programme>());
            Changed();
        });
    }
}
