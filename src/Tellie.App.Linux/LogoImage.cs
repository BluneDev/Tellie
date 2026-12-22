using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;

namespace Tellie.App.Linux;

/// <summary>An image that loads from a web address or file in the background, cached on disk and in memory.</summary>
public sealed class LogoImage : Image
{
    private int _ticket;
    private string? _address;
    public int DecodeWidth { get; set; } = 160;

    public LogoImage() { Stretch = Stretch.Uniform; }

    public static LogoImage For(string? address, int decodeWidth = 160, Stretch stretch = Stretch.Uniform) =>
        new() { DecodeWidth = decodeWidth, Stretch = stretch, Address = address };

    public string? Address { get => _address; set { _address = value; Load(); } }

    private async void Load()
    {
        var address = _address;
        var ticket = ++_ticket;
        Source = null;
        if (string.IsNullOrWhiteSpace(address)) return;
        if (LogoCache.TryGet(address, DecodeWidth, out var hit)) { Source = hit; return; }
        var image = await LogoCache.LoadAsync(address, DecodeWidth);
        Dispatcher.UIThread.Post(() => { if (ticket == _ticket) Source = image; }); // not scrolled away or changed while waiting
    }
}
