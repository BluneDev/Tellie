using System.Collections.Concurrent;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;

namespace Tellie.App.Linux;

/// <summary>A picture from a web address (a poster, a still), fetched in the background and kept for this run. Nothing shows until it arrives, or if it cannot be had.</summary>
public sealed class PosterImage : Image
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(20) };
    private static readonly ConcurrentDictionary<string, Task<Bitmap?>> Cache = new();
    private static readonly SemaphoreSlim Gate = new(6); // a page of posters is not asked for all at once

    public PosterImage(string? address, int decodeWidth = 220)
    {
        Stretch = Stretch.UniformToFill;
        if (string.IsNullOrWhiteSpace(address) || !address.StartsWith("http", StringComparison.OrdinalIgnoreCase)) return;
        if (Cache.Count > 600) Cache.Clear();
        var task = Cache.GetOrAdd(address + "|" + decodeWidth, _ => FetchAsync(address, decodeWidth));
        _ = Show(task);
    }

    private async Task Show(Task<Bitmap?> task)
    {
        var bmp = await task;
        if (bmp != null) Dispatcher.UIThread.Post(() => Source = bmp);
    }

    private static async Task<Bitmap?> FetchAsync(string address, int width)
    {
        await Gate.WaitAsync();
        try
        {
            var bytes = await Http.GetByteArrayAsync(address);
            using var ms = new MemoryStream(bytes);
            return Bitmap.DecodeToWidth(ms, width);
        }
        catch { return null; }
        finally { Gate.Release(); }
    }
}
