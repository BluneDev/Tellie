using System.Text.RegularExpressions;

namespace Tellie.Core.Vod;

/// <summary>A film's or series' trailer: a web page to open, or (<see cref="IsFile"/>) a stored stream link Tellie plays itself.</summary>
public sealed record Trailer(string Address, bool IsFile);

/// <summary>What a provider, a server or TMDB calls a trailer, made safe to hand to the browser: nothing but a web page is ever opened.</summary>
public static partial class Trailers
{
    [GeneratedRegex(@"\A[A-Za-z0-9_-]{11}\z")]
    private static partial Regex Id();

    /// <summary>A YouTube video's id, or any of its addresses, as one watch address; null for anything else.</summary>
    public static string? YouTube(string? raw)
    {
        var text = raw?.Trim() ?? "";
        if (Id().IsMatch(text)) return Watch(text);
        if (!text.Contains("://")) text = "https://" + text;
        if (!Uri.TryCreate(text, UriKind.Absolute, out var u) || u.Scheme is not ("http" or "https")) return null;
        var host = u.Host.StartsWith("www.", StringComparison.Ordinal) || u.Host.StartsWith("m.", StringComparison.Ordinal) ? u.Host[(u.Host.IndexOf('.') + 1)..] : u.Host;
        var path = u.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
        string? id = host switch
        {
            "youtu.be" => path.FirstOrDefault(),
            "youtube.com" or "youtube-nocookie.com" when path is ["embed" or "shorts" or "v", var after, ..] => after,
            "youtube.com" => u.Query.TrimStart('?').Split('&').FirstOrDefault(q => q.StartsWith("v=", StringComparison.Ordinal))?[2..],
            _ => null,
        };
        return id != null && Id().IsMatch(id) ? Watch(id) : null;
    }

    /// <summary>A trailer link from a media server: a YouTube one tidied, any other http or https page as it is.</summary>
    public static string? Web(string? raw) =>
        !Uri.TryCreate(raw?.Trim(), UriKind.Absolute, out var u) || u.Scheme is not ("http" or "https") ? null : YouTube(u.AbsoluteUri) ?? u.AbsoluteUri;

    private static string Watch(string id) => "https://www.youtube.com/watch?v=" + id;
}
