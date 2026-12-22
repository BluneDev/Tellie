using System.Collections.ObjectModel;
using System.Diagnostics;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Tellie.App.Infrastructure;
using Tellie.App.Services;
using Tellie.Core.Models;
using Tellie.Core.Settings;
using Tellie.Data;
using Rec = Tellie.Core.Models.Recording;

namespace Tellie.App.ViewModels;

public sealed partial class RecordingItem : ObservableObject
{
    public Rec R { get; private set; }
    public RecordingItem(Rec r) { R = r; }
    public void Update(Rec r) { R = r; OnPropertyChanged(string.Empty); }
    public string Title => R.Title;
    public string Channel => R.ChannelName;
    public string? Logo => R.ChannelLogo;
    public bool IsActive => R.Status == RecStatus.Recording;
    public bool IsScheduled => R.Status == RecStatus.Scheduled;
    public bool OnServer => R.ServerId != null;
    public bool IsPlayable => R.Status is RecStatus.Done or RecStatus.Stopped && !string.IsNullOrEmpty(R.Location) && (OnServer || File.Exists(R.Location));
    private string Size => OnServer ? "on the server" : BytesText.Format(R.Bytes);
    public bool IsProblem => R.Status is RecStatus.Failed or RecStatus.Missed or RecStatus.Skipped;
    public string Group => R.Status switch
    {
        RecStatus.Recording => "Recording now",
        RecStatus.Scheduled => "Scheduled",
        RecStatus.Done or RecStatus.Stopped => "Recorded",
        _ => "Problems",
    };
    public string StatusText => R.Status switch
    {
        RecStatus.Recording => "Recording · " + Size,
        RecStatus.Scheduled => "Scheduled",
        RecStatus.Done => "Done · " + Size,
        RecStatus.Stopped => "Stopped · " + Size,
        RecStatus.Failed => "Failed",
        RecStatus.Missed => "Missed",
        RecStatus.Skipped => "Skipped",
        _ => R.Status.ToString(),
    };
    public string Reason => R.StatusReason ?? "";

    /// <summary>"Blaze · Sun 15/11 01:58 · 37m", as the recordings list shows it.</summary>
    public string Line => $"{Channel} · {DateTimeOffset.FromUnixTimeMilliseconds(R.ScheduledStart).ToLocalTime():ddd d/M HH:mm} · {Math.Max(0, (R.ScheduledEnd - R.ScheduledStart) / 60000)}m"
        + (Reason.Length > 0 ? " · " + Reason : "");
    public string State => IsActive ? $"Recording · ends {DateTimeOffset.FromUnixTimeMilliseconds(R.ScheduledEnd).ToLocalTime():HH:mm}" : StatusText;
    public string When => DateTimeOffset.FromUnixTimeMilliseconds(R.ScheduledStart).ToLocalTime().ToString("ddd d MMM HH:mm")
        + " – " + DateTimeOffset.FromUnixTimeMilliseconds(R.ScheduledEnd).ToLocalTime().ToString("HH:mm");
}

public sealed partial class RecordingsViewModel : ObservableObject
{
    private readonly RecordingRepository _repo;
    private readonly RecordingService _svc;
    private readonly PlaybackService _play;
    private readonly IPlayerHost _host;
    private readonly SettingsStore _settings;
    private readonly StatusService _status;
    private readonly UiTimer _timer = new() { Interval = TimeSpan.FromSeconds(4) };

    public ObservableCollection<RecordingItem> Items { get; } = new();
    [ObservableProperty] private string _folder = "";
    [ObservableProperty] private bool _isEmpty;
    [ObservableProperty] private string _freeSpace = "";

    public RecordingsViewModel(RecordingRepository repo, RecordingService svc, PlaybackService play, IPlayerHost host, SettingsStore settings, StatusService status)
    {
        _repo = repo; _svc = svc; _play = play; _host = host; _settings = settings; _status = status;
        _svc.Changed += () => Ui.Post(() => _ = ReloadAsync());
        _settings.Changed += _ => Ui.Post(UpdateFolder);
        _timer.Tick += async (_, _) => { if (Items.Any(i => i.IsActive || i.IsScheduled)) await ReloadAsync(); };
        _timer.Start();
        UpdateFolder();
        _ = ReloadAsync();
    }

    private void UpdateFolder()
    {
        Folder = RecordingService.Folder(_settings.Current);
        try
        {
            var root = Path.GetPathRoot(Path.GetFullPath(Folder));
            if (!string.IsNullOrEmpty(root) && new DriveInfo(root) is { IsReady: true } d) FreeSpace = BytesText.Format(d.AvailableFreeSpace) + " free";
        }
        catch { FreeSpace = ""; }
    }

    public async Task ReloadAsync()
    {
        var list = await _repo.ListAsync();
        var order = new[] { "Recording now", "Scheduled", "Recorded", "Problems" };
        var sorted = list.Select(r => new RecordingItem(r)).OrderBy(i => Array.IndexOf(order, i.Group)).ThenBy(i => i.IsScheduled ? i.R.ScheduledStart : -i.R.ScheduledStart).ToList();
        // Update in place where possible so the list does not flicker while a recording grows.
        if (sorted.Count == Items.Count && sorted.Select(s => s.R.Id).SequenceEqual(Items.Select(i => i.R.Id)))
            for (var k = 0; k < sorted.Count; k++) Items[k].Update(sorted[k].R);
        else { Items.Clear(); foreach (var s in sorted) Items.Add(s); }
        IsEmpty = Items.Count == 0;
        UpdateFolder();
    }

    [RelayCommand]
    private async Task PlayRecording(RecordingItem? i)
    {
        if (i == null) return;
        if (!i.IsPlayable) { _status.Error("The recording file is missing."); return; }
        if (!await _play.AllowRecordingAsync(i.R)) return;
        if (!i.OnServer) _play.PlayFile(i.R.Location!, i.R.Title);
        else if (await _svc.ServerFileAsync(i.R) is { } file) _play.PlayServerFile(file.Url, file.Headers, i.R.Title);
        else { _status.Error("That playlist no longer has a server key."); return; }
        _host.ShowFull();
    }

    [RelayCommand] private void StopRecording(RecordingItem? i) { if (i != null) _svc.Stop(i.R.Id); }

    [RelayCommand]
    private async Task Delete(RecordingItem? i)
    {
        if (i == null) return;
        if (i.OnServer)
        {
            if (Dialogs.Confirm("Delete recording", $"Delete \"{i.Title}\" from the Dispatcharr server?", "Delete")) await _svc.DeleteAsync(i.R, false);
            return;
        }
        var hasFile = !string.IsNullOrEmpty(i.R.Location) && File.Exists(i.R.Location);
        if (i.IsActive && !Dialogs.Confirm("Stop recording", $"\"{i.Title}\" is recording. Stop and remove it?", "Stop and remove")) return;
        var deleteFile = false;
        if (hasFile)
        {
            if (!Dialogs.Confirm("Delete recording", $"Also delete the video file from disk?\n\n{i.R.Location}", "Delete file too", "Keep file")) deleteFile = false; else deleteFile = true;
        }
        await _svc.DeleteAsync(i.R, deleteFile);
    }

    [RelayCommand]
    private void ShowInFolder(RecordingItem? i)
    {
        var path = i?.R.Location;
        try
        {
            if (!OperatingSystem.IsWindows()) { Directory.CreateDirectory(Folder); Process.Start(new ProcessStartInfo("xdg-open", "\"" + (!string.IsNullOrEmpty(path) && File.Exists(path) ? Path.GetDirectoryName(path) : Folder) + "\"") { UseShellExecute = false }); }
            else if (!string.IsNullOrEmpty(path) && File.Exists(path)) Process.Start("explorer.exe", $"/select,\"{path}\"");
            else { Directory.CreateDirectory(Folder); Process.Start("explorer.exe", $"\"{Folder}\""); }
        }
        catch (Exception ex) { _status.Error("Could not open the folder: " + ex.Message); }
    }

    [RelayCommand]
    private void ChooseFolder()
    {
        var f = Dialogs.PickFolder("Where should recordings be saved?", Folder);
        if (f != null) _settings.Update(s => s.RecordFolder = f);
    }
}
