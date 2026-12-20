using Tellie.Core.Models;

namespace Tellie.Core.Channels;

public sealed record QuickGuideRow(Channel Channel, string NowTitle, string NextTitle, bool IsCurrent);

/// <summary>The few channels shown in the quick guide while watching: a window of the list around the channel on screen, with what is on now and next.</summary>
public static class QuickGuideRows
{
    public static IReadOnlyList<QuickGuideRow> Build(IReadOnlyList<Channel> channels, Func<long, (Programme? Now, Programme? Next)> nowNext, long selectedChannelId, int window)
    {
        if (channels.Count == 0 || window <= 0) return Array.Empty<QuickGuideRow>();
        var count = Math.Min(window, channels.Count);
        var at = channels.ToList().FindIndex(c => c.Id == selectedChannelId);
        var first = at < 0 ? 0 : Math.Clamp(at - count / 2, 0, channels.Count - count);
        return channels.Skip(first).Take(count).Select(c =>
        {
            var (now, next) = nowNext(c.Id);
            return new QuickGuideRow(c, now?.Title ?? "", next?.Title ?? "", c.Id == selectedChannelId);
        }).ToList();
    }
}
