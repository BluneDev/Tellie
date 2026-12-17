using System.Globalization;
using System.Xml;
using Tellie.Core.Models;

namespace Tellie.Core.Parsing;

/// <summary>
/// Streaming XMLTV reader. Never loads the document into a DOM: XMLTV files are very large.
/// Programmes outside the keep window are dropped as they are read.
/// </summary>
public static class XmltvParser
{
    public sealed record Options(DateTimeOffset? KeepFrom = null, DateTimeOffset? KeepUntil = null, int OffsetMinutes = 0);

    public static void Parse(Stream stream, Action<EpgChannel> onChannel, Action<Programme> onProgramme, Options? options = null)
    {
        options ??= new Options();
        var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Ignore, IgnoreWhitespace = true, XmlResolver = null, CheckCharacters = false };
        using var r = XmlReader.Create(stream, settings);
        r.Read();
        while (r.ReadState == ReadState.Interactive)
        {
            if (r.NodeType == XmlNodeType.Element && r.Name == "channel") { ReadChannel(r, onChannel); }
            else if (r.NodeType == XmlNodeType.Element && r.Name == "programme") { ReadProgramme(r, onProgramme, options); }
            else r.Read();
        }
    }

    /// <summary>
    /// Walks the children of the current element. The handler must consume the child (Skip or Read*String),
    /// which leaves the reader on the next node. On return the reader is past the parent element.
    /// </summary>
    private static void Children(XmlReader r, Action<string> onChild)
    {
        if (r.IsEmptyElement) { r.Read(); return; }
        var depth = r.Depth;
        r.Read();
        // ReadState (not EOF) is checked: after a malformed document the reader is in the Error state, where EOF is false.
        while (r.ReadState == ReadState.Interactive && r.Depth > depth)
        {
            if (r.NodeType == XmlNodeType.Element) onChild(r.Name);
            else r.Read();
        }
        if (r.ReadState == ReadState.Interactive && r.NodeType == XmlNodeType.EndElement) r.Read();
    }

    /// <summary>Element text. Malformed or truncated XML throws <see cref="XmlException"/> to the caller.</summary>
    private static string Text(XmlReader r) => r.ReadElementContentAsString().Trim();

    private static void ReadChannel(XmlReader r, Action<EpgChannel> onChannel)
    {
        var id = r.GetAttribute("id") ?? "";
        var names = new List<string>();
        string? icon = null;
        Children(r, name =>
        {
            if (name == "display-name") { var t = Text(r); if (t.Length > 0) names.Add(t); }
            else if (name == "icon") { icon ??= r.GetAttribute("src"); r.Skip(); }
            else r.Skip();
        });
        if (id.Length == 0) return;
        if (names.Count == 0) names.Add(id);
        foreach (var n in names.Distinct())
            onChannel(new EpgChannel { XmltvId = id, DisplayName = n, NormalisedName = Epg.NameNormaliser.Normalise(n), Icon = icon });
    }

    private static void ReadProgramme(XmlReader r, Action<Programme> onProgramme, Options o)
    {
        var channel = r.GetAttribute("channel") ?? "";
        var start = ParseTime(r.GetAttribute("start"));
        var stop = ParseTime(r.GetAttribute("stop"));
        string? title = null, desc = null, ep = null, icon = null;
        int? age = null;
        Children(r, name =>
        {
            switch (name)
            {
                case "title": { var t = Text(r); title ??= t; break; }
                case "desc": { var t = Text(r); desc ??= t; break; }
                case "episode-num":
                    {
                        var sys = r.GetAttribute("system");
                        var v = Text(r);
                        if (ep == null || sys == "onscreen") ep = v;
                        break;
                    }
                case "icon": icon ??= r.GetAttribute("src"); r.Skip(); break;
                case "rating":
                    {
                        string? value = null;
                        Children(r, n2 => { if (n2 == "value") value ??= Text(r); else r.Skip(); });
                        age ??= AgeFromRating(value);
                        break;
                    }
                default: r.Skip(); break;
            }
        });
        if (start == null || channel.Length == 0 || string.IsNullOrEmpty(title)) return;
        var s = start.Value.AddMinutes(o.OffsetMinutes);
        var e = (stop ?? start.Value.AddMinutes(30)).AddMinutes(o.OffsetMinutes);
        if (o.KeepFrom is { } kf && e < kf) return;
        if (o.KeepUntil is { } ku && s > ku) return;
        onProgramme(new Programme
        {
            XmltvId = channel,
            Start = s.ToUnixTimeMilliseconds(),
            Stop = e.ToUnixTimeMilliseconds(),
            Title = title!,
            Desc = string.IsNullOrEmpty(desc) ? null : desc,
            EpisodeNum = ep,
            Icon = icon,
            AgeRating = age,
        });
    }

    public static int? AgeFromRating(string? v)
    {
        if (string.IsNullOrWhiteSpace(v)) return null;
        v = v.Trim().ToUpperInvariant();
        var digits = new string(v.Where(char.IsDigit).ToArray());
        if (digits.Length > 0 && int.TryParse(digits, out var n) && n is >= 0 and <= 21) return n;
        return v switch
        {
            "G" or "TV-G" or "TV-Y" or "U" or "UC" => 0,
            "TV-Y7" => 7,
            "PG" or "TV-PG" => 8,
            "TV-14" => 14,
            "PG-13" => 13,
            "R" or "TV-MA" or "NC-17" or "X" => 18,
            _ => null,
        };
    }

    /// <summary>XMLTV time: "20240131183000 +0100", "20240131183000" (UTC), or with a trailing "Z".</summary>
    public static DateTimeOffset? ParseTime(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return null;
        s = s.Trim();
        var sp = s.IndexOf(' ');
        var stamp = sp > 0 ? s[..sp] : s;
        var zone = sp > 0 ? s[(sp + 1)..].Trim() : "";
        if (stamp.EndsWith('Z')) stamp = stamp[..^1];
        string[] formats = { "yyyyMMddHHmmss", "yyyyMMddHHmm", "yyyyMMdd" };
        if (!DateTime.TryParseExact(stamp, formats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var dt)) return null;
        var offset = TimeSpan.Zero;
        if (zone.Length >= 5 && (zone[0] == '+' || zone[0] == '-')
            && int.TryParse(zone.AsSpan(1, 2), out var hh) && int.TryParse(zone.AsSpan(3, 2), out var mm))
        {
            offset = new TimeSpan(hh, mm, 0);
            if (zone[0] == '-') offset = -offset;
        }
        return new DateTimeOffset(DateTime.SpecifyKind(dt, DateTimeKind.Unspecified), offset);
    }
}
