using System.Text.Json;
using Tellie.Core.Security;

namespace Tellie.Core.Sync;

public enum SyncRole { Off, Master, Follower }

/// <summary>A box this one is master for.</summary>
public sealed class PairedFollower { public string Id { get; set; } = ""; public string Name { get; set; } = ""; public string Key { get; set; } = ""; }

/// <summary>A master this one follows. <see cref="Hash"/> is the last snapshot taken from it (a 304 means nothing changed).</summary>
public sealed class PairedMaster
{
    public string ServiceName { get; set; } = ""; public string Name { get; set; } = ""; public string FollowerId { get; set; } = ""; public string Key { get; set; } = "";
    public string? Hash { get; set; }
    /// <summary>"host:port" typed by hand when the master is not found on the network by name.</summary>
    public string? Address { get; set; }
    public long LastSyncUtc { get; set; }
    /// <summary>Which way of applying the lists this box last used.</summary>
    public int Rev { get; set; }
    /// <summary>The playlists here that this master gave: only these go when it no longer has them. Null until first noted.</summary>
    public List<long>? Playlists { get; set; }
    /// <summary>Watch history: up to when this box has sent its own, by its own clock, and the master's clock at its last answer.</summary>
    public long HistorySent { get; set; }
    public long HistorySince { get; set; }
}

/// <summary>
/// Everything sync keeps. Holds keys, so it is protected as one piece and never part of a backup or the settings file.
/// </summary>
public sealed class SyncState
{
    public SyncRole Role { get; set; }
    public List<PairedFollower> Followers { get; set; } = new();
    public List<PairedMaster> Masters { get; set; } = new();
}

public sealed class SyncStateFile
{
    private readonly string _path;
    private readonly ICredentialProtector _protector;
    private readonly object _gate = new();

    public SyncStateFile(string path, ICredentialProtector protector) { _path = path; _protector = protector; }

    public SyncState Load()
    {
        lock (_gate)
        {
            try
            {
                if (!File.Exists(_path)) return new SyncState();
                return JsonSerializer.Deserialize<SyncState>(_protector.Unprotect(File.ReadAllText(_path))) ?? new SyncState();
            }
            catch (Exception ex) when (ex is IOException or JsonException or System.Security.Cryptography.CryptographicException or FormatException) { return new SyncState(); }
        }
    }

    public void Save(SyncState state)
    {
        lock (_gate)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(_path))!);
            File.WriteAllText(_path, _protector.Protect(JsonSerializer.Serialize(state)));
        }
    }

    /// <summary>Changes the state and saves it, under one lock.</summary>
    public void Update(Action<SyncState> change)
    {
        lock (_gate) { var s = Load(); change(s); Save(s); }
    }
}
