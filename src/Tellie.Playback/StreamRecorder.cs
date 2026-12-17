using Tellie.Core.Net;
using Tellie.Core.Parsing;
using Microsoft.Extensions.Logging;

namespace Tellie.Playback;

public sealed record RecordOutcome(long Bytes, int Reconnects, bool ReachedEnd, string? Problem);

/// <summary>Saves a stream to a file without re-encoding: plain TS over HTTP, or the segments of an unencrypted HLS channel.</summary>
public sealed class StreamRecorder
{
    private readonly HttpClient _http;
    private readonly ILogger? _log;
    private const string DefaultAgent = "VLC/3.0.20 LibVLC/3.0.20";

    public StreamRecorder(HttpClient http, ILogger? log = null) { _http = http; _log = log; }

    /// <summary>
    /// Records until <paramref name="stopAt"/> or until cancelled. Cancellation is a normal way to stop: whatever was
    /// written is kept and the outcome is returned, not thrown.
    /// </summary>
    public async Task<RecordOutcome> RecordAsync(string url, string path, DateTimeOffset? stopAt, string? userAgent, CancellationToken ct, Action<long>? progress = null)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        if (stopAt is { } end) { var left = end - DateTimeOffset.UtcNow; if (left <= TimeSpan.Zero) return new(0, 0, true, null); cts.CancelAfter(left); }
        var agent = string.IsNullOrWhiteSpace(userAgent) ? DefaultAgent : userAgent;
        long bytes = 0; var reconnects = 0; string? problem = null;
        try
        {
            await using var file = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.Read, 1 << 16, useAsync: true);
            if (LooksLikeHls(url)) (bytes, reconnects, problem) = await RecordHlsAsync(url, file, agent, cts.Token, progress);
            else (bytes, reconnects, problem) = await RecordTsAsync(url, file, agent, cts.Token, progress);
            await file.FlushAsync(CancellationToken.None);
        }
        catch (OperationCanceledException) { /* stopped on purpose */ }
        catch (Exception ex) when (ex is IOException or HttpRequestException or UnauthorizedAccessException)
        {
            _log?.LogWarning(ex, "Recording failed");
            problem = ex is HttpRequestException ? "The provider refused or dropped the stream: " + ex.Message : ex.Message;
        }
        return new(bytes, reconnects, ct.IsCancellationRequested || stopAt != null && DateTimeOffset.UtcNow >= stopAt, problem);
    }

    private static bool LooksLikeHls(string url) => url.Split('?')[0].EndsWith(".m3u8", StringComparison.OrdinalIgnoreCase);

    private async Task<Stream> OpenAsync(string url, string agent, CancellationToken ct)
    {
        var (resp, _) = await SendAsync(url, agent, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        resp.EnsureSuccessStatusCode();
        return await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
    }

    private Task<(HttpResponseMessage, Uri)> SendAsync(string url, string agent, HttpCompletionOption completion, CancellationToken ct) =>
        Redirects.SendAsync(_http, new Uri(url), address =>
        {
            var req = new HttpRequestMessage(HttpMethod.Get, address);
            req.Headers.TryAddWithoutValidation("User-Agent", agent);
            return req;
        }, completion, ct);

    private async Task<(long, int, string?)> RecordTsAsync(string url, Stream file, string agent, CancellationToken ct, Action<long>? progress)
    {
        using var src = new ReconnectingStream(c => OpenAsync(url, agent, c), log: _log);
        var buf = new byte[1 << 16]; long total = 0;
        try
        {
            int n;
            while ((n = await src.ReadAsync(buf.AsMemory(), ct).ConfigureAwait(false)) > 0)
            {
                await file.WriteAsync(buf.AsMemory(0, n), CancellationToken.None).ConfigureAwait(false);
                total += n; progress?.Invoke(total);
            }
        }
        catch (OperationCanceledException) { }
        return (total, src.Reconnects, total == 0 && !ct.IsCancellationRequested ? "Nothing could be read from the stream." : null);
    }

    private async Task<(long, int, string?)> RecordHlsAsync(string url, Stream file, string agent, CancellationToken ct, Action<long>? progress)
    {
        long total = 0; var failures = 0; long lastSeq = long.MinValue;
        var playlistUrl = url;
        try
        {
            while (!ct.IsCancellationRequested)
            {
                var (text, address) = await GetTextAsync(playlistUrl, agent, ct).ConfigureAwait(false);
                var pl = HlsPlaylist.Parse(text, address);
                if (pl.IsMaster) { playlistUrl = pl.Best!.Uri; continue; }
                if (pl.Encrypted) return (total, 0, "This channel is encrypted, so it cannot be recorded.");
                if (pl.HasSeparateRenditions && total == 0) _log?.LogWarning("HLS channel has separate audio renditions; the recording may have no sound");
                foreach (var seg in pl.Segments)
                {
                    if (seg.Sequence <= lastSeq) continue;
                    try
                    {
                        using var s = await OpenAsync(seg.Uri, agent, ct).ConfigureAwait(false);
                        var buf = new byte[1 << 16]; int n;
                        while ((n = await s.ReadAsync(buf.AsMemory(), ct).ConfigureAwait(false)) > 0)
                        { await file.WriteAsync(buf.AsMemory(0, n), CancellationToken.None).ConfigureAwait(false); total += n; }
                        progress?.Invoke(total); lastSeq = seg.Sequence; failures = 0;
                    }
                    catch (HttpRequestException) when (++failures < 5) { lastSeq = seg.Sequence; } // skip a segment that has gone
                }
                if (pl.EndList) break;
                await Task.Delay(TimeSpan.FromSeconds(Math.Clamp(pl.TargetDuration / 2, 1, 10)), ct).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) { }
        return (total, 0, total == 0 && !ct.IsCancellationRequested ? "Nothing could be read from the stream." : null);
    }

    /// <summary>The playlist and the address it came from: its segments are listed relative to that.</summary>
    private async Task<(string, Uri)> GetTextAsync(string url, string agent, CancellationToken ct)
    {
        var (response, address) = await SendAsync(url, agent, HttpCompletionOption.ResponseContentRead, ct).ConfigureAwait(false);
        using var resp = response;
        resp.EnsureSuccessStatusCode();
        return (await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false), address);
    }
}
