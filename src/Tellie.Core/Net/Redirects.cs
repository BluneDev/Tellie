namespace Tellie.Core.Net;

/// <summary>
/// HttpClient follows redirects by itself except from https down to http, which some IPTV providers use for their
/// streams. LibVLC follows it, so everything else that fetches a stream does too.
/// </summary>
public static class Redirects
{
    private const int MaxHops = 5;

    /// <summary>Sends the request, following any redirect HttpClient left alone. Also returns the address that answered.</summary>
    public static async Task<(HttpResponseMessage Response, Uri Address)> SendAsync(HttpClient http, Uri url,
        Func<Uri, HttpRequestMessage> request, HttpCompletionOption completion, CancellationToken ct)
    {
        for (var hop = 0; ; hop++)
        {
            using var message = request(url);
            var response = await http.SendAsync(message, completion, ct).ConfigureAwait(false);
            var answered = response.RequestMessage?.RequestUri ?? url;
            if ((int)response.StatusCode is not (301 or 302 or 303 or 307 or 308) || response.Headers.Location is not { } location || hop >= MaxHops)
                return (response, answered);
            var next = location.IsAbsoluteUri ? location : new Uri(answered, location);
            if (next.Scheme is not ("http" or "https")) return (response, answered);
            response.Dispose();
            url = next;
        }
    }
}
