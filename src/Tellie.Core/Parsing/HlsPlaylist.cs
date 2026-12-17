using System.Globalization;

namespace Tellie.Core.Parsing;

public sealed record HlsVariant(string Uri, long Bandwidth);
public sealed record HlsSegment(long Sequence, string Uri, double Duration);

/// <summary>Minimal HLS playlist reader, enough to follow a live channel and save its segments.</summary>
public sealed class HlsPlaylist
{
    public bool IsMaster => Variants.Count > 0;
    public List<HlsVariant> Variants { get; } = new();
    public List<HlsSegment> Segments { get; } = new();
    public long MediaSequence { get; private set; }
    public double TargetDuration { get; private set; } = 6;
    public bool EndList { get; private set; }
    /// <summary>True when segments are encrypted (EXT-X-KEY other than NONE): these cannot be saved as plain .ts.</summary>
    public bool Encrypted { get; private set; }
    /// <summary>True when audio or subtitles are separate renditions the segments alone do not carry.</summary>
    public bool HasSeparateRenditions { get; private set; }

    public static HlsPlaylist Parse(string text, Uri baseUri)
    {
        var p = new HlsPlaylist();
        double pendingDuration = 0;
        long pendingBandwidth = -1;
        var seq = 0L;
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0) continue;
            if (line.StartsWith("#EXT-X-MEDIA-SEQUENCE:", StringComparison.Ordinal)) { long.TryParse(line[22..], out seq); p.MediaSequence = seq; }
            else if (line.StartsWith("#EXT-X-TARGETDURATION:", StringComparison.Ordinal)) { if (double.TryParse(line[22..], NumberStyles.Float, CultureInfo.InvariantCulture, out var t)) p.TargetDuration = t; }
            else if (line.StartsWith("#EXT-X-ENDLIST", StringComparison.Ordinal)) p.EndList = true;
            else if (line.StartsWith("#EXT-X-KEY:", StringComparison.Ordinal)) { if (!line.Contains("METHOD=NONE", StringComparison.Ordinal)) p.Encrypted = true; }
            else if (line.StartsWith("#EXT-X-MEDIA:", StringComparison.Ordinal)) { if (line.Contains("TYPE=AUDIO", StringComparison.Ordinal) && line.Contains("URI=", StringComparison.Ordinal) || line.Contains("TYPE=SUBTITLES", StringComparison.Ordinal)) p.HasSeparateRenditions = true; }
            else if (line.StartsWith("#EXT-X-STREAM-INF:", StringComparison.Ordinal))
            {
                pendingBandwidth = 0;
                var i = line.IndexOf("BANDWIDTH=", StringComparison.Ordinal);
                if (i >= 0)
                {
                    var rest = line[(i + 10)..];
                    var end = rest.IndexOfAny(new[] { ',', ' ' });
                    long.TryParse(end < 0 ? rest : rest[..end], out pendingBandwidth);
                }
            }
            else if (line.StartsWith("#EXTINF:", StringComparison.Ordinal))
            {
                var v = line[8..]; var comma = v.IndexOf(',');
                double.TryParse(comma < 0 ? v : v[..comma], NumberStyles.Float, CultureInfo.InvariantCulture, out pendingDuration);
            }
            else if (line[0] == '#') continue;
            else
            {
                var uri = new Uri(baseUri, line).ToString();
                if (pendingBandwidth >= 0) { p.Variants.Add(new HlsVariant(uri, pendingBandwidth)); pendingBandwidth = -1; }
                else { p.Segments.Add(new HlsSegment(seq++, uri, pendingDuration)); pendingDuration = 0; }
            }
        }
        return p;
    }

    public HlsVariant? Best => Variants.OrderByDescending(v => v.Bandwidth).FirstOrDefault();
}
