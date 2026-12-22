using Tellie.Core.Models;
using Tellie.Core.Settings;
using Tellie.Data.Services;
using Microsoft.Extensions.DependencyInjection;

namespace Tellie.App.Infrastructure;

/// <summary>Which picture stands for a channel: yours, else the free logo set's, else the playlist's.</summary>
public static class ChannelLogos
{
    /// <summary>The app's services; the head sets this at start.</summary>
    public static IServiceProvider? Services { get; set; }

    // The free set comes before the playlist because providers often force every logo into a square, pinching wide ones.
    public static string? For(Channel channel)
    {
        if (!string.IsNullOrEmpty(channel.CustomLogo)) return channel.CustomLogo;
        if (Services == null) return channel.Logo ?? channel.EpgLogo;
        var order = Services!.GetRequiredService<SettingsStore>().Current.LogoOrder;
        if (order.Contains(LogoKind.OpenSource) && Services!.GetRequiredService<LogoService>().Match(channel.DisplayName) is { } sharp) return sharp;
        return (order.Contains(LogoKind.Playlist) ? channel.Logo : null) ?? channel.EpgLogo;
    }
}
