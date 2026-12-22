using Tellie.Core.Models;

namespace Tellie.Core;

/// <summary>The Home page's rows: their order, and what "Starting Soon" and "Tonight" hold.</summary>
public static class HomeRows
{
    public static readonly IReadOnlyList<(string Key, string Title)> All = new[]
    {
        ("continue", "Continue Watching"), ("sport", "Sport today"), ("favourites", "Favourite Channels"),
        ("soon", "Starting Soon"), ("tonight", "Tonight"), ("recent", "Recently Watched"),
    };

    public static string Title(string key) => All.First(r => r.Key == key).Title;

    /// <summary>The rows top to bottom: the saved order, unknown keys dropped and any missing row added at the end.</summary>
    public static List<string> Order(IEnumerable<string> saved)
    {
        var known = All.Select(r => r.Key).ToList();
        var order = saved.Where(known.Contains).Distinct().ToList();
        order.AddRange(known.Except(order));
        return order;
    }

    /// <summary><paramref name="key"/> moved to <paramref name="position"/> (1 is the top); the others keep their order.</summary>
    public static List<string> Move(IEnumerable<string> saved, string key, int position)
    {
        var order = Order(saved);
        if (!order.Remove(key)) return order;
        order.Insert(Math.Clamp(position - 1, 0, order.Count), key);
        return order;
    }

    /// <summary>This evening, 7 pm to midnight where the TV is.</summary>
    public static (DateTimeOffset From, DateTimeOffset Until) Evening(DateTimeOffset now, TimeZoneInfo zone)
    {
        var day = TimeZoneInfo.ConvertTime(now, zone).Date;
        DateTimeOffset At(DateTime local) => new(local, zone.GetUtcOffset(local));
        return (At(day.AddHours(19)), At(day.AddDays(1)));
    }

    /// <summary>Each channel's first programme of 20 minutes or more starting from <paramref name="from"/> until <paramref name="until"/>, soonest first.</summary>
    public static List<(Channel Channel, Programme Programme)> StartingIn(IReadOnlyDictionary<long, List<Programme>> guide, IEnumerable<Channel> channels,
        DateTimeOffset from, DateTimeOffset until, int limit = 20) =>
        channels.DistinctBy(c => c.Id)
            .Select(c => (Channel: c, Programme: guide.TryGetValue(c.Id, out var list)
                ? list.OrderBy(p => p.Start).FirstOrDefault(p => p.StartTime >= from && p.StartTime < until && p.Stop - p.Start >= 20 * 60_000) : null))
            .Where(x => x.Programme != null).Select(x => (x.Channel, x.Programme!))
            .OrderBy(x => x.Item2.Start).Take(limit).ToList();
}
