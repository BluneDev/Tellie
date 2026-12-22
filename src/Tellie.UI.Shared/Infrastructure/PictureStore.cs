namespace Tellie.App.Infrastructure;

/// <summary>
/// Decoded pictures kept in memory, limited by the room they take. A limit on their number alone let posters, a few hundred
/// KB each, run to hundreds of MB. When it is full the lot is let go: what is on screen is held by the screen and stays, and
/// the rest is read again from disk when it is wanted.
/// </summary>
public sealed class PictureStore<T> where T : class
{
    private readonly Dictionary<string, T?> _held = new();
    private readonly Func<T, long> _bytes;
    private readonly long _budget;
    private readonly int _count;
    private long _used;

    public PictureStore(Func<T, long> bytes, long budget = 96L * 1024 * 1024, int count = 1500) => (_bytes, _budget, _count) = (bytes, budget, count);

    /// <summary>True when the picture (or the fact that it cannot be had) is already known.</summary>
    public bool TryGet(string key, out T? picture)
    {
        lock (_held) return _held.TryGetValue(key, out picture);
    }

    public void Add(string key, T? picture)
    {
        var size = picture == null ? 0 : _bytes(picture);
        lock (_held)
        {
            if (_held.Remove(key, out var old) && old != null) _used -= _bytes(old);
            if (_held.Count >= _count || _used + size > _budget)
            {
                _held.Clear();
                _used = 0;
            }
            _held[key] = picture;
            _used += size;
        }
    }
}
