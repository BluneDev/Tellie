using Tellie.App.Infrastructure;
using Tellie.Core.Models;
using Tellie.Core.Settings;
using Tellie.Data;
using Tellie.Data.Services;
using Microsoft.Extensions.Logging;

namespace Tellie.App.Services;

public enum DownloadState { None, Queued, Active, Failed, Done }

public sealed class DownloadItem
{
    public required string Title { get; init; }
    public required string Path { get; init; }
    /// <summary>Held in memory only: it can contain the playlist's login.</summary>
    public required string Url { get; init; }
    public string? UserAgent { get; init; }
    public DownloadState State { get; set; } = DownloadState.Queued;
    public long Done { get; set; }
    public long? Total { get; set; }
    public string? Error { get; set; }
    internal CancellationTokenSource Stop { get; } = new();

    public string Status => State switch
    {
        DownloadState.Queued => "Waiting",
        DownloadState.Failed => Error ?? "Failed",
        _ => Total is > 0 ? $"{Done * 100 / Total.Value}% of {BytesToText.Format(Total.Value)}" : BytesToText.Format(Done),
    };
}

/// <summary>
/// Films and episodes saved for watching later, one at a time so a single-connection provider is not overrun.
/// The folder is the record of what has been downloaded: nothing about them is kept in the database.
/// Call from the UI thread.
/// </summary>
public sealed class DownloadService
{
    private static readonly string[] VideoTypes = { ".mp4", ".mkv", ".avi", ".ts", ".mov", ".m4v", ".webm", ".mpg", ".y4m" };

    private readonly HttpClient _http;
    private readonly SettingsStore _settings;
    private readonly ProviderRepository _providers;
    private readonly StatusService _status;
    private readonly StreamLinks _links;
    private readonly ILogger<DownloadService> _log;
    private readonly List<DownloadItem> _items = new();
    private bool _running;

    /// <summary>Raised on the UI thread when something is added, finishes, or moves on (at most twice a second).</summary>
    public event Action? Changed;

    public DownloadService(HttpClient http, SettingsStore settings, ProviderRepository providers, StatusService status, StreamLinks links, ILogger<DownloadService> log)
    { _http = http; _settings = settings; _providers = providers; _status = status; _links = links; _log = log; }

    public string Folder => Path.Combine(RecordingService.Folder(_settings.Current), "Downloads");

    /// <summary>Downloads waiting, running or failed (finished ones are files in <see cref="Folder"/>).</summary>
    public IReadOnlyList<DownloadItem> Pending => _items;

    public bool Busy => _items.Any(i => i.State is DownloadState.Queued or DownloadState.Active);

    public string PathFor(string title, string url)
    {
        var name = string.Join(" ", title.Split(Path.GetInvalidFileNameChars(), StringSplitOptions.RemoveEmptyEntries)).Trim().TrimEnd('.');
        if (name.Length > 120) name = name[..120].TrimEnd();
        var ext = Uri.TryCreate(url, UriKind.Absolute, out var u) ? Path.GetExtension(u.AbsolutePath).ToLowerInvariant() : "";
        return Path.Combine(Folder, (name.Length == 0 ? "Video" : name) + (VideoTypes.Contains(ext) ? ext : ".mp4"));
    }

    public DownloadState StateOf(string path) =>
        _items.FirstOrDefault(i => i.Path == path)?.State ?? (File.Exists(path) ? DownloadState.Done : DownloadState.None);

    public DownloadItem? Find(string path) => _items.FirstOrDefault(i => i.Path == path);

    public IReadOnlyList<FileInfo> Finished()
    {
        try
        {
            var folder = new DirectoryInfo(Folder);
            return folder.Exists
                ? folder.GetFiles().Where(f => VideoTypes.Contains(f.Extension.ToLowerInvariant())).OrderByDescending(f => f.LastWriteTimeUtc).ToList()
                : Array.Empty<FileInfo>();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return Array.Empty<FileInfo>(); }
    }

    public async Task AddAsync(long providerId, string title, string streamUrl)
    {
        var provider = await _providers.GetAsync(providerId);
        if (provider == null || string.IsNullOrEmpty(streamUrl)) { _status.Error("This title has no address to download."); return; }
        PlayTarget target;
        try { target = await _links.ResolveAsync(streamUrl, provider); }
        catch (Exception ex) when (ex is InvalidOperationException or HttpRequestException or TaskCanceledException) { _status.Error("Could not get the download address: " + ex.Message); return; }
        var url = target.Url;
        var path = PathFor(title, url);
        if (StateOf(path) is DownloadState.Done or DownloadState.Queued or DownloadState.Active) return;
        _items.RemoveAll(i => i.Path == path); // a failed one is being tried again
        _items.Add(new DownloadItem { Title = title, Path = path, Url = url, UserAgent = target.UserAgent });
        _status.Info($"Downloading {title}");
        Changed?.Invoke();
        _ = RunAsync();
    }

    public void Cancel(DownloadItem item)
    {
        item.Stop.Cancel();
        _items.Remove(item);
        if (item.State != DownloadState.Active) DeletePart(item.Path); // the running one tidies up once it has let go of the file
        Changed?.Invoke();
    }

    public void CancelAll()
    {
        foreach (var item in _items.ToList()) item.Stop.Cancel();
        _items.Clear();
    }

    private void DeletePart(string path)
    {
        try { File.Delete(path + ".part"); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { _log.LogWarning(ex, "Part file left behind"); }
    }

    private async Task RunAsync()
    {
        if (_running) return;
        _running = true;
        try
        {
            while (_items.FirstOrDefault(i => i.State == DownloadState.Queued) is { } item)
            {
                item.State = DownloadState.Active;
                Changed?.Invoke();
                var shown = 0L;
                var progress = new Progress<(long Done, long? Total)>(p =>
                {
                    (item.Done, item.Total) = p;
                    if (Environment.TickCount64 - shown < 500) return;
                    shown = Environment.TickCount64;
                    Changed?.Invoke();
                });
                try
                {
                    await Task.Run(() => FileDownloader.DownloadAsync(_http, item.Url, item.Path, item.UserAgent, progress, item.Stop.Token));
                    _items.Remove(item);
                    _status.Info($"Downloaded {item.Title}");
                }
                catch (OperationCanceledException) when (item.Stop.IsCancellationRequested) { DeletePart(item.Path); }
                catch (Exception ex)
                {
                    // The exception text can quote the address, so only our own messages are shown or logged in full.
                    item.State = DownloadState.Failed;
                    item.Error = ex is DownloadException ? ex.Message : "The download failed.";
                    _log.LogWarning("Download failed for {Title}: {Kind} {Reason}", item.Title, ex.GetType().Name, item.Error);
                    _status.Error($"{item.Title}: {item.Error}");
                }
                Changed?.Invoke();
            }
        }
        finally { _running = false; }
    }
}
