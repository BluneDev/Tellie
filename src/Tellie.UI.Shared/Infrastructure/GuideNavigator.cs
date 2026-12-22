using Tellie.App.ViewModels;
using Tellie.Core.Input;
using Tellie.Core.Models;

namespace Tellie.App.Infrastructure;

public enum TimeResult { Moved, LeftEdge }

/// <summary>
/// Where the cursor is in the programme guide, and how the arrow keys move it: the same rules as the Windows guide, with no drawing in it,
/// so each head's control draws from this and both behave alike.
/// </summary>
public sealed class GuideNavigator
{
    private readonly Func<DateTime> _now;
    private IReadOnlyList<ChannelItem> _channels = Array.Empty<ChannelItem>();
    private readonly Dictionary<long, List<Programme>> _cache = new();

    public GuideNavigator(Func<DateTime>? now = null)
    {
        _now = now ?? (() => DateTime.Now);
        WindowStart = FloorHalfHour(_now());
        CursorTime = _now();
    }

    public IReadOnlyList<ChannelItem> Channels => _channels;
    public int Row { get; private set; }
    /// <summary>The first row shown.</summary>
    public int Top { get; private set; }
    public DateTime WindowStart { get; private set; }
    public DateTime CursorTime { get; private set; }
    public int VisibleRows { get; set; } = 7;
    public double VisibleMinutes { get; set; } = 150;
    public bool WrapRows { get; set; }

    public ChannelItem? Channel => Row >= 0 && Row < _channels.Count ? _channels[Row] : null;
    public Programme? Programme => Channel is { } c ? At(c.Id, CursorTime) : null;

    public static DateTime FloorHalfHour(DateTime t) => new(t.Year, t.Month, t.Day, t.Hour, t.Minute / 30 * 30, 0, t.Kind);
    private static DateTime Local(long ms) => DateTimeOffset.FromUnixTimeMilliseconds(ms).LocalDateTime;
    private static long Ms(DateTime t) => new DateTimeOffset(t).ToUnixTimeMilliseconds();

    public bool HasProgrammes(long channelId) => _cache.ContainsKey(channelId);
    public void SetProgrammes(long channelId, List<Programme> list) => _cache[channelId] = list;
    public void ForgetProgrammes() => _cache.Clear();
    public IReadOnlyList<Programme> ProgrammesOf(long channelId) => _cache.TryGetValue(channelId, out var l) ? l : Array.Empty<Programme>();

    public Programme? At(long channelId, DateTime t)
    {
        if (!_cache.TryGetValue(channelId, out var list)) return null;
        var ms = Ms(t);
        return list.FirstOrDefault(p => p.Start <= ms && p.Stop > ms);
    }

    public void SetChannels(IReadOnlyList<ChannelItem> channels)
    {
        // The same channels in the same order, as after moving one by hand: stay where you are.
        if (channels.Count == _channels.Count && channels.Select(c => c.Id).SequenceEqual(_channels.Select(c => c.Id))) { _channels = channels; return; }
        var keep = Channel?.Id;
        _channels = channels;
        Row = 0; Top = 0;
        CursorTime = _now(); WindowStart = FloorHalfHour(_now());
        var listed = channels.Select(c => c.Id).ToHashSet();
        foreach (var id in _cache.Keys.Where(id => !listed.Contains(id)).ToList()) _cache.Remove(id);
        if (keep != null) SelectChannel(keep.Value);
    }

    /// <summary>Puts the view somewhere else, as dragging or the wheel does: the cursor keeps its place on screen.</summary>
    public void Show(int top, DateTime start)
    {
        top = Math.Clamp(top, 0, Math.Max(0, _channels.Count - Math.Max(1, VisibleRows)));
        if (start < _now().AddDays(-7) || start > _now().AddDays(7)) start = WindowStart;
        if (start != WindowStart) CursorTime = start > _now() ? start.AddMinutes(1) : _now();
        Row = Math.Clamp(Row + (top - Top), 0, Math.Max(0, _channels.Count - 1));
        (Top, WindowStart) = (top, start);
    }

    /// <summary>The same channels in a new order, while one is being carried by hand.</summary>
    public void Reorder(IReadOnlyList<ChannelItem> channels, int row) { _channels = channels; Row = row; }

    public void SelectChannel(long id)
    {
        for (var i = 0; i < _channels.Count; i++) if (_channels[i].Id == id) { Row = i; break; }
        EnsureVisible();
    }

    public void ResetTime() { CursorTime = _now(); WindowStart = FloorHalfHour(_now()); }

    /// <summary>Once a minute: keeps the window from falling behind the clock.</summary>
    public void Tick()
    {
        var start = FloorHalfHour(_now());
        if (WindowStart < start && CursorTime <= _now()) { WindowStart = start; CursorTime = _now(); }
    }

    public void EnsureVisible()
    {
        var rows = Math.Max(1, VisibleRows);
        if (Row < Top) Top = Row;
        if (Row >= Top + rows) Top = Row - rows + 1;
        Top = Math.Clamp(Top, 0, Math.Max(0, _channels.Count - rows));
    }

    public void MoveRow(int delta)
    {
        if (_channels.Count == 0) return;
        // Pages, Home and End stop at the ends; a single step round the end is the wrap.
        Row = Math.Abs(delta) == 1 ? ListStep.Move(Row, delta, _channels.Count, WrapRows) : Math.Clamp(Row + delta, 0, _channels.Count - 1);
        EnsureVisible();
    }

    public TimeResult MoveTime(int direction)
    {
        if (Channel is not { } c) return direction < 0 ? TimeResult.LeftEdge : TimeResult.Moved;
        var now = _now();
        var here = At(c.Id, CursorTime);
        DateTime next;
        if (direction > 0) next = here != null ? Local(here.Stop) : CursorTime.AddMinutes(30);
        else
        {
            var onNow = here != null ? Local(here.Start) <= now && Local(here.Stop) > now : CursorTime <= now.AddMinutes(1);
            if (onNow && !c.HasCatchUp) return TimeResult.LeftEdge;
            next = here != null ? Local(here.Start).AddSeconds(-1) : CursorTime.AddMinutes(-30);
            if (At(c.Id, next) is { } before && Local(before.Stop) <= now && !c.HasCatchUp) next = now;
            if (At(c.Id, next) is { } on && Local(on.Start) <= now && Local(on.Stop) > now) next = now;
        }
        var earliest = now.AddDays(-Math.Max(1, c.Channel.ArchiveDays ?? 1));
        var latest = now.AddDays(7);
        CursorTime = next < earliest ? earliest : next > latest ? latest : next;

        var shown = VisibleMinutes;
        if (CursorTime >= WindowStart.AddMinutes(shown - 30)) WindowStart = FloorHalfHour(CursorTime).AddMinutes(-Math.Floor(shown / 60) * 30);
        else if (CursorTime < WindowStart) WindowStart = FloorHalfHour(CursorTime);
        return TimeResult.Moved;
    }

    /// <summary>Puts the cursor on a row and a time (a click). The time snaps to the start of a programme, or to now for what is on now.</summary>
    public void PlaceCursor(int row, DateTime time)
    {
        if (row < 0 || row >= _channels.Count) return;
        Row = row;
        var p = At(_channels[row].Id, time);
        var now = _now();
        CursorTime = p == null ? time : Local(p.Start) <= now && Local(p.Stop) > now ? now : Local(p.Start).AddSeconds(1);
        EnsureVisible();
    }
}
