using System.Buffers;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace Tellie.Core.Stalker;

/// <summary>
/// A portal problem; the message is shown to the person as it is. An InvalidOperationException so the places that
/// already show sync problems to the person show this one too.
/// </summary>
public sealed class StalkerException(string message) : InvalidOperationException(message);

/// <summary>
/// The box identity a Stalker portal knows the person by. Stored as provider username = MAC and
/// password = "serial\ndeviceId[\ndeviceId2[\nmodel]]", the way the original keeps it.
/// </summary>
public sealed record StalkerLogin(string Mac, string? Serial = null, string? DeviceId = null, string? DeviceId2 = null, string? Model = null)
{
    public string? Packed()
    {
        var parts = new[] { Serial, DeviceId, DeviceId2, Model }.Select(x => (x ?? "").Trim()).ToList();
        while (parts.Count > 0 && parts[^1].Length == 0) parts.RemoveAt(parts.Count - 1);
        return parts.Count == 0 ? null : string.Join("\n", parts);
    }

    public static StalkerLogin From(string? username, string? password)
    {
        var p = (password ?? "").Split('\n', 4).Select(x => string.IsNullOrWhiteSpace(x) ? null : x.Trim()).ToArray();
        string? At(int i) => i < p.Length ? p[i] : null;
        return new StalkerLogin((username ?? "").Trim().ToUpperInvariant(), At(0), At(1), At(2), At(3));
    }
}

public static class StalkerAddress
{
    private static readonly Regex MacPattern = new("^([0-9A-F]{2}:){5}[0-9A-F]{2}$", RegexOptions.Compiled);
    public static bool IsValidMac(string mac) => MacPattern.IsMatch((mac ?? "").Trim().ToUpperInvariant());

    /// <summary>The portal root: what is left after the usual client paths (/c/, /portal.php, /stalker_portal/...).</summary>
    public static string Base(string url)
    {
        var u = (url ?? "").Trim().TrimEnd('/');
        foreach (var suffix in new[] { "/c", "/portal.php", "/server/load.php", "/stalker_portal" })
            if (u.EndsWith(suffix, StringComparison.OrdinalIgnoreCase)) u = u[..^suffix.Length].TrimEnd('/');
        return u;
    }
}

/// <summary>Saved links hold no token or MAC: <c>stalker://&lt;providerId&gt;/&lt;itv|vod&gt;?cmd=...[&amp;series=n]</c>, resolved at each play.</summary>
public sealed record StalkerLink(long ProviderId, string Module, string Cmd, int? Series = null)
{
    public const string Scheme = "stalker://";
    public static bool IsLink(string? s) => s != null && s.StartsWith(Scheme, StringComparison.Ordinal);

    public override string ToString() =>
        $"{Scheme}{ProviderId}/{Module}?cmd={Uri.EscapeDataString(Cmd)}" + (Series is int n ? $"&series={n}" : "");

    public static StalkerLink? Parse(string? s)
    {
        if (!IsLink(s)) return null;
        var rest = s![Scheme.Length..];
        var slash = rest.IndexOf('/');
        if (slash < 0 || !long.TryParse(rest[..slash], out var id)) return null;
        var after = rest[(slash + 1)..];
        var q = after.IndexOf('?');
        var module = q < 0 ? after : after[..q];
        string? cmd = null; int? series = null;
        foreach (var pair in (q < 0 ? "" : after[(q + 1)..]).Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var eq = pair.IndexOf('=');
            var key = eq < 0 ? pair : pair[..eq];
            var value = eq < 0 ? "" : Uri.UnescapeDataString(pair[(eq + 1)..]);
            if (key == "cmd") cmd = value; else if (key == "series" && int.TryParse(value, out var n)) series = n;
        }
        return cmd == null ? null : new StalkerLink(id, module, cmd, series);
    }
}

/// <summary>A row of get_all_channels: only what a channel needs, so a 50,000-channel portal stays small in memory.</summary>
public sealed class StalkerChannelRow
{
    [JsonConverter(typeof(LenientString))] public string? Id { get; set; }
    [JsonConverter(typeof(LenientString))] public string? Name { get; set; }
    [JsonConverter(typeof(LenientString))] public string? Cmd { get; set; }
    [JsonPropertyName("tv_genre_id"), JsonConverter(typeof(LenientString))] public string? Genre { get; set; }
    [JsonConverter(typeof(LenientString))] public string? Logo { get; set; }
    [JsonConverter(typeof(LenientString))] public string? Number { get; set; }
    [JsonPropertyName("xmltv_id"), JsonConverter(typeof(LenientString))] public string? XmltvId { get; set; }
}

/// <summary>Portals send numbers as strings and strings as numbers.</summary>
public sealed class LenientString : JsonConverter<string?>
{
    public override string? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        switch (reader.TokenType)
        {
            case JsonTokenType.String: return reader.GetString();
            case JsonTokenType.Number: return Encoding.UTF8.GetString(reader.HasValueSequence ? reader.ValueSequence.ToArray() : reader.ValueSpan);
            case JsonTokenType.True: return "true";
            case JsonTokenType.False: return "false";
            case JsonTokenType.StartObject or JsonTokenType.StartArray: reader.Skip(); return null;
            default: return null;
        }
    }
    public override void Write(Utf8JsonWriter writer, string? value, JsonSerializerOptions options) => writer.WriteStringValue(value);
}

/// <summary>One portal session: finds the endpoint, signs in, and signs in again once when the token stops working.</summary>
public sealed class StalkerClient
{
    public const int RateLimitRetries = 6;
    private const string MagAgent = "Mozilla/5.0 (QtEmbedded; U; Linux; C) AppleWebKit/533.3 (KHTML, like Gecko) MAG200 stbapp ver: 2 rev: 250 Safari/533.3";
    private static readonly Regex StreamUrlPattern = new(@"(?:^|\s)((?:https?|rtmp|rtsp|udp)://\S+)", RegexOptions.Compiled);

    private sealed class Expired : Exception;

    private readonly HttpClient _http;
    private readonly StalkerLogin _login;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private string? _endpoint, _token;

    /// <summary>Where the portal is: the typed address, or where that one forwards to.</summary>
    public string Base { get; private set; }
    public string Agent { get; }
    private readonly string _typed;

    public StalkerClient(HttpClient http, string portalUrl, StalkerLogin login, string? userAgent)
    {
        _http = http; _login = login; _typed = (portalUrl ?? "").Trim(); Base = StalkerAddress.Base(portalUrl!);
        Agent = string.IsNullOrWhiteSpace(userAgent) ? MagAgent : userAgent;
    }

    /// <summary>"ffmpeg http://..." and "auto http://..." give the address; null when there is none.</summary>
    public static string? CmdUrl(string? cmd) => cmd == null ? null : StreamUrlPattern.Match(cmd.Trim()) is { Success: true } m ? m.Groups[1].Value : null;

    // ---- calls --------------------------------------------------------------------------------------------------

    /// <summary>The "js" part of the answer to the given parameters (type, action, ...); Undefined when absent.</summary>
    public Task<JsonElement> CallAsync(CancellationToken ct, params (string, string)[] p) => CallAsync(p, ReadJs, ct);

    /// <summary>Every live channel in one answer; empty when the portal does not offer that (callers then page per genre).</summary>
    public Task<List<StalkerChannelRow>> AllChannelsAsync(CancellationToken ct = default) =>
        CallAsync(new[] { ("type", "itv"), ("action", "get_all_channels") }, ReadAllChannels, ct);

    private async Task<T> CallAsync<T>(IReadOnlyList<(string, string)> p, Func<HttpContent, CancellationToken, Task<T>> read, CancellationToken ct)
    {
        var (ep, tok) = await SessionAsync(null, ct).ConfigureAwait(false);
        try { return await RequestAsync(ep, tok, p, read, ct).ConfigureAwait(false); }
        catch (Expired)
        {
            // The token ran out or the portal restarted: one fresh sign-in, then give up.
            var (ep2, tok2) = await SessionAsync(tok, ct).ConfigureAwait(false);
            try { return await RequestAsync(ep2, tok2, p, read, ct).ConfigureAwait(false); }
            catch (Expired) { throw new StalkerException("The portal stopped accepting this box. Check the MAC address."); }
        }
    }

    /// <summary>The current session, or a new one if there is none or <paramref name="stale"/> is the token that just failed.</summary>
    private async Task<(string Endpoint, string Token)> SessionAsync(string? stale, CancellationToken ct)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (_endpoint != null && _token != null && _token != stale) return (_endpoint, _token);
            var (e, t) = await HandshakeAsync(ct).ConfigureAwait(false);
            _endpoint = e; _token = t;
            return (e, t);
        }
        finally { _gate.Release(); }
    }

    private sealed class NoPortal(string message) : Exception(message);

    private async Task<(string Endpoint, string Token)> HandshakeAsync(CancellationToken ct)
    {
        if (!Uri.TryCreate(Base, UriKind.Absolute, out _)) throw new StalkerException("Enter the portal address, for example http://portal.example.com/c/");
        try { return await HandshakeAtAsync(ct).ConfigureAwait(false); }
        catch (NoPortal none)
        {
            if (await ForwardedToAsync(ct).ConfigureAwait(false) is not { } to) throw new StalkerException(none.Message);
            Base = to;
            try { return await HandshakeAtAsync(ct).ConfigureAwait(false); }
            catch (NoPortal again) { throw new StalkerException(again.Message); }
        }
    }

    /// <summary>
    /// The portal root a web forwarder sends the typed address to, when that is somewhere else: forwarders answer every path
    /// with the real portal's start page, so only its final address tells where the portal is.
    /// </summary>
    private async Task<string?> ForwardedToAsync(CancellationToken ct)
    {
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, _typed);
            req.Headers.TryAddWithoutValidation("User-Agent", Agent);
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
            limit.CancelAfter(RequestTimeout);
            using var resp = await _http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, limit.Token).ConfigureAwait(false);
            if (resp.RequestMessage?.RequestUri is not { } end) return null;
            var page = end.GetLeftPart(UriPartial.Path);
            if (end.Segments.Length > 0 && end.Segments[^1].Contains('.')) page = page[..(page.LastIndexOf('/') + 1)]; // index.html and the like
            var to = StalkerAddress.Base(page);
            return string.Equals(to, Base, StringComparison.OrdinalIgnoreCase) ? null : to;
        }
        catch (Exception e) when (e is HttpRequestException or InvalidOperationException or UriFormatException) { return null; }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { return null; }
    }

    private async Task<(string Endpoint, string Token)> HandshakeAtAsync(CancellationToken ct)
    {
        Exception? last = null;
        foreach (var path in new[] { "/portal.php", "/server/load.php", "/stalker_portal/server/load.php" })
        {
            var ep = Base + path;
            JsonElement js;
            try { js = await RequestAsync(ep, null, new[] { ("type", "stb"), ("action", "handshake"), ("token", ""), ("prehash", "0") }, ReadJs, ct).ConfigureAwait(false); }
            catch (Expired e) { last = e; continue; }
            catch (HttpRequestException e) { last = e; continue; }
            var tok = js.ValueKind == JsonValueKind.Object ? Field(js, "token") : null;
            if (tok == null) continue;
            await ProfileAsync(ep, tok, ct).ConfigureAwait(false);
            return (ep, tok);
        }
        throw last is HttpRequestException { StatusCode: null } net
            ? new StalkerException("Couldn't reach the portal: " + net.Message)
            : new NoPortal("No Stalker portal found at " + Base);
    }

    private async Task ProfileAsync(string ep, string tok, CancellationToken ct)
    {
        var id = _login.DeviceId ?? "";
        JsonElement js;
        try
        {
            js = await RequestAsync(ep, tok, new[]
            {
                ("type", "stb"), ("action", "get_profile"), ("hd", "1"),
                ("ver", "ImageDescription: 0.2.18-r23-250; ImageDate: Wed Aug 29 10:49:53 EEST 2018; PORTAL version: 5.6.2; API Version: JS API version: 343; STB API version: 146; Player Engine version: 0x58c"),
                ("num_banks", "2"), ("sn", _login.Serial ?? ""), ("stb_type", _login.Model ?? "MAG250"), ("image_version", "218"), ("video_out", "hdmi"),
                ("device_id", id), ("device_id2", _login.DeviceId2 ?? id), ("signature", ""), ("auth_second_step", "1"), ("hw_version", "1.7-BD-00"), ("not_valid_token", "0"),
            }, ReadJs, ct).ConfigureAwait(false);
        }
        catch (Expired) { throw new StalkerException("The portal didn't accept this MAC address." + IdsHint()); }
        if (js.ValueKind != JsonValueKind.Object) throw new StalkerException("The portal didn't accept this MAC address." + IdsHint());
        var message = Field(js, "block_msg") ?? (Field(js, "id") == null ? Field(js, "msg") : null);
        if (message == null) return;
        message = Regex.Replace(Regex.Replace(message, "<[^>]*>", " "), @"\s+", " ").Trim();
        throw new StalkerException("Portal: " + (_login.Serial == null ? message.TrimEnd('.') + "." + IdsHint() : message));
    }

    /// <summary>Added to a refusal when no serial number was typed: many portals tie the MAC address to one.</summary>
    private string IdsHint() => _login.Serial != null ? "" : " Many portals also need the box's serial number and device ID: add them to the playlist.";

    private static Task<JsonElement> ReadJs(HttpContent body, CancellationToken ct) => ReadJsCore(body, ct);

    private static async Task<JsonElement> ReadJsCore(HttpContent body, CancellationToken ct)
    {
        var text = await body.ReadAsStringAsync(ct).ConfigureAwait(false);
        if (text.Contains("Authorization failed", StringComparison.Ordinal)) throw new Expired();
        JsonDocument doc;
        try { doc = JsonDocument.Parse(text); } catch (JsonException) { throw new Expired(); } // HTML or text: not (or no longer) signed in
        using (doc)
        {
            if (doc.RootElement.ValueKind != JsonValueKind.Object) throw new Expired();
            return doc.RootElement.TryGetProperty("js", out var js) ? js.Clone() : default;
        }
    }

    /// <summary>get_all_channels read straight from the stream into small rows. Not JSON: Expired; JSON of another shape: empty.</summary>
    private static async Task<List<StalkerChannelRow>> ReadAllChannels(HttpContent body, CancellationToken ct)
    {
        await using var raw = await body.ReadAsStreamAsync(ct).ConfigureAwait(false);
        var head = new byte[256];
        var n = 0;
        while (n < head.Length) { var r = await raw.ReadAsync(head.AsMemory(n), ct).ConfigureAwait(false); if (r == 0) break; n += r; }
        var start = Encoding.UTF8.GetString(head, 0, n).TrimStart();
        if (!start.StartsWith('{') || start.Contains("Authorization failed", StringComparison.Ordinal)) throw new Expired();
        await using var all = new PrefixedStream(head.AsMemory(0, n).ToArray(), raw);
        try
        {
            var dto = await JsonSerializer.DeserializeAsync<AllChannels>(all, new JsonSerializerOptions { PropertyNameCaseInsensitive = true }, ct).ConfigureAwait(false);
            return dto?.Js?.Data ?? new();
        }
        catch (JsonException) { return new(); }
    }

    private sealed class AllChannels { [JsonPropertyName("js")] public AllChannelsJs? Js { get; set; } }
    private sealed class AllChannelsJs { [JsonPropertyName("data")] public List<StalkerChannelRow>? Data { get; set; } }

    /// <summary>Bytes already read, then the rest of the stream.</summary>
    private sealed class PrefixedStream(byte[] prefix, Stream rest) : Stream
    {
        private int _at;
        public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));
        public override int Read(Span<byte> buffer)
        {
            if (_at < prefix.Length) { var k = Math.Min(buffer.Length, prefix.Length - _at); prefix.AsSpan(_at, k).CopyTo(buffer); _at += k; return k; }
            return rest.Read(buffer);
        }
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default)
        {
            if (_at < prefix.Length) { var k = Math.Min(buffer.Length, prefix.Length - _at); prefix.AsMemory(_at, k).CopyTo(buffer); _at += k; return k; }
            return await rest.ReadAsync(buffer, ct).ConfigureAwait(false);
        }
        public override bool CanRead => true; public override bool CanSeek => false; public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException(); public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    private async Task<T> RequestAsync<T>(string ep, string? tok, IReadOnlyList<(string, string)> p, Func<HttpContent, CancellationToken, Task<T>> read, CancellationToken ct)
    {
        var url = new StringBuilder(ep).Append('?');
        foreach (var (k, v) in p) url.Append(Uri.EscapeDataString(k)).Append('=').Append(Uri.EscapeDataString(v)).Append('&');
        url.Append("JsHttpRequest=1-xml");
        for (var attempt = 0; ; attempt++)
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, url.ToString());
            req.Headers.TryAddWithoutValidation("User-Agent", Agent);
            req.Headers.TryAddWithoutValidation("X-User-Agent", $"Model: {_login.Model ?? "MAG250"}; Link: WiFi");
            req.Headers.TryAddWithoutValidation("Referer", Base + "/c/");
            req.Headers.TryAddWithoutValidation("Cookie", $"mac={Uri.EscapeDataString(_login.Mac)}; stb_lang=en; timezone={Uri.EscapeDataString(TimeZoneInfo.Local.Id)}");
            if (tok != null) req.Headers.TryAddWithoutValidation("Authorization", "Bearer " + tok);
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
            limit.CancelAfter(RequestTimeout);
            HttpResponseMessage resp;
            try { resp = await _http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, limit.Token).ConfigureAwait(false); }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                // No answer in a minute: ask again, then say so rather than wait for ever.
                if (attempt < TimeoutRetries) continue;
                throw new HttpRequestException($"The portal did not answer in {RequestTimeout.TotalSeconds:0} seconds.");
            }
            using var _ = resp;
            if (resp.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden) throw new Expired();
            // 429 = "too many requests": back off and ask again instead of failing the whole import.
            if ((int)resp.StatusCode == 429 && attempt < RateLimitRetries)
            {
                var after = resp.Headers.RetryAfter?.Delta?.TotalSeconds is double d ? (int?)d : null;
                await Task.Delay(RateLimitWait(after, attempt), ct).ConfigureAwait(false);
                continue;
            }
            if (!resp.IsSuccessStatusCode) throw new HttpRequestException($"HTTP {(int)resp.StatusCode}", null, resp.StatusCode);
            try { return await read(resp.Content, limit.Token).ConfigureAwait(false); }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                if (attempt < TimeoutRetries) continue;
                throw new HttpRequestException($"The portal did not finish answering in {RequestTimeout.TotalSeconds:0} seconds.");
            }
        }
    }

    /// <summary>Milliseconds to wait after a 429: the portal's Retry-After (seconds, 1 to 60) or 2, 4, 8, 16, 32 s.</summary>
    public static int RateLimitWait(int? retryAfterSeconds, int attempt) =>
        retryAfterSeconds is int s ? Math.Clamp(s, 1, 60) * 1000 : 2000 << Math.Min(attempt, 4);

    // ---- paging and links ---------------------------------------------------------------------------------------

    /// <summary>Told how many rows each page brought, so a long import can show how far it has got.</summary>
    public Action<int>? RowsRead { get; set; }

    /// <summary>How long to wait before asking for a failed page again (each try waits one more of these).</summary>
    public TimeSpan PageRetryDelay { get; set; } = TimeSpan.FromSeconds(1);
    private const int PageRetries = 3;

    /// <summary>Pages asked for at once; a slow page holds up only itself, not a whole batch.</summary>
    public const int PageConcurrency = 8;

    /// <summary>How long one request may take before it is asked again, and how often.</summary>
    public static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(60);
    public const int TimeoutRetries = 2;

    /// <summary>Every row of a paged get_ordered_list, <see cref="PageConcurrency"/> pages at a time.</summary>
    public Task<List<JsonElement>> PagedAsync(CancellationToken ct, params (string, string)[] p) => PagedAsync(int.MaxValue, ct, p);

    /// <summary>The first <paramref name="maxPages"/> pages of a paged get_ordered_list.</summary>
    public async Task<List<JsonElement>> PagedAsync(int maxPages, CancellationToken ct, params (string, string)[] p)
    {
        async Task<JsonElement> Page(int n)
        {
            // One dropped connection among thousands of pages would lose the whole list, so the page is asked for again first.
            // A portal that did not answer in time was already asked again, lower down.
            for (var attempt = 1; ; attempt++)
            {
                try { return await CallAsync(ct, p.Concat(new[] { ("action", "get_ordered_list"), ("p", n.ToString()) }).ToArray()).ConfigureAwait(false); }
                catch (Exception e) when (attempt <= PageRetries && (e is IOException || e is HttpRequestException { InnerException: not null } || e is HttpRequestException { StatusCode: >= System.Net.HttpStatusCode.InternalServerError }))
                {
                    await Task.Delay(PageRetryDelay * attempt, ct).ConfigureAwait(false);
                }
            }
        }
        var first = await Page(1).ConfigureAwait(false);
        if (first.ValueKind != JsonValueKind.Object) return new();
        var rows = Rows(first);
        RowsRead?.Invoke(rows.Count);
        var perPage = IntField(first, "max_page_items") is > 0 and var pp ? pp : rows.Count;
        if (perPage <= 0 || IntField(first, "total_items") is not int total) return rows;
        var pages = Math.Min((total + perPage - 1) / perPage, Math.Max(1, maxPages));
        if (pages < 2) return rows;
        var results = new List<JsonElement>?[pages + 1];
        var ranOut = false; // a page came back empty: the portal has fewer than it said
        using var gate = new SemaphoreSlim(PageConcurrency);
        await Task.WhenAll(Enumerable.Range(2, pages - 1).Select(async n =>
        {
            await gate.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                if (Volatile.Read(ref ranOut)) return;
                var got = Rows(await Page(n).ConfigureAwait(false));
                results[n] = got;
                RowsRead?.Invoke(got.Count);
                if (got.Count == 0) Volatile.Write(ref ranOut, true);
            }
            finally { gate.Release(); }
        })).ConfigureAwait(false);
        for (var n = 2; n <= pages; n++)
        {
            if (results[n] is not { Count: > 0 } got) break;
            rows.AddRange(got);
        }
        return rows;
    }

    /// <summary>create_link: the playable address for a saved link.</summary>
    public async Task<string> CreateLinkAsync(StalkerLink link, CancellationToken ct = default)
    {
        JsonElement js = default;
        try
        {
            js = await CallAsync(ct, ("type", link.Module), ("action", "create_link"), ("cmd", link.Cmd), ("series", link.Series?.ToString() ?? ""),
                ("forced_storage", "undefined"), ("disable_ad", "0"), ("download", "0")).ConfigureAwait(false);
        }
        catch (HttpRequestException) { }
        var fallback = CmdUrl(link.Cmd) is { } u && !u.Contains("localhost", StringComparison.OrdinalIgnoreCase) ? u : null; // some portals' cmd already is the stream
        var given = CmdUrl(js.ValueKind == JsonValueKind.Object ? Field(js, "cmd") : null);
        return (given != null ? WithStreamId(given, link.Cmd) : null) ?? fallback
            ?? throw new StalkerException("The portal didn't give a stream link for this item.");
    }

    /// <summary>
    /// Some portals' create_link answers with the stream number left out (…live.php?mac=…&amp;stream=&amp;…), which their own
    /// server then refuses (HTTP 405): the number is in the channel's cmd.
    /// </summary>
    public static string WithStreamId(string url, string cmd) =>
        Regex.Match(cmd, @"[?&]stream=([^&\s]+)") is { Success: true } id
            ? Regex.Replace(url, @"([?&]stream=)(?=&|$)", m => m.Groups[1].Value + id.Groups[1].Value)
            : url;

    // ---- reading helpers ----------------------------------------------------------------------------------------

    /// <summary>A trimmed string; null when missing, empty or "null".</summary>
    public static string? Field(JsonElement o, string name)
    {
        if (o.ValueKind != JsonValueKind.Object || !o.TryGetProperty(name, out var v)) return null;
        var s = v.ValueKind switch { JsonValueKind.String => v.GetString(), JsonValueKind.Number => v.GetRawText(), JsonValueKind.True => "true", JsonValueKind.False => "false", _ => null };
        s = s?.Trim();
        return string.IsNullOrEmpty(s) || s == "null" ? null : s;
    }

    public static int? IntField(JsonElement o, string name) => int.TryParse(Field(o, name), out var n) ? n : null;

    /// <summary>The objects in "data" (an object) or in the array itself.</summary>
    public static List<JsonElement> Rows(JsonElement e)
    {
        var arr = e.ValueKind == JsonValueKind.Array ? e
            : e.ValueKind == JsonValueKind.Object && e.TryGetProperty("data", out var d) && d.ValueKind == JsonValueKind.Array ? d : default;
        return arr.ValueKind == JsonValueKind.Array ? arr.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.Object).ToList() : new();
    }
}
