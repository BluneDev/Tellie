using Tellie.Core.Models;
using Tellie.Data;

namespace Tellie.App.Services;

/// <summary>All live channels in memory for number entry, name look-ups and the guide. Rebuilt after a playlist changes.</summary>
public sealed class ChannelIndex
{
    private readonly CatalogueRepository _cat;
    private List<Channel>? _all;
    private readonly SemaphoreSlim _gate = new(1, 1);

    public ChannelIndex(CatalogueRepository cat) => _cat = cat;

    public async Task<IReadOnlyList<Channel>> AllAsync()
    {
        if (_all != null) return _all;
        await _gate.WaitAsync();
        try { _all ??= await _cat.GetAllChannelsAsync(); return _all; }
        finally { _gate.Release(); }
    }

    public async Task<Channel?> ByIdAsync(long id) => (await AllAsync()).FirstOrDefault(c => c.Id == id);

    public async Task<Channel?> ByNumberAsync(int number) =>
        (await AllAsync()).Where(c => !c.Hidden && c.MergedInto == null && c.DisplayNumber == number).OrderBy(c => c.ProviderId).FirstOrDefault();

    public void Invalidate() => _all = null;

    /// <summary>Raised after playlists were added, removed or refreshed, so open pages reload.</summary>
    public event Action? CatalogueChanged;
    public void NotifyCatalogueChanged() => CatalogueChanged?.Invoke();

    /// <summary>Another box's watch history came in: screens showing what was watched should read it again.</summary>
    public event Action? HistoryChanged;
    public void NotifyHistoryChanged() => HistoryChanged?.Invoke();

    /// <summary>New guide data is stored: screens showing programmes should read it again.</summary>
    public event Action? GuideChanged;
    public void NotifyGuideChanged() => GuideChanged?.Invoke();
}
