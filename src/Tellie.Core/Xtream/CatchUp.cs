using System.Globalization;
using Tellie.Core.Models;

namespace Tellie.Core.Xtream;

/// <summary>
/// Builds the address of a past programme ("catch-up" or "timeshift"). The result keeps the login tokens
/// (<see cref="UrlTokens"/>) so it is safe to store; resolve it with <see cref="UrlTokens.Resolve(string, Provider)"/> to play.
/// </summary>
public static class CatchUp
{
    public static string? Build(Provider p, Channel ch, DateTimeOffset start, DateTimeOffset stop, DateTimeOffset now)
    {
        if (!ch.HasCatchUp) return null;
        start = start.AddMinutes(p.CatchUpOffsetMinutes);
        var seconds = Math.Max(60, (long)Math.Ceiling((stop - start).TotalSeconds));
        if (p.Type == ProviderType.Xtream)
        {
            var ext = p.StreamFormat == StreamFormat.Hls ? "m3u8" : "ts";
            return XtreamClient.CatchUpUrl(p.Url, UrlTokens.User, UrlTokens.Pass, ch.RemoteId, start, (int)Math.Ceiling(seconds / 60.0), ext);
        }
        if (string.IsNullOrEmpty(ch.CatchupSource)) return null;
        var bar = ch.CatchupSource.IndexOf('|');
        var type = (bar < 0 ? ch.CatchupSource : ch.CatchupSource[..bar]).Trim().ToLowerInvariant();
        var template = bar < 0 ? "" : ch.CatchupSource[(bar + 1)..].Trim();
        var live = ch.StreamUrl;
        string Fill(string t) => Substitute(t, start, start.AddSeconds(seconds), now, seconds);
        switch (type)
        {
            case "append":
                return live + Fill(template);
            case "shift":
            case "timeshift":
            case "flussonic":
            case "fs":
                return template.Length > 0 ? (template.Contains("://") ? Fill(template) : live + Fill(template))
                                            : live + (live.Contains('?') ? "&" : "?") + Fill("utc=${start}&lutc=${now}");
            default: // "default", "xc" and anything else: the template is the whole address
                if (template.Length == 0) return live + (live.Contains('?') ? "&" : "?") + Fill("utc=${start}&lutc=${now}");
                return template.Contains("://") ? Fill(template) : live + Fill(template);
        }
    }

    public static string Substitute(string t, DateTimeOffset start, DateTimeOffset end, DateTimeOffset now, long seconds)
    {
        var u = start.ToUniversalTime();
        string N(long v) => v.ToString(CultureInfo.InvariantCulture);
        var map = new (string, string)[]
        {
            ("${start}", N(start.ToUnixTimeSeconds())), ("{utc}", N(start.ToUnixTimeSeconds())), ("${timestamp}", N(start.ToUnixTimeSeconds())),
            ("${end}", N(end.ToUnixTimeSeconds())), ("{utcend}", N(end.ToUnixTimeSeconds())),
            ("${now}", N(now.ToUnixTimeSeconds())), ("{lutc}", N(now.ToUnixTimeSeconds())),
            ("${duration}", N(seconds)), ("{duration}", N(seconds)), ("${offset}", N(Math.Max(0, now.ToUnixTimeSeconds() - start.ToUnixTimeSeconds()))),
            ("{Y}", u.ToString("yyyy", CultureInfo.InvariantCulture)), ("{m}", u.ToString("MM", CultureInfo.InvariantCulture)), ("{d}", u.ToString("dd", CultureInfo.InvariantCulture)),
            ("{H}", u.ToString("HH", CultureInfo.InvariantCulture)), ("{M}", u.ToString("mm", CultureInfo.InvariantCulture)), ("{S}", u.ToString("ss", CultureInfo.InvariantCulture)),
        };
        foreach (var (k, v) in map) t = t.Replace(k, v, StringComparison.Ordinal);
        return t;
    }
}
