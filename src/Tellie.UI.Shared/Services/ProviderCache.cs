using Tellie.Core.Models;
using Tellie.Data;

namespace Tellie.App.Services;

/// <summary>Playlists with their decrypted logins, loaded once. Everything that builds a stream URL goes through here.</summary>
public sealed class ProviderCache
{
    private readonly ProviderRepository _repo;
    private Dictionary<long, Provider>? _all;
    private readonly SemaphoreSlim _gate = new(1, 1);
    public event Action? Changed;

    public ProviderCache(ProviderRepository repo) => _repo = repo;

    public async Task<IReadOnlyList<Provider>> AllAsync()
    {
        await EnsureAsync();
        return _all!.Values.OrderBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    public async Task<Provider?> GetAsync(long id)
    {
        await EnsureAsync();
        return _all!.GetValueOrDefault(id);
    }

    public Provider? Peek(long id) => _all?.GetValueOrDefault(id);

    private async Task EnsureAsync()
    {
        if (_all != null) return;
        await _gate.WaitAsync();
        try { _all ??= (await _repo.ListAsync()).ToDictionary(p => p.Id); }
        finally { _gate.Release(); }
    }

    public void Invalidate() { _all = null; Changed?.Invoke(); }
}
