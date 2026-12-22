using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using Serilog;

namespace Tellie.App.Linux;

/// <summary>
/// Keeps an AppImage up to date from the linux releases on GitHub. The new file replaces the old one quietly and is used the
/// next time Tellie starts; the running one is not touched. Nothing is installed without a matching checksum.
/// </summary>
public sealed class LinuxUpdater
{
    private const string Releases = "https://api.github.com/repos/BluneDev/Tellie/releases?per_page=50";
    private const string Asset = "Tellie-x86_64.AppImage";
    private const string TagStart = "linux-v";

    private readonly HttpClient _http;

    public LinuxUpdater(HttpClient http) => _http = http;

    public static string CurrentVersion =>
        typeof(LinuxUpdater).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0] ?? "0.0.0";

    /// <summary>The version now waiting in <paramref name="appImage"/>, or null when there was nothing newer or it could not be fetched.</summary>
    public async Task<string?> UpdateAsync(string appImage, string current, CancellationToken ct = default)
    {
        var part = appImage + ".new";
        try
        {
            if (!File.Exists(appImage)) return null;
            if (await NewestAsync(current, ct) is not { } found) { Log.Information("Tellie {Version} is the newest", current); return null; }

            using (var response = await _http.GetAsync(found.Url, HttpCompletionOption.ResponseHeadersRead, ct))
            {
                response.EnsureSuccessStatusCode();
                using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                await using (var from = await response.Content.ReadAsStreamAsync(ct))
                await using (var to = File.Create(part))
                {
                    var buffer = new byte[1 << 16];
                    int n;
                    while ((n = await from.ReadAsync(buffer, ct)) > 0) { hash.AppendData(buffer, 0, n); await to.WriteAsync(buffer.AsMemory(0, n), ct); }
                }
                if (!Convert.ToHexString(hash.GetHashAndReset()).Equals(found.Sha256, StringComparison.OrdinalIgnoreCase))
                {
                    Log.Warning("The download of Tellie {Version} did not match its checksum and was thrown away", found.Version);
                    return null;
                }
            }
            if (!OperatingSystem.IsWindows())
                File.SetUnixFileMode(part, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute | UnixFileMode.GroupRead | UnixFileMode.GroupExecute | UnixFileMode.OtherRead | UnixFileMode.OtherExecute);
            File.Move(part, appImage, overwrite: true); // a rename: the running copy keeps the file it opened
            Log.Information("Version {Version} downloaded", found.Version);
            return found.Version;
        }
        catch (Exception e) when (e is HttpRequestException or IOException or UnauthorizedAccessException or JsonException or TaskCanceledException or InvalidOperationException)
        {
            Log.Warning("Could not check for updates: {Message}", e.Message);
            return null;
        }
        finally
        {
            try { File.Delete(part); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    /// <summary>A released copy only moves to released ones; a test copy moves to any newer one.</summary>
    private async Task<(string Version, string Url, string Sha256)?> NewestAsync(string current, CancellationToken ct)
    {
        using var json = JsonDocument.Parse(await _http.GetStringAsync(Releases, ct));
        (string Version, string Url, string Sha256)? best = null;
        foreach (var release in json.RootElement.EnumerateArray())
        {
            if (release.TryGetProperty("draft", out var draft) && draft.ValueKind == JsonValueKind.True) continue;
            var tag = release.GetProperty("tag_name").GetString() ?? "";
            if (!tag.StartsWith(TagStart, StringComparison.Ordinal)) continue;
            var version = tag[TagStart.Length..];
            if (version.Contains('-') && !current.Contains('-')) continue;
            if (Compare(version, best?.Version ?? current) <= 0) continue;
            foreach (var asset in release.GetProperty("assets").EnumerateArray())
            {
                if (asset.GetProperty("name").GetString() != Asset) continue;
                if (!asset.TryGetProperty("digest", out var d) || d.GetString() is not { } digest || !digest.StartsWith("sha256:", StringComparison.Ordinal)) continue;
                if (asset.GetProperty("browser_download_url").GetString() is { } url) best = (version, url, digest["sha256:".Length..]);
            }
        }
        return best;
    }

    /// <summary>1.2.3 and 1.2.3-test4: numbers first; then the finished one is after its tests, and test10 after test2.</summary>
    public static int Compare(string a, string b)
    {
        static (int[] Numbers, string Word, int Number) Read(string v)
        {
            var dash = v.IndexOf('-');
            var numbers = (dash < 0 ? v : v[..dash]).Split('.').Select(n => int.TryParse(n, out var i) ? i : 0).ToArray();
            var suffix = dash < 0 ? "" : v[(dash + 1)..];
            var word = suffix.TrimEnd('0', '1', '2', '3', '4', '5', '6', '7', '8', '9');
            return (numbers, word, int.TryParse(suffix[word.Length..], out var n) ? n : 0);
        }
        var (x, y) = (Read(a), Read(b));
        for (var i = 0; i < Math.Max(x.Numbers.Length, y.Numbers.Length); i++)
        {
            var c = (i < x.Numbers.Length ? x.Numbers[i] : 0).CompareTo(i < y.Numbers.Length ? y.Numbers[i] : 0);
            if (c != 0) return c;
        }
        var finishedX = !a.Contains('-'); var finishedY = !b.Contains('-');
        if (finishedX || finishedY) return finishedX.CompareTo(finishedY);
        var w = string.CompareOrdinal(x.Word, y.Word);
        return w != 0 ? Math.Sign(w) : x.Number.CompareTo(y.Number);
    }
}
