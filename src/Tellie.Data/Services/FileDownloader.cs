using System.Net;
using System.Net.Http.Headers;
using Tellie.Core.Net;

namespace Tellie.Data.Services;

public sealed class DownloadException(string message) : Exception(message);

/// <summary>
/// Saves a film or episode to disk. Writes to "name.part" and renames when complete, so a half file is never taken
/// for a whole one, and asking again carries on where it stopped.
/// </summary>
public static class FileDownloader
{
    public static readonly TimeSpan StallLimit = TimeSpan.FromSeconds(60);

    public static async Task DownloadAsync(HttpClient http, string url, string path, string? userAgent,
        IProgress<(long Done, long? Total)>? progress, CancellationToken ct)
    {
        var part = path + ".part";
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);

        if (Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.IsFile)
        {
            await using (var source = File.OpenRead(uri.LocalPath))
            await using (var target = File.Create(part))
                await CopyAsync(source, target, 0, source.Length, progress, ct).ConfigureAwait(false);
            File.Move(part, path, overwrite: true);
            return;
        }
        if (uri != null && uri.AbsolutePath.EndsWith(".m3u8", StringComparison.OrdinalIgnoreCase)) throw NotAFile();

        var have = File.Exists(part) ? new FileInfo(part).Length : 0;
        var response = await SendAsync(http, url, userAgent, have, ct).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.RequestedRangeNotSatisfiable)
        {
            response.Dispose();
            have = 0;
            response = await SendAsync(http, url, userAgent, 0, ct).ConfigureAwait(false);
        }
        using (response)
        {
            if (!response.IsSuccessStatusCode) throw new DownloadException($"The server refused the download ({(int)response.StatusCode} {response.ReasonPhrase}).");
            var type = response.Content.Headers.ContentType?.MediaType ?? "";
            if (type.Contains("mpegurl", StringComparison.OrdinalIgnoreCase)) throw NotAFile();
            if (type.StartsWith("text/", StringComparison.OrdinalIgnoreCase))
                throw new DownloadException("The server sent a web page instead of the video. Your connection limit may be reached.");

            if (response.StatusCode != HttpStatusCode.PartialContent) have = 0; // the whole file is coming again
            long? total = response.Content.Headers.ContentLength is long length ? have + length : null;

            long done;
            await using (var target = new FileStream(part, have > 0 ? FileMode.Append : FileMode.Create, FileAccess.Write, FileShare.Read))
            {
                await using var body = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
                done = await CopyAsync(body, target, have, total, progress, ct).ConfigureAwait(false);
            }
            if (done == 0) throw new DownloadException("The server sent an empty file.");
            if (total != null && done < total) throw new DownloadException("The connection dropped before the end. Download it again to carry on.");
        }
        File.Move(part, path, overwrite: true);
    }

    private static DownloadException NotAFile() => new("This title is delivered as a stream rather than a file, so it can't be downloaded.");

    private static async Task<HttpResponseMessage> SendAsync(HttpClient http, string url, string? userAgent, long from, CancellationToken ct)
    {
        var (response, _) = await Redirects.SendAsync(http, new Uri(url), address =>
        {
            var request = new HttpRequestMessage(HttpMethod.Get, address);
            if (!string.IsNullOrEmpty(userAgent)) request.Headers.TryAddWithoutValidation("User-Agent", userAgent);
            if (from > 0) request.Headers.Range = new RangeHeaderValue(from, null);
            return request;
        }, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        return response;
    }

    private static async Task<long> CopyAsync(Stream from, Stream to, long done, long? total, IProgress<(long, long?)>? progress, CancellationToken ct)
    {
        var buffer = new byte[128 * 1024];
        using var stall = CancellationTokenSource.CreateLinkedTokenSource(ct);
        while (true)
        {
            stall.CancelAfter(StallLimit);
            int read;
            try { read = await from.ReadAsync(buffer, stall.Token).ConfigureAwait(false); }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested) { throw new DownloadException("The server stopped sending. Download it again to carry on."); }
            catch (IOException) { return done; } // dropped: the length check reports it
            if (read == 0) return done;
            await to.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
            done += read;
            progress?.Report((done, total));
        }
    }
}
