using Tellie.App.ViewModels;
using Tellie.App.Infrastructure;
using Tellie.Core.Settings;

namespace Tellie.App.Linux;

/// <summary>The player's "More" menu: subtitles, audio, picture shape, sleep timer, recording, a saved picture.</summary>
public static class PlayerMenu
{
    public sealed record Entry(string Label, Func<Task> Run);

    public static IReadOnlyList<Entry> Top(PlayerViewModel vm)
    {
        var list = new List<Entry>
        {
            new("Subtitles", () => Pick("Subtitles", Subtitles(vm))),
            new("Audio", () => Pick("Audio", Audio(vm))),
            new("Picture shape", () => Pick("Picture shape", Aspects(vm))),
            new("Sleep timer" + (vm.SleepLabel != null ? " (" + vm.SleepLabel + ")" : ""), () => Pick("Sleep timer", Sleep(vm))),
            new("Save the picture", () => { vm.SnapshotCommand.Execute(null); return Task.CompletedTask; }),
        };
        if (vm.IsLive)
        {
            list.Insert(0, new(vm.IsRecording ? "Stop recording" : "Record this channel", () => vm.RecordNowCommand.ExecuteAsync(null)));
            if (vm.IsBehindLive) list.Insert(1, new("Go to live", () => { vm.GoLiveCommand.Execute(null); return Task.CompletedTask; }));
        }
        return list;
    }

    public static IReadOnlyList<Entry> Subtitles(PlayerViewModel vm)
    {
        var current = vm.Engine.CurrentSubtitleTrack;
        var list = vm.Engine.SubtitleTracks
            .Select(t => new Entry((t.Id == current ? "✓ " : "") + (t.Id < 0 ? "Off" : t.Name), () => { vm.Engine.SetSubtitleTrack(t.Id); return Task.CompletedTask; })).ToList();
        list.Add(new("Load a subtitle file…", () =>
        {
            var path = Dialogs.OpenFile("Subtitle file", "Subtitles (*.srt;*.ass;*.ssa;*.sub;*.vtt)|*.srt;*.ass;*.ssa;*.sub;*.vtt");
            if (path != null) vm.Engine.AddSubtitleFile(path);
            return Task.CompletedTask;
        }));
        return list;
    }

    public static IReadOnlyList<Entry> Audio(PlayerViewModel vm)
    {
        var current = vm.Engine.CurrentAudioTrack;
        var list = vm.Engine.AudioTracks
            .Select(t => new Entry((t.Id == current ? "✓ " : "") + t.Name, () => { vm.Engine.SetAudioTrack(t.Id); return Task.CompletedTask; })).ToList();
        list.Add(new("Audio earlier (−50 ms)", () => { vm.ChangeAudioDelay(-50); return Task.CompletedTask; }));
        list.Add(new("Audio later (+50 ms)", () => { vm.ChangeAudioDelay(+50); return Task.CompletedTask; }));
        return list;
    }

    public static IReadOnlyList<Entry> Aspects(PlayerViewModel vm) =>
        Enum.GetValues<VideoAspect>().Select(a => new Entry(PlayerViewModel.AspectName(a), () => { vm.SetAspect(a); return Task.CompletedTask; })).ToList();

    public static IReadOnlyList<Entry> Sleep(PlayerViewModel vm)
    {
        var list = new[] { 15, 30, 45, 60, 90, 120 }
            .Select(m => new Entry(m < 60 ? $"{m} minutes" : m == 60 ? "1 hour" : m == 90 ? "1 hour 30 minutes" : "2 hours", () => { vm.SleepIn(m); return Task.CompletedTask; })).ToList();
        if (vm.SleepLabel != null) list.Add(new("Off", () => { vm.SleepIn(0); return Task.CompletedTask; }));
        return list;
    }

    private static async Task Pick(string title, IReadOnlyList<Entry> entries)
    {
        if (entries.Count == 0) return;
        var i = await MenuDialog.ShowAsync(title, entries.Select(e => e.Label).ToList());
        if (i is { } n) await entries[n].Run();
    }

    public static Task ShowAsync(PlayerViewModel vm) => Pick("Player", Top(vm));
}
