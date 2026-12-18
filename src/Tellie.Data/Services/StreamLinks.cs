using System.Collections.Concurrent;
using Tellie.Core.Jellyfin;
using Tellie.Core.Models;
using Tellie.Core.Stalker;

namespace Tellie.Data.Services;

/// <summary>What to open: the address and the player identity to send with it.</summary>
public sealed record PlayTarget(string Url, string? UserAgent);

/// <summary>
/// Turns a saved stream link into one that plays. Most links only need the login put in (<see cref="UrlTokens"/>);
/// a Stalker link is a request to the portal, answered afresh each time because its addresses run out.
/// </summary>
public sealed class StreamLinks(HttpClient http)
{
    private readonly ConcurrentDictionary<long, (string Key, StalkerClient Client)> _portals = new();

    public async Task<PlayTarget> ResolveAsync(string stored, Provider provider, CancellationToken ct = default)
    {
        if (!StalkerLink.IsLink(stored)) return new PlayTarget(UrlTokens.Resolve(stored, provider), provider.UserAgent);
        var link = StalkerLink.Parse(stored) ?? throw new StalkerException("This link is not a valid portal link. Update the playlist.");
        var client = PortalFor(provider);
        return new PlayTarget(await client.CreateLinkAsync(link, ct).ConfigureAwait(false), client.Agent);
    }

    /// <summary>One portal session per playlist, a new one when the playlist is edited.</summary>
    public StalkerClient PortalFor(Provider p)
    {
        var key = string.Join('\0', p.Url, p.Username, p.Password, p.UserAgent);
        if (_portals.TryGetValue(p.Id, out var have) && have.Key == key) return have.Client;
        var client = new StalkerClient(http, p.Url, StalkerLogin.From(p.Username, p.Password), p.UserAgent);
        _portals[p.Id] = (key, client);
        return client;
    }

    /// <summary>A Jellyfin or Emby client for an address as typed, naming this PC to the server.</summary>
    public static JellyfinClient MediaClient(HttpClient http, string address, bool emby) =>
        new(http, address, emby, JellyfinClient.DeviceIdFor(Environment.MachineName), Environment.MachineName,
            typeof(StreamLinks).Assembly.GetName().Version?.ToString(3) ?? "1.0.0");

    /// <summary>A client for a saved server (its address, with the token as the playlist's password).</summary>
    public static JellyfinClient MediaServerFor(HttpClient http, Provider p) => MediaClient(http, p.Url, p.Type == ProviderType.Emby);

    public static JellyfinSession SessionFor(Provider p) => new(p.Password ?? "", p.Username ?? "");
}
