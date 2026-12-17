using Tellie.Core.Models;
using Tellie.Core.Settings;
using Tellie.Data.Services;
using Microsoft.Extensions.DependencyInjection;

namespace Tellie.App.Infrastructure;

/// <summary>Which picture stands for a channel: yours, else the free logo set's, else the playlist's.</summary>
public static class ChannelLogos
{
    // The free set comes before the playlist because providers often force every logo into a square, pinching wide ones.
    public static string? For(Channel channel)
    {
        if (!string.IsNullOrEmpty(channel.CustomLogo)) return channel.CustomLogo;
        var order = App.Services.GetRequiredService<SettingsStore>().Current.LogoOrder;
        if (order.Contains(LogoKind.OpenSource) && App.Services.GetRequiredService<LogoService>().Match(channel.DisplayName) is { } sharp) return sharp;
        return (order.Contains(LogoKind.Playlist) ? channel.Logo : null) ?? channel.EpgLogo;
    }
}
