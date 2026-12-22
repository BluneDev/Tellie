using System.Text;
using System.Text.Json;
using Tellie.Core.Models;

namespace Tellie.Core.Dispatcharr;

/// <summary>What a Dispatcharr API key may do: <see cref="Ok"/> = record on the server.</summary>
public enum DispatcharrAccess { Ok, KeyRefused, NoRecordings, Unreachable }

/// <summary>A recording on the Dispatcharr server; times in Unix ms.</summary>
public sealed record ServerRecording(int Id, int ChannelId, long Start, long End, string? Status, string? Title, string? Description, string? ChannelName);

/// <summary>A channel as the API knows it. <see cref="TvgId"/> is its guide id (the M3U output may number channels instead).</summary>
public sealed record DispatcharrChannel(int Id, string? TvgId);

/// <summary>Any answer from the API that is not a success.</summary>
public sealed class DispatcharrException(int code) : Exception($"Dispatcharr answered {code}.")
{
    public int Code { get; } = code;
}

/// <summary>
/// Dispatcharr's REST API, used for recordings only: channels and the guide come from its M3U and XMLTV outputs, which need no
/// login. The key goes in a header, never in an address or a log, and redirects are not followed so it cannot be passed on.
/// </summary>
public sealed class DispatcharrClient(HttpClient http, string address, string key)
{
    /// <summary>For the calls that carry the key.</summary>
    public static readonly HttpClient NoRedirects = new(new SocketsHttpHandler { AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(20) };

    public string Base { get; } = BaseOf(address);

    /// <summary>A typed address cut back to scheme://host[:port]: a pasted output link, a trailing slash or no scheme.</summary>
    public static string BaseOf(string address)
    {
        var a = (address ?? "").Trim();
        if (!a.Contains("://", StringComparison.Ordinal)) a = "http://" + a;
        return Uri.TryCreate(a, UriKind.Absolute, out var u) && u.Host.Length > 0 ? u.GetLeftPart(UriPartial.Authority) : a.TrimEnd('/');
    }

    public static string PlaylistUrl(string address) => BaseOf(address) + "/output/m3u";
    public static string GuideUrl(string address) => BaseOf(address) + "/output/epg";
    public string FileUrl(int id) => $"{Base}/api/channels/recordings/{id}/file/";
    public IReadOnlyDictionary<string, string> Headers => new Dictionary<string, string> { ["X-API-Key"] = key };

    /// <summary>A recording's status here, or null when it was cancelled and is to be treated as gone.</summary>
    public static (RecStatus Status, string? Reason)? StatusOf(string? status, long end, long now) => status switch
    {
        null or "scheduled" => (end > now ? RecStatus.Scheduled : RecStatus.Missed, null),
        "recording" => (RecStatus.Recording, null),
        "completed" => (RecStatus.Done, null),
        "interrupted" => (RecStatus.Stopped, "Stopped on the server."),
        "stopped" => (RecStatus.Stopped, null),
        "error" or "failed" => (RecStatus.Failed, "Failed on the server."),
        "skipped" => (RecStatus.Skipped, null),
        "cancelled" => null,
        _ => (end > now ? RecStatus.Scheduled : RecStatus.Done, null),
    };

    public async Task<DispatcharrAccess> CheckAsync(CancellationToken ct = default)
    {
        try
        {
            await CallAsync(HttpMethod.Get, "accounts/users/me/", null, ct).ConfigureAwait(false);
            try { await CallAsync(HttpMethod.Get, "channels/recordings/", null, ct).ConfigureAwait(false); return DispatcharrAccess.Ok; }
            catch (DispatcharrException e) when (e.Code is 401 or 403) { return DispatcharrAccess.NoRecordings; }
        }
        catch (DispatcharrException e) { return e.Code is 401 or 403 ? DispatcharrAccess.KeyRefused : DispatcharrAccess.Unreachable; }
        catch (Exception e) when (Unreachable(e, ct)) { return DispatcharrAccess.Unreachable; }
    }

    /// <summary>Whether this is the server not answering (rather than the caller giving up).</summary>
    public static bool Unreachable(Exception e, CancellationToken ct = default) =>
        !ct.IsCancellationRequested && e is HttpRequestException or TaskCanceledException or JsonException or IOException or UriFormatException;

    /// <summary>Channel uuid (the last part of its stream link) to the API's channel.</summary>
    public async Task<Dictionary<string, DispatcharrChannel>> ChannelsAsync(CancellationToken ct = default)
    {
        var map = new Dictionary<string, DispatcharrChannel>(StringComparer.OrdinalIgnoreCase);
        foreach (var c in await ListAsync("channels/channels/", ct).ConfigureAwait(false))
            if (Str(c, "uuid") is { } uuid && Int(c, "id") is { } id) map[uuid] = new DispatcharrChannel(id, Str(c, "tvg_id"));
        return map;
    }

    public async Task<int> RecordAsync(int channelId, long startMs, long endMs, CancellationToken ct = default)
    {
        var made = await CallAsync(HttpMethod.Post, "channels/recordings/", new { channel = channelId, start_time = Iso(startMs), end_time = Iso(endMs) }, ct).ConfigureAwait(false);
        return made is { } e && Int(e, "id") is { } id ? id : throw new DispatcharrException(502);
    }

    public async Task<List<ServerRecording>> RecordingsAsync(CancellationToken ct = default)
    {
        var list = new List<ServerRecording>();
        foreach (var r in await ListAsync("channels/recordings/", ct).ConfigureAwait(false))
        {
            var custom = Obj(r, "custom_properties");
            var programme = custom is { } c1 ? Obj(c1, "program") : null;
            var channel = custom is { } c2 ? Obj(c2, "channel") : null;
            if (Int(r, "id") is not { } id || Int(r, "channel") is not { } ch || Time(Str(r, "start_time")) is not { } start || Time(Str(r, "end_time")) is not { } end) continue;
            list.Add(new ServerRecording(id, ch, start, end, custom is { } c ? Str(c, "status") : null,
                programme is { } p ? Str(p, "title") : null, programme is { } d ? Str(d, "description") : null,
                (channel is { } n ? Str(n, "name") : null) ?? (custom is { } c3 ? Str(c3, "channel_name") : null)));
        }
        return list;
    }

    public Task DeleteAsync(int id, CancellationToken ct = default) => CallAsync(HttpMethod.Delete, $"channels/recordings/{id}/", null, ct);

    /// <summary>Ends a running recording early; the server keeps what it saved.</summary>
    public Task StopAsync(int id, CancellationToken ct = default) => CallAsync(HttpMethod.Post, $"channels/recordings/{id}/stop/", new { }, ct);

    public async Task SeriesRuleAsync(string tvgId, string title, int channelId, CancellationToken ct = default)
    {
        await CallAsync(HttpMethod.Post, "channels/series-rules/", new { tvg_id = tvgId, title, title_mode = "exact", mode = "all", channel_id = channelId }, ct).ConfigureAwait(false);
        await CallAsync(HttpMethod.Post, "channels/series-rules/evaluate/", new { }, ct).ConfigureAwait(false);
    }

    public Task RemoveSeriesRuleAsync(string tvgId, string title, CancellationToken ct = default) =>
        CallAsync(HttpMethod.Delete, $"channels/series-rules/?tvg_id={Uri.EscapeDataString(tvgId)}&title={Uri.EscapeDataString(title)}", null, ct);

    private async Task<JsonElement?> CallAsync(HttpMethod method, string path, object? body, CancellationToken ct)
    {
        using var req = new HttpRequestMessage(method, path.StartsWith(Base + "/", StringComparison.OrdinalIgnoreCase) ? path : $"{Base}/api/{path}");
        req.Headers.TryAddWithoutValidation("X-API-Key", key);
        req.Headers.TryAddWithoutValidation("Accept", "application/json");
        if (body != null) req.Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json");
        using var resp = await http.SendAsync(req, ct).ConfigureAwait(false);
        if (!resp.IsSuccessStatusCode) throw new DispatcharrException((int)resp.StatusCode);
        var text = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(text)) return null;
        using var doc = JsonDocument.Parse(text);
        return doc.RootElement.Clone();
    }

    /// <summary>A list answer, plain or in pages. A "next" page on another host is not followed: the key would go with it.</summary>
    private async Task<List<JsonElement>> ListAsync(string path, CancellationToken ct)
    {
        var all = new List<JsonElement>();
        string? next = path;
        for (var page = 0; page < 200 && next != null; page++)
        {
            var answer = await CallAsync(HttpMethod.Get, next, null, ct).ConfigureAwait(false);
            next = null;
            if (answer is not { } a) break;
            if (a.ValueKind == JsonValueKind.Array) { all.AddRange(a.EnumerateArray()); break; }
            if (a.ValueKind != JsonValueKind.Object) break;
            if (a.TryGetProperty("results", out var results) && results.ValueKind == JsonValueKind.Array) all.AddRange(results.EnumerateArray());
            if (Str(a, "next") is { } more && more.StartsWith(Base + "/", StringComparison.OrdinalIgnoreCase)) next = more;
        }
        return all.Where(e => e.ValueKind == JsonValueKind.Object).ToList();
    }

    private static string Iso(long ms) => DateTimeOffset.FromUnixTimeMilliseconds(ms).UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ssZ", System.Globalization.CultureInfo.InvariantCulture);
    private static long? Time(string? s) => DateTimeOffset.TryParse(s, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AssumeUniversal, out var t) ? t.ToUnixTimeMilliseconds() : null;
    private static string? Str(JsonElement o, string k) => o.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
    private static int? Int(JsonElement o, string k) => o.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var i) ? i : null;
    private static JsonElement? Obj(JsonElement o, string k) => o.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.Object ? v : null;
}
