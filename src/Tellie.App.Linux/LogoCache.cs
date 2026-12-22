using Tellie.App.Infrastructure;
using System.Collections.Concurrent;
using Avalonia.Media.Imaging;
using Microsoft.Extensions.DependencyInjection;
using Tellie.Data.Services;

namespace Tellie.App.Linux;

/// <summary>Channel logos for drawing: looked up at once when known, otherwise fetched (and cached on disk) in the background.</summary>
public static class LogoCache
{
    private static readonly PictureStore<Bitmap> Memory = new(b => (long)b.PixelSize.Width * b.PixelSize.Height * 4);
    private static readonly ConcurrentDictionary<string, Task<Bitmap?>> Loading = new();
    private static readonly SemaphoreSlim Gate = new(8);

    /// <summary>True when the picture (or the fact that it cannot be had) is already known.</summary>
    public static bool TryGet(string address, int width, out Bitmap? image) => Memory.TryGet(address + "|" + width, out image);

    public static Task<Bitmap?> LoadAsync(string address, int width)
    {
        var key = address + "|" + width;
        if (Memory.TryGet(key, out var hit)) return Task.FromResult(hit);
        return Loading.GetOrAdd(key, _ => Fetch(address, width, key));
    }

    private static async Task<Bitmap?> Fetch(string address, int width, string key)
    {
        await Task.Yield();
        Bitmap? img = null;
        try
        {
            await Gate.WaitAsync();
            try
            {
                string? file = address;
                if (address.StartsWith("http", StringComparison.OrdinalIgnoreCase) && App.Services != null)
                    file = await App.Services.GetRequiredService<LogoService>().GetCachedFileAsync(address);
                if (file != null && File.Exists(file))
                    img = await Task.Run(() => { try { using var s = File.OpenRead(file); return Bitmap.DecodeToWidth(s, width); } catch { return null; } });
            }
            finally { Gate.Release(); }
        }
        catch { img = null; }
        Memory.Add(key, img);
        Loading.TryRemove(key, out _);
        return img;
    }
}
