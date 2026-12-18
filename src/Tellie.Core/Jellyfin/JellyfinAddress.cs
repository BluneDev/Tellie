using System.Text.RegularExpressions;

namespace Tellie.Core.Jellyfin;

/// <summary>Turns what a person typed for a server address into the address the API lives at.</summary>
public static class JellyfinAddress
{
    /// <summary>
    /// "nas:8096", "http://nas:8096/" and a link copied from the web app's address bar
    /// ("https://host/web/index.html#/home") all become scheme://host[:port][/path].
    /// </summary>
    public static string Base(string typed)
    {
        var t = (typed ?? "").Trim();
        var hash = t.IndexOf('#');
        if (hash >= 0) t = t[..hash];
        t = Regex.Replace(t, "/web(/.*)?$", "", RegexOptions.IgnoreCase).TrimEnd('/');
        return t.Contains("://") ? t : "http://" + t;
    }

    /// <summary>Emby has the same API under /emby; "nas:8096" and "nas:8096/emby" both work.</summary>
    public static string EmbyBase(string typed)
    {
        var b = Base(typed);
        return (b.EndsWith("/emby", StringComparison.OrdinalIgnoreCase) ? b[..^5] : b) + "/emby";
    }
}
