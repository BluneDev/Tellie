using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Tellie.Core.Channels;
using Tellie.Core.Epg;
using Tellie.Core.Models;
using Tellie.Core.Settings;
using Microsoft.Extensions.Logging;

namespace Tellie.Data.Services;

/// <summary>
/// Channel logos from, in the user's chosen order: the playlist, the open-source tv-logos repository, a logo pack
/// folder, and the guide's icons. Images are downloaded once into a local cache.
/// </summary>
public sealed class LogoService
{
    private const string TreeUrl = "https://api.github.com/repos/tv-logo/tv-logos/git/trees/main?recursive=1";
    private const string RawBase = "https://raw.githubusercontent.com/tv-logo/tv-logos/main/";

    private readonly HttpClient _http;
    private readonly SettingsStore _settings;
    private readonly string _cacheDir;
    private readonly ILogger<LogoService>? _log;
    private Dictionary<string, string>? _index; // normalised name -> repo path
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, string?> _matched = new();
    private static string Country => System.Globalization.RegionInfo.CurrentRegion.EnglishName.ToLowerInvariant().Replace(' ', '-');
    private readonly SemaphoreSlim _indexGate = new(1, 1);
    private readonly SemaphoreSlim _downloads = new(6);

    public LogoService(HttpClient http, SettingsStore settings, string cacheDir, ILogger<LogoService>? log = null)
    {
        _http = http; _settings = settings; _cacheDir = cacheDir; _log = log;
        Directory.CreateDirectory(cacheDir);
    }

    /// <summary>The address or file to show for a channel, following the user's source order. Null when there is none.</summary>
    public async Task<string?> ResolveAsync(Channel ch, CancellationToken ct = default)
    {
        if (!string.IsNullOrEmpty(ch.CustomLogo)) return ch.CustomLogo;
        foreach (var kind in _settings.Current.LogoOrder)
        {
            switch (kind)
            {
                case LogoKind.Playlist when !string.IsNullOrEmpty(ch.Logo): return ch.Logo;
                case LogoKind.Epg when !string.IsNullOrEmpty(ch.EpgLogo): return ch.EpgLogo;
                case LogoKind.Pack:
                    if (FromPack(ch) is { } f) return f;
                    break;
                case LogoKind.OpenSource:
                    if (ch.BuiltinLogo != null) return RawBase + ch.BuiltinLogo;
                    if (await FindOpenSourceAsync(ch.Name, ct) is { } path) return RawBase + path;
                    break;
            }
        }
        return null;
    }

    private string? FromPack(Channel ch)
    {
        var dir = _settings.Current.LogoPackFolder;
        if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return null;
        var key = NameNormaliser.Normalise(ch.Name);
        foreach (var f in Directory.EnumerateFiles(dir))
        {
            var ext = Path.GetExtension(f).ToLowerInvariant();
            if (ext is ".png" or ".jpg" or ".jpeg" or ".webp" or ".svg" && NameNormaliser.Normalise(Path.GetFileNameWithoutExtension(f)) == key) return f;
        }
        return null;
    }

    /// <summary>Reads the free logo set's list of names, from disk or the web. False when there is none to read.</summary>
    public async Task<bool> PrepareAsync(CancellationToken ct = default) => await LoadIndexAsync(ct) != null;

    /// <summary>The address of the free set's picture for a channel, or null: also until <see cref="PrepareAsync"/> has finished.</summary>
    public string? Match(string channelName) =>
        _index is { } set ? _matched.GetOrAdd(channelName, n => LogoSet.Match(set, n) is { } path ? RawBase + path : null) : null;

    public async Task<string?> FindOpenSourceAsync(string channelName, CancellationToken ct = default)
    {
        var idx = await LoadIndexAsync(ct);
        return idx != null ? LogoSet.Match(idx, channelName) : null;
    }

    private async Task<Dictionary<string, string>?> LoadIndexAsync(CancellationToken ct)
    {
        if (_index != null) return _index;
        await _indexGate.WaitAsync(ct);
        try
        {
            if (_index != null) return _index;
            var cache = Path.Combine(_cacheDir, $"tv-logos-{Country}.json");
            if (File.Exists(cache) && DateTime.UtcNow - File.GetLastWriteTimeUtc(cache) < TimeSpan.FromDays(14))
                return _index = JsonSerializer.Deserialize<Dictionary<string, string>>(await File.ReadAllTextAsync(cache, ct));
            try
            {
                using var req = new HttpRequestMessage(HttpMethod.Get, TreeUrl);
                req.Headers.TryAddWithoutValidation("User-Agent", "Tellie-Windows");
                using var resp = await _http.SendAsync(req, ct);
                if (!resp.IsSuccessStatusCode) return _index = File.Exists(cache) ? JsonSerializer.Deserialize<Dictionary<string, string>>(await File.ReadAllTextAsync(cache, ct)) : null;
                using var doc = await JsonDocument.ParseAsync(await resp.Content.ReadAsStreamAsync(ct), cancellationToken: ct);
                var paths = doc.RootElement.GetProperty("tree").EnumerateArray().Select(node => node.GetProperty("path").GetString() ?? "");
                var map = new Dictionary<string, string>(LogoSet.Build(paths, Country));
                await File.WriteAllTextAsync(cache, JsonSerializer.Serialize(map), ct);
                return _index = map;
            }
            catch (Exception ex) when (ex is HttpRequestException or JsonException or TaskCanceledException or KeyNotFoundException)
            {
                _log?.LogDebug(ex, "Could not load the open-source logo index");
                return null;
            }
        }
        finally { _indexGate.Release(); }
    }

    /// <summary>Local file path for an image address, downloading it on first use. Returns null if it cannot be fetched.</summary>
    public async Task<string?> GetCachedFileAsync(string addressOrFile, CancellationToken ct = default)
    {
        if (!addressOrFile.StartsWith("http", StringComparison.OrdinalIgnoreCase)) return File.Exists(addressOrFile) ? addressOrFile : null;
        var name = Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(addressOrFile))) + ".img";
        var file = Path.Combine(_cacheDir, name);
        if (File.Exists(file) && new FileInfo(file).Length > 0) return file;
        await _downloads.WaitAsync(ct);
        try
        {
            using var resp = await _http.GetAsync(addressOrFile, ct);
            if (!resp.IsSuccessStatusCode) return null;
            var bytes = await resp.Content.ReadAsByteArrayAsync(ct);
            if (bytes.Length == 0 || bytes.Length > 8_000_000) return null;
            var tmp = file + "." + Guid.NewGuid().ToString("N");
            await File.WriteAllBytesAsync(tmp, bytes, ct);
            File.Move(tmp, file, true);
            return file;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException) { return null; }
        finally { _downloads.Release(); }
    }

    public void ClearCache()
    {
        foreach (var f in Directory.EnumerateFiles(_cacheDir, "*.img")) try { File.Delete(f); } catch (IOException) { }
    }
}
