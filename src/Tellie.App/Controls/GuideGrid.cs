using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Tellie.App.ViewModels;
using Tellie.Core.Models;
using Tellie.Core.Recording;

namespace Tellie.App.Controls;

/// <summary>
/// The programme grid of the Live screen, drawn to the original's measurements. It keeps its own cursor (a row and a
/// moment in time) the way the remote does: Up/Down change channel, Left/Right move along the programmes.
/// </summary>
public sealed class GuideGrid : FrameworkElement
{
    // Wider than the original's 195: provider names such as "UK: SKY SPORTS MAIN EVENT SD" were cut off.
    private double ChannelCol => ChannelColumn;
    private const double DpPerMin = 5.9, HeaderHeight = 29, HeaderGap = 4; // the last HeaderGap of the header is empty space, which keeps the first row off the line under the times
    public const double RowPitch = 38;

    private IReadOnlyList<ChannelItem> _channels = Array.Empty<ChannelItem>();
    private readonly Dictionary<long, List<Programme>> _cache = new();
    private readonly HashSet<long> _requested = new();
    private DateTime _windowStart = FloorHalfHour(DateTime.Now);
    private DateTime _cursorTime = DateTime.Now;
    private int _row, _top;
    private bool _enterDown;
    private int _generation;
    private Point _lastPointer;
    private Point? _press;                 // where the left button went down, while it is down
    private int _pressTop;
    private DateTime _pressStart;
    private bool _dragging;
    private bool _cursorHidden;         // the pointer left the guide: no row or cell is shown as selected until it comes back or a key is pressed
    private bool _held, _carrying;         // the button was held on a channel's name; the channel is being moved
    private DispatcherTimer? _hold, _edge;

    public Func<IReadOnlyCollection<long>, Task<Dictionary<long, List<Programme>>>>? Load { get; set; }
    public HashSet<(long Channel, long Start)> Reminders { get; } = new();
    /// <summary>Every recording that could mark a programme: scheduled, running, or kept.</summary>
    public IReadOnlyList<RecordedSpan> Recordings { get; set; } = Array.Empty<RecordedSpan>();
    public bool ShowNumbers { get; set; } = true;
    /// <summary>The width of the channel column, from the Channel Name Width setting.</summary>
    public double ChannelColumn { get; set; } = 290;
    /// <summary>The Alternative UI: rounder, borderless cells, progress through the current programme, a coloured now line.</summary>
    public bool Modern { get; set; }
    public int Rows { get; set; } = 7;

    public event Action? CursorChanged;
    public event Action<ChannelItem, Programme?>? Activated;
    public event Action<ChannelItem, Programme?>? MenuRequested;
    /// <summary>Left from the programme on now: the categories.</summary>
    public event Action? LeftEdge;
    /// <summary>Up from the first row: the top tabs.</summary>
    public event Action? TopEdge;
    /// <summary>Down on the last row goes to the first, and holding Up on the first goes to the last.</summary>
    public bool WrapRows { get; set; }
    /// <summary>Asked when a channel's name is held: may the list be put in another order?</summary>
    public Func<bool>? MayReorder { get; set; }
    public event Action<IReadOnlyList<ChannelItem>>? Reordered;

    public GuideGrid()
    {
        Focusable = true;
        FocusVisualStyle = null;
        ClipToBounds = true;
        IsKeyboardFocusedChanged += (_, _) => InvalidateVisual();
        SizeChanged += (_, _) => { EnsureVisible(); InvalidateVisual(); };
    }

    public ChannelItem? Channel => _row >= 0 && _row < _channels.Count ? _channels[_row] : null;
    public Programme? Programme => Channel is { } c ? At(c.Id, _cursorTime) : null;

    /// <summary>The pointer has left the guide, so no row is shown as selected.</summary>
    public bool PointerAway => _cursorHidden;

    /// <summary>What is on a channel this minute, if its guide has been read.</summary>
    public Programme? OnNow(ChannelItem channel) => At(channel.Id, DateTime.Now);

    public void SetChannels(IReadOnlyList<ChannelItem> channels)
    {
        // The same channels in the same order, as after moving one by hand: stay where you are.
        if (channels.Count == _channels.Count && channels.Select(c => c.Id).SequenceEqual(_channels.Select(c => c.Id)))
        {
            _channels = channels;
            InvalidateVisual();
            return;
        }
        var keep = Channel?.Id;
        _channels = channels;
        _noGlide = true;
        _row = 0; _top = 0;
        _cursorTime = DateTime.Now; _windowStart = FloorHalfHour(DateTime.Now);
        if (keep != null) SelectChannel(keep.Value);
        else Changed();
    }

    /// <summary>Puts the cursor on a channel, if it is in the list.</summary>
    public void SelectChannel(long id)
    {
        for (var i = 0; i < _channels.Count; i++)
            if (_channels[i].Id == id) { _row = i; break; }
        EnsureVisible();
        Changed();
    }

    /// <summary>Forgets the guide data so it is read again (after a guide update or once the day moves on).</summary>
    public void Reload()
    {
        _generation++;
        _requested.Clear();
        // Keep showing what was fetched while it is fetched again: wiping it left the guide blank for seconds each time the page came back.
        // Channels no longer listed are forgotten, so the cache does not grow for ever.
        var listed = _channels.Select(c => c.Id).ToHashSet();
        foreach (var id in _cache.Keys.Where(id => !listed.Contains(id)).ToList()) _cache.Remove(id);
        InvalidateVisual();
    }

    /// <summary>Once a minute: moves the now line and keeps the window from falling behind.</summary>
    public void Tick()
    {
        var start = FloorHalfHour(DateTime.Now);
        if (_windowStart < start && _cursorTime <= DateTime.Now) { _windowStart = start; _cursorTime = DateTime.Now; CursorChanged?.Invoke(); }
        InvalidateVisual();
    }

    public void ResetTime()
    {
        _cursorTime = DateTime.Now; _windowStart = FloorHalfHour(DateTime.Now);
        Changed();
    }

    private static DateTime FloorHalfHour(DateTime t) => new(t.Year, t.Month, t.Day, t.Hour, t.Minute / 30 * 30, 0, t.Kind);
    private static DateTime Local(long ms) => DateTimeOffset.FromUnixTimeMilliseconds(ms).LocalDateTime;
    private static long Ms(DateTime t) => new DateTimeOffset(t).ToUnixTimeMilliseconds();

    private Programme? At(long channel, DateTime t)
    {
        if (!_cache.TryGetValue(channel, out var list)) return null;
        var ms = Ms(t);
        return list.FirstOrDefault(p => p.Start <= ms && p.Stop > ms);
    }

    private int VisibleRows => Math.Max(1, (int)Math.Round((ActualHeight - HeaderHeight) / Pitch));
    private double Pitch => (ActualHeight - HeaderHeight) / Math.Max(1, Math.Min(Rows, Math.Max(1, (int)((ActualHeight - HeaderHeight + 2) / 30))));
    private double VisibleMinutes => Math.Max(60, (ActualWidth - ChannelCol) / DpPerMin);

    private void EnsureVisible()
    {
        if (ActualHeight <= HeaderHeight) return;
        var rows = VisibleRows;
        if (_row < _top) _top = _row;
        if (_row >= _top + rows) _top = _row - rows + 1;
        _top = Math.Clamp(_top, 0, Math.Max(0, _channels.Count - rows));
    }

    // ---- Gliding: the grid is drawn offset from where it now is, and the offset runs down to nothing -------------

    private static readonly DependencyProperty ShiftXProperty = DependencyProperty.Register("ShiftX", typeof(double), typeof(GuideGrid),
        new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));
    private static readonly DependencyProperty ShiftYProperty = DependencyProperty.Register("ShiftY", typeof(double), typeof(GuideGrid),
        new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));
    private int _drawnTop;
    private DateTime _drawnStart;
    private bool _noGlide = true;

    private void Glide()
    {
        if (!_noGlide && Motion.Enabled && IsVisible && ActualHeight > HeaderHeight)
        {
            Run(ShiftYProperty, (_top - _drawnTop) * Pitch, VisibleRows * Pitch);
            Run(ShiftXProperty, (_windowStart - _drawnStart).TotalMinutes * DpPerMin, ActualWidth - ChannelCol);
        }
        (_drawnTop, _drawnStart, _noGlide) = (_top, _windowStart, false);

        void Run(DependencyProperty axis, double moved, double limit)
        {
            if (moved == 0) return;
            var from = Math.Clamp((double)GetValue(axis) + moved, -limit, limit);
            BeginAnimation(axis, new DoubleAnimation(from, 0, TimeSpan.FromMilliseconds(Motion.Standard)) { EasingFunction = Motion.Ease });
        }
    }

    private void Changed()
    {
        Glide();
        InvalidateVisual();
        CursorChanged?.Invoke();
    }

    // ---- Keyboard ---------------------------------------------------------------------------------------------

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (_cursorHidden) { _cursorHidden = false; InvalidateVisual(); CursorChanged?.Invoke(); }
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        var handled = true;
        switch (key)
        {
            case Key.Up:
                if (_row > 0) { _row--; EnsureVisible(); Changed(); }
                else if (WrapRows && e.IsRepeat && _channels.Count > 1) { _row = _channels.Count - 1; EnsureVisible(); Changed(); }
                else if (!e.IsRepeat) TopEdge?.Invoke();
                break;
            case Key.Down: MoveRow(+1); break;
            case Key.PageUp: MoveRow(-VisibleRows); break;
            case Key.PageDown: MoveRow(+VisibleRows); break;
            case Key.Home: MoveRow(-_channels.Count); break;
            case Key.End: MoveRow(_channels.Count); break;
            case Key.Left:
                if (e.IsRepeat) LeftEdge?.Invoke();
                else MoveTime(-1);
                break;
            case Key.Right:
                if (e.IsRepeat) MoveRow(-_channels.Count);
                else MoveTime(+1);
                break;
            case Key.Enter:
                if (!e.IsRepeat) _enterDown = true;
                else if (_enterDown) { _enterDown = false; Menu(); }
                break;
            case Key.Apps: Menu(); break;
            case Key.F10 when Keyboard.Modifiers == ModifierKeys.Shift: Menu(); break;
            default: handled = false; break;
        }
        if (handled) e.Handled = true;
        else base.OnKeyDown(e);
    }

    protected override void OnKeyUp(KeyEventArgs e)
    {
        if (e.Key == Key.Enter && _enterDown)
        {
            _enterDown = false;
            if (Channel is { } c) Activated?.Invoke(c, Programme);
            e.Handled = true;
        }
        base.OnKeyUp(e);
    }

    private void Menu() { if (Channel is { } c) MenuRequested?.Invoke(c, Programme); }

    private void MoveRow(int delta)
    {
        if (_channels.Count == 0) return;
        // Home and End (and page keys) stop at the ends; a single step round the end is the wrap.
        _row = Math.Abs(delta) == 1 ? Tellie.Core.Input.ListStep.Move(_row, delta, _channels.Count, WrapRows) : Math.Clamp(_row + delta, 0, _channels.Count - 1);
        EnsureVisible();
        Changed();
    }

    private void MoveTime(int direction)
    {
        if (Channel is not { } c) { if (direction < 0) LeftEdge?.Invoke(); return; }
        var now = DateTime.Now;
        var here = At(c.Id, _cursorTime);
        DateTime next;
        if (direction > 0) next = here != null ? Local(here.Stop) : _cursorTime.AddMinutes(30);
        else
        {
            var onNow = here != null ? Local(here.Start) <= now && Local(here.Stop) > now : _cursorTime <= now.AddMinutes(1);
            if (onNow && !c.HasCatchUp) { LeftEdge?.Invoke(); return; }
            next = here != null ? Local(here.Start).AddSeconds(-1) : _cursorTime.AddMinutes(-30);
            if (At(c.Id, next) is { } before && Local(before.Stop) <= now && !c.HasCatchUp) next = now;
            if (At(c.Id, next) is { } on && Local(on.Start) <= now && Local(on.Stop) > now) next = now;
        }
        var earliest = now.AddDays(-Math.Max(1, c.Channel.ArchiveDays ?? 1));
        var latest = now.AddDays(7);
        _cursorTime = next < earliest ? earliest : next > latest ? latest : next;

        var shown = VisibleMinutes;
        if (_cursorTime >= _windowStart.AddMinutes(shown - 30)) _windowStart = FloorHalfHour(_cursorTime).AddMinutes(-Math.Floor(shown / 60) * 30);
        else if (_cursorTime < _windowStart) _windowStart = FloorHalfHour(_cursorTime);
        Changed();
    }

    // ---- Mouse ------------------------------------------------------------------------------------------------

    private bool Hit(Point p, out int row, out Programme? programme, out DateTime time)
    {
        row = -1; programme = null; time = DateTime.Now;
        if (p.Y < HeaderHeight || Pitch <= 0) return false;
        row = _top + (int)((p.Y - HeaderHeight) / Pitch);
        if (row < 0 || row >= _channels.Count || row >= _top + VisibleRows) return false;
        if (p.X >= ChannelCol)
        {
            var t = _windowStart.AddMinutes((p.X - ChannelCol) / DpPerMin);
            programme = At(_channels[row].Id, t);
            var now = DateTime.Now;
            var on = programme != null ? Local(programme.Start) <= now && Local(programme.Stop) > now : false;
            time = on ? now : programme != null ? Local(programme.Start).AddSeconds(1) : t;
        }
        else programme = At(_channels[row].Id, time);
        return true;
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        (_press, _pressTop, _pressStart, _dragging, _held) = (e.GetPosition(this), _top, _windowStart, false, false);
        _hold?.Stop();
        if (e.GetPosition(this).X >= ChannelCol || !Hit(e.GetPosition(this), out var row, out _, out _)) return;
        _hold = new DispatcherTimer { Interval = HoldReorder.HoldFor };
        _hold.Tick += (_, _) => Lift(row);
        _hold.Start();
    }

    // ---- Moving a channel -------------------------------------------------------------------------------------

    private void Lift(int row)
    {
        _hold?.Stop();
        if (_press == null || _dragging || Mouse.LeftButton != MouseButtonState.Pressed || row >= _channels.Count) return;
        _held = true; // whatever happens next, letting go is not a click
        if (MayReorder?.Invoke() != true) return;
        _carrying = true;
        _channels = _channels.ToList(); // our own copy, to shuffle
        _row = row;
        CaptureMouse();
        Focus();
        Cursor = Cursors.SizeNS;
        _edge = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(120) };
        _edge.Tick += (_, _) => Carry(Mouse.GetPosition(this).Y, scroll: true);
        _edge.Start();
        Changed();
    }

    private void Carry(double y, bool scroll = false)
    {
        if (!_carrying || Pitch <= 0) return;
        var rows = VisibleRows;
        // Held at the top or bottom, the list runs on underneath.
        if (scroll)
        {
            if (y < HeaderHeight + Pitch * 0.6 && _top > 0) _top--;
            else if (y > ActualHeight - Pitch * 0.6 && _top + rows < _channels.Count) _top++;
            else return;
        }
        var to = Math.Clamp(_top + (int)Math.Floor((y - HeaderHeight) / Pitch), _top, Math.Min(_channels.Count, _top + rows) - 1);
        if (to != _row)
        {
            var list = (List<ChannelItem>)_channels;
            var item = list[_row];
            list.RemoveAt(_row);
            list.Insert(to, item);
            _row = to;
        }
        else if (!scroll) return;
        _noGlide = true;
        Changed();
    }

    private void PutDown()
    {
        if (!_carrying) return;
        _carrying = false;
        _edge?.Stop();
        Cursor = null;
        ReleaseMouseCapture();
        Reordered?.Invoke(_channels);
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        PutDown();
    }

    /// <summary>Moves the channel under the cursor down a few places, as dragging it would. For screenshots.</summary>
    public void CarryBy(int places)
    {
        if (MayReorder?.Invoke() != true || Channel == null) return;
        _carrying = true;
        _channels = _channels.ToList();
        Carry(HeaderHeight + (_row - _top + places + 0.5) * Pitch);
        PutDown();
    }

    /// <summary>Pulls the guide: up and down through channels, sideways through time in half hours.</summary>
    public void Drag(double x, double y)
    {
        (_pressTop, _pressStart) = (_top, _windowStart);
        Pull(x, y);
    }

    private void Pull(double x, double y)
    {
        if (Pitch <= 0) return;
        var top = Math.Clamp(_pressTop - (int)Math.Round(y / Pitch), 0, Math.Max(0, _channels.Count - VisibleRows));
        var start = _pressStart.AddMinutes(-30 * (int)Math.Round(x / (30 * DpPerMin)));
        if (start < DateTime.Now.AddDays(-7) || start > DateTime.Now.AddDays(7)) start = _windowStart;
        if (top == _top && start == _windowStart) return;
        if (start != _windowStart) _cursorTime = start > DateTime.Now ? start.AddMinutes(1) : DateTime.Now;
        _row = Math.Clamp(_row + (top - _top), 0, Math.Max(0, _channels.Count - 1));
        (_top, _windowStart) = (top, start);
        Changed();
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        if (_carrying || _dragging || IsMouseCaptured || _cursorHidden) return;
        _cursorHidden = true; InvalidateVisual();
        CursorChanged?.Invoke(); // the hero goes back to the channel that is playing
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_carrying) { Carry(e.GetPosition(this).Y); return; }
        if (e.LeftButton != MouseButtonState.Pressed) { (_press, _dragging) = (null, false); _hold?.Stop(); } // let go somewhere else
        if (_press is { } from && e.LeftButton == MouseButtonState.Pressed)
        {
            var by = e.GetPosition(this) - from;
            if (_held || !_dragging && by.Length < DragScroll.Slack) return;
            if (!_dragging) { _dragging = true; _hold?.Stop(); CaptureMouse(); }
            Pull(by.X, by.Y);
            return;
        }
        var window = Window.GetWindow(this);
        var screen = e.GetPosition(window);
        if ((screen - _lastPointer).Length < 2) return;
        _lastPointer = screen;
        if (!Hit(e.GetPosition(this), out var row, out _, out var time)) return;
        if (!IsKeyboardFocused) Focus();
        if (_cursorHidden) { _cursorHidden = false; InvalidateVisual(); CursorChanged?.Invoke(); }
        if (row == _row && At(_channels[row].Id, time) == Programme) return;
        _row = row; _cursorTime = time;
        Changed();
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        _hold?.Stop();
        var (dragged, held) = (_dragging, _held);
        (_press, _dragging, _held) = (null, false, false);
        if (held) { PutDown(); e.Handled = true; return; }
        if (dragged) { ReleaseMouseCapture(); e.Handled = true; return; } // a drag is not a click
        if (!Hit(e.GetPosition(this), out var row, out var programme, out var time)) return;
        _row = row; _cursorTime = time;
        Focus(); Changed();
        Activated?.Invoke(_channels[row], programme);
        e.Handled = true;
    }

    protected override void OnMouseRightButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseRightButtonUp(e);
        if (!Hit(e.GetPosition(this), out var row, out var programme, out var time)) return;
        _row = row; _cursorTime = time;
        Focus(); Changed();
        MenuRequested?.Invoke(_channels[row], programme);
        e.Handled = true;
    }

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        base.OnMouseWheel(e);
        e.Handled = true;
        if (Keyboard.Modifiers == ModifierKeys.Shift)
        {
            var moved = _windowStart.AddMinutes(e.Delta > 0 ? -30 : 30);
            if (moved < DateTime.Now.AddDays(-7) || moved > DateTime.Now.AddDays(7)) return;
            _windowStart = moved;
            _cursorTime = moved > DateTime.Now ? moved.AddMinutes(1) : DateTime.Now;
        }
        else
        {
            var rows = VisibleRows;
            var top = Math.Clamp(_top + (e.Delta > 0 ? -1 : 1), 0, Math.Max(0, _channels.Count - rows));
            if (top == _top) return;
            _row = Math.Clamp(_row + (top - _top), 0, _channels.Count - 1);
            _top = top;
        }
        Changed();
    }

    // Hit testing for the empty parts of the grid too, so the wheel works over gaps.
    protected override HitTestResult HitTestCore(PointHitTestParameters p) => new PointHitTestResult(this, p.HitPoint);

    // ---- Drawing ----------------------------------------------------------------------------------------------

    private Brush Res(string key) => (Brush)(TryFindResource(key) ?? Brushes.Gray);

    private static Brush Solid(byte a, byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromArgb(a, r, g, b));
        brush.Freeze();
        return brush;
    }

    private FormattedText Text(string s, double size, Brush brush, FontWeight weight, double maxWidth = 0, int lines = 1)
    {
        var family = (FontFamily)(TryFindResource("TvFont") ?? new FontFamily("Segoe UI"));
        var text = new FormattedText(s, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
            new Typeface(family, FontStyles.Normal, weight, FontStretches.Normal), size, brush, VisualTreeHelper.GetDpi(this).PixelsPerDip);
        if (maxWidth > 0) { text.MaxTextWidth = maxWidth; text.MaxLineCount = lines;text.Trimming = TextTrimming.CharacterEllipsis; }
        return text;
    }

    /// <summary>The text colour, see-through: light lines on dark themes and dark lines on light ones.</summary>
    private Brush Ink(byte alpha)
    {
        var c = TryFindResource("TvTextColor") is Color text ? text : Colors.White;
        return Solid(alpha, c.R, c.G, c.B);
    }

    private void DrawMiddle(
DrawingContext dc, FormattedText t, double x, double top, double height) => dc.DrawText(t, new Point(x, top + (height - t.Height) / 2));

    protected override void OnRender(DrawingContext dc)
    {
        double width = ActualWidth, height = ActualHeight;
        if (width < 1 || height <= HeaderHeight) return;

        var text = Res("TvText");
        var muted = Res("TvMuted");
        var cell = Res("TvCell");
        var focus = Res("TvFocus");
        var onFocus = Res("TvOnFocus");
        var baseColour = TryFindResource("TvCellColor") is Color c ? c : Colors.SteelBlue;
        Brush Tint(double alpha) { var b = new SolidColorBrush(Color.FromArgb((byte)(alpha * 255), baseColour.R, baseColour.G, baseColour.B)); b.Freeze(); return b; }

        // Header: the day, then half hours.
        var day = _windowStart.Date == DateTime.Today ? "Today" : _windowStart.Date == DateTime.Today.AddDays(1) ? "Tomorrow" : _windowStart.ToString("ddd d MMM");
        var dayText = Text(day, 13, text, FontWeights.SemiBold);
        dc.DrawText(dayText, new Point(0, HeaderHeight - HeaderGap - 5 - dayText.Height));
        double shiftX = (double)GetValue(ShiftXProperty), shiftY = (double)GetValue(ShiftYProperty);
        dc.PushClip(new RectangleGeometry(new Rect(ChannelCol, 0, Math.Max(0, width - ChannelCol), HeaderHeight)));
        var times = _windowStart.AddMinutes(-30 * Math.Ceiling(Math.Abs(shiftX) / (30 * DpPerMin)));
        for (var x = ChannelCol + (times - _windowStart).TotalMinutes * DpPerMin + shiftX; x < width; x += 30 * DpPerMin, times = times.AddMinutes(30))
        {
            var label = Text(times.ToString("HH:mm"), 11, muted, FontWeights.Normal);
            dc.DrawText(label, new Point(x, HeaderHeight - HeaderGap - 4 - label.Height));
        }
        dc.Pop();
        if (!Modern) dc.DrawRectangle(Ink(0x33), null, new Rect(0, HeaderHeight - HeaderGap - 1, width, 1));

        var rows = VisibleRows;
        var pitch = Pitch;
        var rowHeight = pitch - (Modern ? 5 : rows > 5 ? 2 : 4);
        var round = Modern ? 9 : 4;
        var strength = TryFindResource("TvGuideStrength") is double g ? g : 0.35;
        var focused = IsKeyboardFocused && !_cursorHidden;
        var now = DateTime.Now;
        var missing = new List<long>();

        var extra = (int)Math.Ceiling(Math.Abs(shiftY) / Math.Max(1, pitch));
        var reach = Math.Abs(shiftX) / DpPerMin;
        dc.PushClip(new RectangleGeometry(new Rect(0, HeaderHeight, width, Math.Max(0, height - HeaderHeight))));
        for (var i = -extra; i < rows + extra; i++)
        {
            var index = _top + i;
            if (index < 0 || index >= _channels.Count) continue;
            var channel = _channels[index];
            var y = HeaderHeight + i * pitch + 1 + shiftY;
            var cursorRow = focused && index == _row;

            DrawChannelCell(dc, channel, y, rowHeight, cursorRow, text, cell, focus, onFocus, muted);

            // Asked for once per reload; what was fetched before stays on screen until the new answer comes.
            if (_requested.Add(channel.Id)) missing.Add(channel.Id);
            if (!_cache.TryGetValue(channel.Id, out var list)) list = null;

            var from = Ms(_windowStart.AddMinutes(-reach));
            var to = Ms(_windowStart.AddMinutes((width - ChannelCol) / DpPerMin + reach));
            var visible = list?.Where(p => p.Stop > from && p.Start < to).ToList();
            dc.PushClip(new RectangleGeometry(new Rect(ChannelCol, y - 1, Math.Max(0, width - ChannelCol), rowHeight + 2)));
            if (visible == null || visible.Count == 0)
            {
                var empty = new Rect(ChannelCol, y, width - ChannelCol - 2, rowHeight);
                dc.DrawRoundedRectangle(channel.IsPlaying ? OnAir : cursorRow ? Res("TvCursor") : Tint(strength), cursorRow ? new Pen(Ink(0xCC), 1) : null, empty, round, round);
                if (channel.IsPlaying) PlayMark(dc, ChannelCol + 10, y + rowHeight / 2);
                if (list != null) DrawMiddle(dc, Text("No guide information", 12, channel.IsPlaying ? Brushes.White : muted, FontWeights.Normal), ChannelCol + (channel.IsPlaying ? 23 : 10), y, rowHeight);
                dc.Pop();
                continue;
            }

            foreach (var p in visible)
            {
                var start = Local(p.Start);
                var x = ChannelCol + (start - _windowStart).TotalMinutes * DpPerMin + shiftX;
                var w = (Local(p.Stop) - start).TotalMinutes * DpPerMin - 2;
                if (x < ChannelCol) { w -= ChannelCol - x; x = ChannelCol; }
                if (w < 2) continue;
                var past = Local(p.Stop) <= now;
                var here = cursorRow && p.Start <= Ms(_cursorTime) && p.Stop > Ms(_cursorTime);
                var rect = new Rect(x + 0.5, y + 0.5, w - 1, rowHeight - 1);
                var onAir = channel.IsPlaying && !past && start <= now; // what is being watched this minute
                var edge = here ? new Pen(Ink(0xCC), onAir ? 2 : 1) : onAir ? OnAirEdge : Modern ? null : new Pen(Ink((byte)(past ? 0x14 : 0x29)), 1);
                var recMark = Recordings.Count == 0 ? GuideMark.None : GuideRecordings.For(Recordings, channel.Channel.ProviderId, channel.Id, p.Title, p.Start, p.Stop);
                // Recording now: the whole cell solid red. Part of it recorded: a lighter red with a pale edge (only a recording that is running is the full red). Solid, not laid over the cell's own
                // colour, which turned the green "playing" cell yellow.
                Brush fill = recMark == GuideMark.Recording ? RecordingRed : recMark == GuideMark.Part ? PartRecordedRed
                    : onAir ? OnAir : here ? Res("TvCursor") : Tint(past ? strength * 0.55 : strength);
                if (recMark == GuideMark.Recording) edge = new Pen(Solid(255, 0xFF, 0x6B, 0x6B), 2);
                else if (recMark == GuideMark.Part) edge = new Pen(Solid(255, 0xFF, 0x9A, 0x9A), 1.5);
                dc.DrawRoundedRectangle(fill, edge, rect, round, round);
                if (!past && start <= now && (!onAir || recMark == GuideMark.Recording) && recMark != GuideMark.Part)
                {
                    // How far through the current programme we are.
                    var played = ChannelCol + (now - _windowStart).TotalMinutes * DpPerMin + shiftX - rect.X;
                    if (played > 0)
                    {
                        dc.PushClip(new RectangleGeometry(rect, round, round));
                        dc.PushOpacity(recMark == GuideMark.Recording ? 0.34 : 0.28);
                        dc.DrawRectangle(recMark == GuideMark.Recording ? Brushes.White : Res("TvAccent"), null, new Rect(rect.X, rect.Y, Math.Min(played, rect.Width), rect.Height));
                        dc.Pop();
                        dc.Pop();
                    }
                }
                if (w > 14)
                {
                    var mark = onAir && w > 40 ? 13 : 0;
                    if (mark > 0) PlayMark(dc, x + 10, y + rowHeight / 2);
                    var title = Text(p.Title, 12.5, onAir ? Brushes.White : past && !here ? Ink(0x8C) : text, here || onAir ? FontWeights.SemiBold : FontWeights.Normal, Math.Max(1, w - (w > 40 ? 20 : 8) - mark));
                    DrawMiddle(dc, title, x + (w > 40 ? 10 : 4) + mark, y, rowHeight);
                }
                if (recMark != GuideMark.None) dc.DrawEllipse(Solid(255, 0xE5, 0x39, 0x35), null, new Point(x + w - 7, y + 7), 3, 3);
                else if (Reminders.Contains((channel.Id, p.Start))) dc.DrawEllipse(Res("TvAccent"), null, new Point(x + w - 7, y + 7), 3, 3);
            }
            dc.Pop();
        }

        dc.Pop();
        var nowX = ChannelCol + (now - _windowStart).TotalMinutes * DpPerMin + shiftX;
        var drawn = Math.Min(rows, _channels.Count - _top);
        if (nowX >= ChannelCol && nowX < width && drawn > 0) {
            if (!Modern) dc.DrawRectangle(Ink(0xB3), null, new Rect(nowX, HeaderHeight, 1, drawn * pitch));
            else
            {
                dc.DrawRectangle(Res("TvAccent"), null, new Rect(nowX - 1, HeaderHeight - HeaderGap - 2, 2, drawn * pitch + HeaderGap));
                dc.DrawEllipse(Res("TvAccent"), null, new Point(nowX, HeaderHeight - HeaderGap - 2), 3.5, 3.5);
            }
        }


        if (missing.Count > 0) _ = FetchAsync(missing);
    }

    private void DrawChannelCell(DrawingContext dc, ChannelItem channel, double y, double rowHeight, bool cursor, Brush text, Brush cell, Brush focus, Brush onFocus, Brush muted)
    {
        var rect = new Rect(0, y, ChannelCol - 5, rowHeight);
        ImageSource? logo = null;
        var hasLogo = !string.IsNullOrWhiteSpace(channel.Logo);
        if (hasLogo && !LogoImage.TryGet(channel.Logo!, 96, out logo)) _ = LogoThenRedraw(channel.Logo!);
        hasLogo = logo != null;

        var playing = channel.IsPlaying;
        var filled = cursor && !hasLogo && !playing;
        var round = Modern ? 9 : 5;
        dc.DrawRoundedRectangle(playing ? OnAir : filled ? focus : cell, playing ? OnAirEdge : null, rect, round, round);
        if (cursor && (hasLogo || playing)) dc.DrawRoundedRectangle(null, new Pen(focus, playing ? 2.5 : 1.5), new Rect(rect.X + 0.75, rect.Y + 0.75, rect.Width - 1.5, rect.Height - 1.5), round, round);
        var ink = filled ? onFocus : playing ? Brushes.White : text;

        var left = 11.0;
        var right = rect.Right - 11;
        if (hasLogo)
        {
            var boxHeight = Math.Max(8, rowHeight - 6);
            var box = new Rect(left, y + 3, boxHeight * 1.6, boxHeight);
            if (TryFindResource("TvLogoBack") is Brush back) dc.DrawRoundedRectangle(back, null, new Rect(box.X - 3, box.Y, box.Width + 6, box.Height), 4, 4);
            var scale = Math.Min(box.Width / logo!.Width, box.Height / logo.Height);
            var w = logo.Width * scale; var h = logo.Height * scale;
            dc.DrawImage(logo, new Rect(box.X + (box.Width - w) / 2, box.Y + (box.Height - h) / 2, w, h));
            left = box.Right + 6;
        }
        if (ShowNumbers && channel.Number.Length > 0)
        {
            var number = Text(channel.Number, 12, filled ? onFocus : playing ? Brushes.White : muted, FontWeights.Normal);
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
        var weight = playing ? FontWeights.Bold : FontWeights.Normal;
        var room = Math.Max(10, right - left);
        var name = Text(label, 14, ink, weight);
        // A name too long for one line goes onto two, a little smaller.
        if (name.Width > room) name = Text(label, 12, ink, weight, room, rowHeight >= 30 ? 2 : 1);
        DrawMiddle(dc, name, left, y, rowHeight);
    }

    // The channel being watched is filled green, the same in every theme, with a pale edge so it shows on the green one too.
    private static readonly Brush OnAir = Frozen(0xFF, 0x1E, 0x8E, 0x5A);
    private static readonly Brush RecordingRed = Frozen(0xFF, 0xC6, 0x28, 0x28);
    private static readonly Brush PartRecordedRed = Frozen(0xFF, 0xDB, 0x4F, 0x4F); // lighter than the solid red of a recording that is running
    private static readonly Pen OnAirEdge = new(Frozen(0x99, 0xFF, 0xFF, 0xFF), 1);

    private static SolidColorBrush Frozen(byte a, byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromArgb(a, r, g, b));
        brush.Freeze();
        return brush;
    }

    /// <summary>A small white "playing" triangle.</summary>
    private static void PlayMark(DrawingContext dc, double x, double middle)
    {
        var shape = new StreamGeometry();
        using (var at = shape.Open())
        {
            at.BeginFigure(new Point(x, middle - 5), true, true);
            at.LineTo(new Point(x + 8, middle), true, false);
            at.LineTo(new Point(x, middle + 5), true, false);
        }
        shape.Freeze();
        dc.DrawGeometry(Brushes.White, null, shape);
    }

    private async Task LogoThenRedraw(string address)
    {
        await LogoImage.LoadAsync(address, 96);
        InvalidateVisual();
    }

    private async Task FetchAsync(List<long> ids)
    {
        if (Load == null) return;
        var generation = _generation;
        try
        {
            var map = await Load(ids);
            if (generation != _generation) return;
            foreach (var id in ids) _cache[id] = map.TryGetValue(id, out var list) ? list.OrderBy(p => p.Start).ToList() : new();
        }
        catch (Exception) { foreach (var id in ids) _cache[id] = new(); }
        InvalidateVisual();
        CursorChanged?.Invoke();
    }
}
