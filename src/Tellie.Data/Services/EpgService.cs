using System.IO.Compression;
using System.Text.RegularExpressions;
using Tellie.Core.Epg;
using Tellie.Core.Models;
using Tellie.Core.Parsing;
using Tellie.Core.Security;
using Tellie.Core.Settings;
using Microsoft.Extensions.Logging;

namespace Tellie.Data.Services;

/// <summary>Downloads guide files (plain or gzip), imports them, and links channels to guide channels.</summary>
public sealed class EpgService
{
    public const string EpgShareBase = "https://epgshare01.online/epgshare01/";
    public const string PlutoGuideUrl = "https://i.mjh.nz/PlutoTV/gb.xml.gz";

    private readonly HttpClient _http;
    private readonly EpgRepository _epg;
    private readonly CatalogueRepository _cat;
    private readonly ProviderRepository _providers;
    private readonly SettingsStore _settings;
    private readonly ILogger<EpgService>? _log;

    public EpgService(HttpClient http, EpgRepository epg, CatalogueRepository cat, ProviderRepository providers, SettingsStore settings, ILogger<EpgService>? log = null)
    { _http = http; _epg = epg; _cat = cat; _providers = providers; _settings = settings; _log = log; }

    public event Action<string>? Status;

    /// <summary>Raised as soon as one playlist's new guide is stored and matched, before the next playlist's is fetched.</summary>
    public event Action? PlaylistGuideReady;

    /// <summary>The open-source guide files epgshare01 publishes (read from its index page).</summary>
    public async Task<List<string>> ListOpenSourceFilesAsync(CancellationToken ct = default)
    {
        try
        {
            var html = await _http.GetStringAsync(EpgShareBase, ct).ConfigureAwait(false);
            return Regex.Matches(html, @"epg_ripper_[A-Za-z0-9_]+\.xml\.gz").Select(m => m.Value).Distinct().OrderBy(x => x).ToList();
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException) { return new(); }
    }

    /// <summary>Makes the provider's epg_source rows match: its own guide, user URLs, the chosen open-source files, and Pluto TV's when needed. Keeps existing rows (and their data).</summary>
    public async Task EnsureSourcesAsync(Provider p, IEnumerable<string> playlistGuideUrls)
    {
        var s = _settings.Current;
        var existing = await _epg.GetSourcesAsync(p.Id);
        int PriorityFor(GuideKind kind, int n) => Math.Max(0, s.GuideOrder.IndexOf(kind)) * 100 + n;

        var wanted = new List<(string Url, string Origin, int Priority, string? Name)>();
        var n = 0;
        foreach (var u in playlistGuideUrls.Distinct()) wanted.Add((u, "PLAYLIST", PriorityFor(GuideKind.Playlist, n++), "Playlist guide"));
        n = 0;
        foreach (var u in p.ExtraEpgUrls) wanted.Add((u, "USER", PriorityFor(GuideKind.User, n++), "Your guide"));
        n = 0;
        if (s.UseOpenSourceGuide)
            foreach (var f in s.OpenSourceGuideFiles) wanted.Add((EpgShareBase + f, "EPGSHARE", PriorityFor(GuideKind.OpenSource, n++), f));
        if (await NeedsPlutoGuideAsync(p.Id)) wanted.Add((PlutoGuideUrl, PlutoOrigin, PlutoPriority(), PlutoName));

        // A protected address is stored differently each time, so two are compared as they read.
        string Read(string url) => _providers.Protector.Unprotect(url);
        foreach (var w in wanted.DistinctBy(w => Read(w.Url)).ToList()) // one address, one source
        {
            var row = existing.FirstOrDefault(e => Read(e.Url) == Read(w.Url));
            if (row == null) await _epg.SaveSourceAsync(new EpgSource { ProviderId = p.Id, Url = w.Url, Origin = w.Origin, Priority = w.Priority, Name = w.Name });
            else if (row.Priority != w.Priority || row.Origin != w.Origin) { row.Priority = w.Priority; row.Origin = w.Origin; await _epg.SaveSourceAsync(row); }
        }
        foreach (var e in existing)
            if (!wanted.Any(w => Read(w.Url) == Read(e.Url))) await _epg.DeleteSourceAsync(e.Id);
    }

    private const string PlutoOrigin = "PLUTO", PlutoName = "Pluto TV guide";

    /// <summary>After the chosen open-source files.</summary>
    private int PlutoPriority() => Math.Max(0, _settings.Current.GuideOrder.IndexOf(GuideKind.OpenSource)) * 100 + 99;

    private async Task<bool> NeedsPlutoGuideAsync(long providerId, CancellationToken ct = default) =>
        _settings.Current.UseOpenSourceGuide && (await _cat.GetAllChannelsAsync(providerId, ct)).Any(c => EpgMatcher.PlutoId(c.StreamUrl) != null);

    /// <summary>For playlists synced before this guide was known about. Only ever adds.</summary>
    private async Task AddPlutoSourceAsync(long providerId, CancellationToken ct)
    {
        if ((await _epg.GetSourcesAsync(providerId)).Any(x => x.Url == PlutoGuideUrl) || !await NeedsPlutoGuideAsync(providerId, ct)) return;
        await _epg.SaveSourceAsync(new EpgSource { ProviderId = providerId, Url = PlutoGuideUrl, Origin = PlutoOrigin, Priority = PlutoPriority(), Name = PlutoName });
    }

    private string Resolve(Provider p, string url)
    {
        url = _providers.Protector.Unprotect(url);
        if (!UrlLogin.HasTokens(url)) return url;
        var (user, pass) = LoginOf(p);
        return UrlLogin.Fill(url, user ?? "", pass ?? "");
    }

    /// <summary>The playlist's login: its own fields, or those inside its address.</summary>
    private static (string? User, string? Pass) LoginOf(Provider p)
    {
        var (user, pass) = UrlLogin.Of(p.Url);
        return (p.Username ?? user, p.Password ?? pass);
    }

    /// <summary>
    /// A guide link the playlist names, as it is kept: the playlist's own login as place-holders (filled in when fetched, so a
    /// changed password follows), another login encrypted with the link, since nothing else could put it back.
    /// </summary>
    internal string Keep(Provider p, string url)
    {
        var (user, pass) = UrlLogin.Of(url);
        if (user == null && pass == null) return url;
        return (user, pass) == LoginOf(p) ? UrlLogin.Strip(url) : _providers.Protector.Protect(url);
    }

    /// <summary>Refreshes every enabled source that is due (or all when <paramref name="force"/>), then relinks the playlist. True when new guide data came in.</summary>
    public async Task<bool> RefreshAsync(long? providerId = null, bool force = false, CancellationToken ct = default)
    {
        // One at a time: upkeep and a sync can both ask, and two imports of one source would fight over the database.
        await _refreshing.WaitAsync(ct);
        try { return await RefreshOneAtATimeAsync(providerId, force, ct); }
        finally { _refreshing.Release(); }
    }

    private readonly SemaphoreSlim _refreshing = new(1, 1);

    private async Task<bool> RefreshOneAtATimeAsync(long? providerId, bool force, CancellationToken ct)
    {
        var s = _settings.Current;
        var providers = (await _providers.ListAsync(ct)).Where(p => p.Enabled && (providerId == null || p.Id == providerId)).ToList();
        var updated = false;
        var cache = new Dictionary<string, string?>(); // url -> temp file, so a file shared by playlists is downloaded once
        try
        {
            foreach (var p in providers)
            {
                await AddPlutoSourceAsync(p.Id, ct);
                var sources = (await _epg.GetSourcesAsync(p.Id)).Where(x => x.Enabled).ToList();
                var anyImported = false;
                foreach (var src in sources)
                {
                    ct.ThrowIfCancellationRequested();
                    var due = src.LastFetched == null || DateTimeOffset.UtcNow - DateTimeOffset.FromUnixTimeMilliseconds(src.LastFetched.Value) > TimeSpan.FromHours(s.EpgUpdateIntervalHours);
                    if (!force && !due) continue;
                    Status?.Invoke($"Guide: {src.Name ?? src.Url}");
                    try
                    {
                        var url = Resolve(p, src.Url);
                        if (!cache.TryGetValue(url, out var file) || file == null)
                        {
                            file = await DownloadAsync(url, p.UserAgent, ct).ConfigureAwait(false);
                            cache[url] = file;
                        }
                        await using var fs = File.OpenRead(file);
                        await using var xml = OpenMaybeGzip(fs);
                        var opts = new XmltvParser.Options(DateTimeOffset.UtcNow.AddDays(-s.EpgPastDays), DateTimeOffset.UtcNow.AddDays(s.EpgDaysToKeep));
                        var got = await _epg.ImportAsync(src, xml, opts, null, ct).ConfigureAwait(false);
                        _log?.LogInformation("Guide for {Playlist}, {Source}: {Programmes} programmes, {From} to {To}",
                            p.Name, src.Name ?? "guide", got.Programmes, When(got.From), When(got.To));
                        anyImported = true;
                    }
                    catch (OperationCanceledException) { throw; }
                    catch (Exception ex)
                    {
                        _log?.LogWarning(ex, "Guide import failed for {Source}", src.Name ?? src.Url);
                        await _epg.SetStatusAsync(src.Id, "Failed: " + Short(ex.Message));
                    }
                }
                if (anyImported || force) await RelinkAsync(p.Id, ct);
                if (anyImported) PlaylistGuideReady?.Invoke();
                updated |= anyImported;
            }
            await _epg.PurgeOldAsync(DateTimeOffset.UtcNow.AddDays(-Math.Max(1, s.EpgPastDays)));
        }
        finally
        {
            foreach (var f in cache.Values.Where(f => f != null).Distinct())
                try { File.Delete(f!); } catch (IOException) { }
        }
        Status?.Invoke("");
        return updated;
    }

    private static string When(long? ms) =>
        ms == null ? "nothing" : DateTimeOffset.FromUnixTimeMilliseconds(ms.Value).ToString("d MMM HH:mm 'UTC'", System.Globalization.CultureInfo.InvariantCulture);

    private static string Short(string m) => m.Length > 120 ? m[..120] : m;

    private async Task<string> DownloadAsync(string url, string? userAgent, CancellationToken ct)
    {
        // A guide can also be a file on disk. It is copied so the clean-up never deletes the user's own file.
        if (!url.Contains("://", StringComparison.Ordinal) && File.Exists(url))
        {
            var copy = Path.Combine(Path.GetTempPath(), "tellie-epg-" + Guid.NewGuid().ToString("N") + ".tmp");
            File.Copy(url, copy, true);
            return copy;
        }
        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        if (!string.IsNullOrEmpty(userAgent)) req.Headers.TryAddWithoutValidation("User-Agent", userAgent);
        using var resp = await _http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        resp.EnsureSuccessStatusCode();
        var tmp = Path.Combine(Path.GetTempPath(), "tellie-epg-" + Guid.NewGuid().ToString("N") + ".tmp");
        await using (var fs = File.Create(tmp))
        {
            await using var body = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
            await body.CopyToAsync(fs, 81920, ct).ConfigureAwait(false);
        }
        return tmp;
    }

    /// <summary>Returns the stream, decompressed when it starts with the gzip magic bytes.</summary>
    public static Stream OpenMaybeGzip(Stream s)
    {
        var b1 = s.ReadByte(); var b2 = s.ReadByte();
        s.Seek(0, SeekOrigin.Begin);
        return b1 == 0x1F && b2 == 0x8B ? new GZipStream(s, CompressionMode.Decompress) : s;
    }

    /// <summary>Re-runs the matcher for a playlist and stores the automatic links.</summary>
    public async Task RelinkAsync(long providerId, CancellationToken ct = default)
    {
        var sources = (await _epg.GetSourcesAsync(providerId)).Where(x => x.Enabled && x.LastFetched != null).ToList();
        var channels = await _cat.GetAllChannelsAsync(providerId, ct);
        var epgChannels = await _epg.GetEpgChannelsAsync(sources.Select(x => x.Id));
        var manual = await _epg.GetManualLinksAsync(providerId);
        var links = EpgMatcher.Match(channels, sources.OrderBy(x => x.Priority).Select(x => x.Id).ToList(), epgChannels, manual, _settings.Current.BorrowSiblingGuide);
        await _epg.ReplaceAutoLinksAsync(providerId, links);
    }
}
