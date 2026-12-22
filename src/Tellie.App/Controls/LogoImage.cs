using Tellie.App.Infrastructure;
using System.Collections.Concurrent;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Tellie.Data.Services;
using Microsoft.Extensions.DependencyInjection;

namespace Tellie.App.Controls;

/// <summary>An image that loads from a web address or file in the background, caches it on disk and in memory, and never blocks scrolling.</summary>
public sealed class LogoImage : Image
{
    private static readonly PictureStore<ImageSource> Memory = new(i => i is BitmapSource b ? (long)b.PixelWidth * b.PixelHeight * 4 : 0);
    private static readonly ConcurrentDictionary<string, Task<ImageSource?>> Loading = new();
    private static readonly SemaphoreSlim Gate = new(8);

    public static readonly DependencyProperty AddressProperty =
        DependencyProperty.Register(nameof(Address), typeof(string), typeof(LogoImage), new PropertyMetadata(null, (d, _) => ((LogoImage)d).Load()));
    public static readonly DependencyProperty DecodeWidthProperty =
        DependencyProperty.Register(nameof(DecodeWidth), typeof(int), typeof(LogoImage), new PropertyMetadata(160));

    public string? Address { get => (string?)GetValue(AddressProperty); set => SetValue(AddressProperty, value); }
    public int DecodeWidth { get => (int)GetValue(DecodeWidthProperty); set => SetValue(DecodeWidthProperty, value); }

    public LogoImage() { Stretch = Stretch.Uniform; RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.HighQuality); }

    public static LogoImage For(string? address, int decodeWidth = 160, Stretch stretch = Stretch.Uniform) =>
        new() { DecodeWidth = decodeWidth, Address = address, Stretch = stretch };

    private int _ticket;
    private bool _resting;

    /// <summary>Lets the bitmap go while this is far off screen: a long list of posters would otherwise hold hundreds of MB.</summary>
    public void Rest()
    {
        if (_resting) return;
        _resting = true;
        _ticket++; // anything still loading is no longer wanted
        Source = null;
    }

    public void Wake()
    {
        if (!_resting) return;
        _resting = false;
        Load();
    }

    private async void Load()
    {
        var address = Address;
        var ticket = ++_ticket;
        Source = null;
        if (_resting || string.IsNullOrWhiteSpace(address)) return;
        if (TryGet(address, DecodeWidth, out var hit)) { Source = hit; return; }
        var img = await LoadAsync(address, DecodeWidth);
        if (ticket != _ticket) return; // scrolled away or changed while waiting
        Source = img;
        if (img != null) Motion.Arrive(this);
    }

    /// <summary>True when the picture (or the fact that it cannot be loaded) is already known.</summary>
    public static bool TryGet(string address, int width, out ImageSource? image) => Memory.TryGet(address + "|" + width, out image);

    public static Task<ImageSource?> LoadAsync(string address, int width)
    {
        var key = address + "|" + width;
        if (Memory.TryGet(key, out var hit)) return Task.FromResult(hit);
        return Loading.GetOrAdd(key, _ => Fetch(address, width, key));
    }

    private static async Task<ImageSource?> Fetch(string address, int width, string key)
    {
        await Task.Yield();
        ImageSource? img = null;
        try
        {
            await Gate.WaitAsync();
            try
            {
                string? file = address;
                if (address.StartsWith("http", StringComparison.OrdinalIgnoreCase))
                    file = await App.Services.GetRequiredService<LogoService>().GetCachedFileAsync(address);
                if (file != null && File.Exists(file))
                    img = await Task.Run(() => Decode(file, width));
            }
            finally { Gate.Release(); }
        }
        catch { img = null; }
        Memory.Add(key, img);
        Loading.TryRemove(key, out _);
        return img;
    }

    private static ImageSource? Decode(string file, int width)
    {
        try
        {
            var bytes = File.ReadAllBytes(file);
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
            bmp.DecodePixelWidth = width;
            bmp.StreamSource = new MemoryStream(bytes);
            bmp.EndInit(); bmp.Freeze();
            return bmp;
        }
        catch { return null; }
    }
}
