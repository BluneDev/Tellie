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
/// The programme guide: channel names down the left, half hours across the top, a cell for each programme. The cursor and the arrow keys
/// follow <see cref="GuideNavigator"/>, the same rules as the Windows guide; this class only draws and forwards input.
/// </summary>
public sealed class GuideControl : Control
{
    private const double ChannelCol = 290, DpPerMin = 5.9, HeaderHeight = 29, Pitch = 38;
    private static readonly IBrush OnAir = new SolidColorBrush(Color.FromRgb(0x1E, 0x8E, 0x5A));
    private static readonly IBrush RecordingRed = new SolidColorBrush(Color.FromRgb(0xC6, 0x28, 0x28));
    private static readonly IBrush PartRed = new SolidColorBrush(Color.FromRgb(0xDB, 0x4F, 0x4F));
    private static readonly IBrush RecDot = new SolidColorBrush(Color.FromRgb(0xE5, 0x39, 0x35));

    private readonly HashSet<long> _requested = new();
    private readonly DispatcherTimer _tick = new() { Interval = TimeSpan.FromSeconds(30) };
    private int _generation;
    private bool _enterDown;

    public GuideControl()
    {
        Focusable = true;
        Navigator = new GuideNavigator();
        _tick.Tick += (_, _) => { Navigator.Tick(); Reload(); CursorChanged?.Invoke(); }; // re-read now and then: a guide update that finishes in the background has no other way to reach the screen
        AttachedToVisualTree += (_, _) => _tick.Start();
        DetachedFromVisualTree += (_, _) => _tick.Stop();
        ClipToBounds = true;
    }

    public GuideNavigator Navigator { get; }
    public Func<IReadOnlyCollection<long>, Task<Dictionary<long, List<Programme>>>>? Load { get; set; }
    public HashSet<(long Channel, long Start)> Reminders { get; } = new();
    public IReadOnlyList<RecordedSpan> Recordings { get; set; } = Array.Empty<RecordedSpan>();
    public bool WrapRows { get => Navigator.WrapRows; set => Navigator.WrapRows = value; }

    public event Action? CursorChanged;
    public event Action<ChannelItem, Programme?>? Activated;
    /// <summary>The menu key or a right-click: the options for the programme under the cursor.</summary>
    public event Action<ChannelItem, Programme?>? MenuRequested;
    /// <summary>Left on what is on now: the category list opens.</summary>
    public event Action? LeftEdge;
    public event Action? TopEdge;

    public ChannelItem? Channel => Navigator.Channel;
    public Programme? Programme => Navigator.Programme;

    public void SetChannels(IReadOnlyList<ChannelItem> channels)
    {
        Navigator.SetChannels(channels);
        Changed();
    }

    public void SelectChannel(long id) { Navigator.SelectChannel(id); Changed(); }

    /// <summary>Forgets the guide data so it is read again (after a guide update); what is shown stays until the new answer comes.</summary>
    public void Reload() { _generation++; _requested.Clear(); InvalidateVisual(); }

    private void Changed() { InvalidateVisual(); CursorChanged?.Invoke(); }

    private void Measure()
    {
        Navigator.VisibleRows = Math.Max(1, (int)((Bounds.Height - HeaderHeight) / Pitch));
        Navigator.VisibleMinutes = Math.Max(60, (Bounds.Width - ChannelCol) / DpPerMin);
        Navigator.EnsureVisible();
    }

    // ---- Keyboard ---------------------------------------------------------------------------------------------

    protected override void OnKeyDown(KeyEventArgs e)
    {
        var handled = true;
        switch (e.Key)
        {
            case Key.Up:
                if (Navigator.Row > 0 || Navigator.WrapRows && e.KeyModifiers == KeyModifiers.None && Navigator.Channels.Count > 1) Navigator.MoveRow(-1);
                else TopEdge?.Invoke();
                Changed(); break;
            case Key.Down: Navigator.MoveRow(+1); Changed(); break;
            case Key.PageUp: Navigator.MoveRow(-Navigator.VisibleRows); Changed(); break;
            case Key.PageDown: Navigator.MoveRow(+Navigator.VisibleRows); Changed(); break;
            case Key.Home: Navigator.MoveRow(-Navigator.Channels.Count); Changed(); break;
            case Key.End: Navigator.MoveRow(Navigator.Channels.Count); Changed(); break;
            case Key.Left: if (Navigator.MoveTime(-1) == TimeResult.LeftEdge) LeftEdge?.Invoke(); else Changed(); break;
            case Key.Right: Navigator.MoveTime(+1); Changed(); break;
            case Key.Enter: _enterDown = true; break;
            case Key.Apps: if (Channel is { } mc) MenuRequested?.Invoke(mc, Programme); break;
            default: handled = false; break;
        }
        if (handled) e.Handled = true; else base.OnKeyDown(e);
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

    // ---- Pointer ----------------------------------------------------------------------------------------------

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        Focus();
        var p = e.GetPosition(this);
        if (p.Y < HeaderHeight) return;
        var row = Navigator.Top + (int)((p.Y - HeaderHeight) / Pitch);
        if (row < 0 || row >= Navigator.Channels.Count) return;
        var same = row == Navigator.Row;
        var time = p.X >= ChannelCol ? Navigator.WindowStart.AddMinutes((p.X - ChannelCol) / DpPerMin) : Navigator.CursorTime;
        var before = Navigator.Programme?.Id;
        Navigator.PlaceCursor(row, time);
        Changed();
        // A second press on the cell that is already selected plays it, as Enter does.
        if (same && Navigator.Programme?.Id == before && e.ClickCount >= 2 && Channel is { } c) Activated?.Invoke(c, Programme);
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        if (e.Delta.Y == 0) return;
        Navigator.MoveRow(e.Delta.Y > 0 ? -3 : 3);
        Changed();
        e.Handled = true;
    }

    // ---- Drawing ----------------------------------------------------------------------------------------------

    private IBrush Res(string key, IBrush fallback) => this.TryFindResource(key, ActualThemeVariant, out var v) && v is IBrush b ? b : fallback;

    private FormattedText Text(string s, double size, IBrush brush, FontWeight weight, double maxWidth = 0)
    {
        var t = new FormattedText(s, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, new Typeface(FontFamily.Default, FontStyle.Normal, weight), size, brush);
        if (maxWidth > 0) { t.MaxTextWidth = maxWidth; t.MaxLineCount = 1; t.Trimming = TextTrimming.CharacterEllipsis; }
        return t;
    }

    private static DateTime Local(long ms) => DateTimeOffset.FromUnixTimeMilliseconds(ms).LocalDateTime;
    private static long Ms(DateTime t) => new DateTimeOffset(t).ToUnixTimeMilliseconds();

    public override void Render(DrawingContext dc)
    {
        double width = Bounds.Width, height = Bounds.Height;
        if (width < 1 || height <= HeaderHeight) return;
        Measure();
        var nav = Navigator;
        var text = Res("TextBrush", Brushes.White);
        var muted = Res("Dim", Brushes.Gray);
        var cell = Res("Panel2", Brushes.SlateGray);
        var panel = Res("Panel", Brushes.DimGray);
        var accent = Res("Accent", Brushes.CornflowerBlue);
        var line = Res("Line", Brushes.Gray);

        // Header: the day, then half hours.
        var start = nav.WindowStart;
        var day = start.Date == DateTime.Today ? "Today" : start.Date == DateTime.Today.AddDays(1) ? "Tomorrow" : start.ToString("ddd d MMM");
        var dayText = Text(day, 13, text, FontWeight.SemiBold);
        dc.DrawText(dayText, new Point(0, HeaderHeight - 9 - dayText.Height));
        using (dc.PushClip(new Rect(ChannelCol, 0, Math.Max(0, width - ChannelCol), HeaderHeight)))
        {
            var times = start;
            for (var x = ChannelCol; x < width; x += 30 * DpPerMin, times = times.AddMinutes(30))
            {
                var label = Text(times.ToString("HH:mm"), 11, muted, FontWeight.Normal);
                dc.DrawText(label, new Point(x, HeaderHeight - 8 - label.Height));
            }
        }
        dc.DrawRectangle(line, null, new Rect(0, HeaderHeight - 5, width, 1));

        var now = DateTime.Now;
        var missing = new List<long>();
        var rows = nav.VisibleRows;
        var rowHeight = Pitch - 3;
        var focused = IsFocused;
        using (dc.PushClip(new Rect(0, HeaderHeight, width, Math.Max(0, height - HeaderHeight))))
        {
            for (var i = 0; i < rows + 1; i++)
            {
                var index = nav.Top + i;
                if (index >= nav.Channels.Count) break;
                var channel = nav.Channels[index];
                var y = HeaderHeight + i * Pitch + 1;
                var cursorRow = index == nav.Row;

                DrawChannel(dc, channel, y, rowHeight, cursorRow && focused, text, cell, accent, muted);
                if (_requested.Add(channel.Id)) missing.Add(channel.Id);

                var from = Ms(start);
                var to = Ms(start.AddMinutes((width - ChannelCol) / DpPerMin));
                var list = nav.HasProgrammes(channel.Id) ? nav.ProgrammesOf(channel.Id).Where(p => p.Stop > from && p.Start < to).ToList() : null;
                using var rowClip = dc.PushClip(new Rect(ChannelCol, y - 1, Math.Max(0, width - ChannelCol), rowHeight + 2));
                if (list == null || list.Count == 0)
                {
                    var empty = new Rect(ChannelCol, y, width - ChannelCol - 2, rowHeight);
                    dc.DrawRectangle(channel.IsPlaying ? OnAir : cell, cursorRow && focused ? new Pen(text, 1) : null, empty, 5, 5);
                    if (list != null) dc.DrawText(Text("No guide information", 12, channel.IsPlaying ? Brushes.White : muted, FontWeight.Normal), new Point(ChannelCol + 10, y + (rowHeight - 16) / 2));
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
                    var onAir = channel.IsPlaying && !past && ps <= now;
                    var rec = Recordings.Count == 0 ? GuideMark.None : GuideRecordings.For(Recordings, channel.Channel.ProviderId, channel.Id, p.Title, p.Start, p.Stop);
                    IBrush fill = rec == GuideMark.Recording ? RecordingRed : rec == GuideMark.Part ? PartRed : onAir ? OnAir : here && focused ? accent : cell;
                    var edge = here && focused ? new Pen(text, 2) : rec == GuideMark.Recording ? new Pen(new SolidColorBrush(Color.FromRgb(0xFF, 0x6B, 0x6B)), 2) : null;
                    dc.DrawRectangle(fill, edge, rect, 5, 5);
                    // How far through a programme that is running.
                    if (!past && ps <= now && rec != GuideMark.Part)
                    {
                        var played = ChannelCol + (now - start).TotalMinutes * DpPerMin - rect.X;
                        if (played > 0)
                            dc.DrawRectangle(new SolidColorBrush(rec == GuideMark.Recording ? Colors.White : Color.Parse("#FFFFFF"), rec == GuideMark.Recording ? 0.34 : 0.14), null, new Rect(rect.X, rect.Y, Math.Min(played, rect.Width), rect.Height), 5, 5);
                    }
                    if (w > 14)
                    {
                        var ink = here && focused ? Res("OnAccent", Brushes.Black) : onAir || rec == GuideMark.Recording ? Brushes.White : past ? muted : text;
                        var title = Text(p.Title, 12.5, ink, here || onAir ? FontWeight.SemiBold : FontWeight.Normal, Math.Max(1, w - 20));
                        dc.DrawText(title, new Point(x + 10, y + (rowHeight - title.Height) / 2));
                    }
                    if (rec != GuideMark.None) dc.DrawEllipse(RecDot, null, new Point(x + w - 7, y + 7), 3, 3);
                    else if (Reminders.Contains((channel.Id, p.Start))) dc.DrawEllipse(accent, null, new Point(x + w - 7, y + 7), 3, 3);
                }
            }
            // The now line.
            var nx = ChannelCol + (now - start).TotalMinutes * DpPerMin;
            var shownRows = Math.Min(rows + 1, nav.Channels.Count - nav.Top);
            if (nx > ChannelCol && nx < width) dc.DrawRectangle(new SolidColorBrush(Colors.White, 0.6), null, new Rect(nx, HeaderHeight, 1.5, Math.Min(height - HeaderHeight, shownRows * Pitch)));
        }
        if (missing.Count > 0) _ = FetchAsync(missing, _generation);
    }

    private void DrawChannel(DrawingContext dc, ChannelItem channel, double y, double rowHeight, bool cursor, IBrush text, IBrush cell, IBrush accent, IBrush muted)
    {
        var rect = new Rect(0, y, ChannelCol - 6, rowHeight);
        IBrush fill = cursor ? text : channel.IsPlaying ? OnAir : cell;
        dc.DrawRectangle(fill, null, rect, 5, 5);
        var ink = cursor ? Res("Bg", Brushes.Black) : channel.IsPlaying ? Brushes.White : text;
        var left = 12.0;
        if (channel.IsPlaying)
        {
            using (dc.PushTransform(Matrix.CreateTranslation(left, y + rowHeight / 2 - 5.5))) dc.DrawGeometry(ink, null, Geometry.Parse("M0,0 L9,5.5 L0,11 z"));
            left += 17;
        }
        var number = ShowNumbers && channel.Number.Length > 0 ? Text(channel.Number, 12, cursor ? ink : muted, FontWeight.Normal) : null;
        var nameWidth = rect.Width - left - 10 - (number?.Width ?? 0) - 8;
        var name = Text(channel.Name, 14, ink, channel.IsPlaying || cursor ? FontWeight.SemiBold : FontWeight.Normal, Math.Max(10, nameWidth));
        dc.DrawText(name, new Point(left, y + (rowHeight - name.Height) / 2));
        if (number != null) dc.DrawText(number, new Point(rect.Right - 10 - number.Width, y + (rowHeight - number.Height) / 2));
    }

    public bool ShowNumbers { get; set; } = true;

    private async Task FetchAsync(List<long> ids, int generation)
    {
        if (Load == null) return;
        Dictionary<long, List<Programme>> got;
        try { got = await Load(ids); } catch (Exception ex) { Serilog.Log.Warning(ex, "Could not read guide data"); return; }
        if (generation != _generation) return;
        foreach (var id in ids) Navigator.SetProgrammes(id, got.TryGetValue(id, out var l) ? l : new List<Programme>());
        InvalidateVisual();
        CursorChanged?.Invoke();
    }
}
