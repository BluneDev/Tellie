using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;

namespace Tellie.App.Linux;

/// <summary>An image that loads from a web address or file in the background, cached on disk and in memory.</summary>
public sealed class LogoImage : Image
{
    private int _ticket;
    private bool _resting;
    private string? _address;
    public int DecodeWidth { get; set; } = 160;

    public LogoImage() { Stretch = Stretch.Uniform; }

    public static LogoImage For(string? address, int decodeWidth = 160, Stretch stretch = Stretch.Uniform) =>
        new() { DecodeWidth = decodeWidth, Stretch = stretch, Address = address };

    public string? Address { get => _address; set { _address = value; Load(); } }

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
        var address = _address;
        var ticket = ++_ticket;
        Source = null;
        if (_resting || string.IsNullOrWhiteSpace(address)) return;
        if (LogoCache.TryGet(address, DecodeWidth, out var hit)) { Source = hit; return; }
        var image = await LogoCache.LoadAsync(address, DecodeWidth);
        Dispatcher.UIThread.Post(() =>
        {
            if (ticket != _ticket) return; // scrolled away or changed while waiting
            Source = image;
            if (image != null) Motion.Arrive(this);
        });
    }
}
