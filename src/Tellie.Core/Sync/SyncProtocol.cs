using System.Security.Cryptography;
using System.Text;

namespace Tellie.Core.Sync;

public enum SyncPath { Hello, Pair, Snapshot, History }

/// <summary>One request to the master. <see cref="Headers"/> keys are lower case.</summary>
public sealed record SyncRequest(SyncPath Path, IReadOnlyDictionary<string, string> Headers);

/// <summary>
/// The LAN sync both Tellie apps speak (the Android side is <c>data/sync/SyncProtocol.kt</c>): a master advertises a
/// <c>_tellie-sync._tcp</c> service and answers three requests over plain HTTP; the snapshot itself is sealed with
/// AES-256-GCM under a key made for each follower at pairing, so nothing readable crosses the network.
/// </summary>
public static class SyncProtocol
{
    public const string Service = "_tellie-sync._tcp";
    /// <summary>Added to the box's name in the advertised service name (Android 14 wants names unique across services).</summary>
    public const string ServiceSuffix = " (Tellie)";
    /// <summary>The port a master listens on when it is free (Android's <c>SYNC_PORT</c>).</summary>
    public const int Port = 47810;
    public const int PairTries = 5;
    public const long PairMs = 120_000;

    public const string HelloPath = "/tellie/sync/v1/hello";
    public const string PairPath = "/tellie/sync/v1/pair";
    public const string SnapshotPath = "/tellie/sync/v1/snapshot";
    public const string HistoryPath = "/tellie/sync/v1/history";

    /// <summary>Header a follower sends to say it keeps its own settings when the snapshot says it carries none.</summary>
    public const string KeepsSettingsHeader = "X-Keeps-Settings";

    public static byte[] NewKey() => RandomNumberGenerator.GetBytes(32);
    public static string NewFollowerId() => Convert.ToHexString(RandomNumberGenerator.GetBytes(12)).ToLowerInvariant();
    public static string NewPairCode() => RandomNumberGenerator.GetInt32(1_000_000).ToString("D6");

    /// <summary>AES-256-GCM: a 12-byte IV, then the ciphertext, then the 16-byte tag (what Android's <c>seal</c> writes).</summary>
    public static byte[] Seal(byte[] key, byte[] plain)
    {
        var iv = RandomNumberGenerator.GetBytes(12);
        var cipher = new byte[plain.Length];
        var tag = new byte[16];
        using var aes = new AesGcm(key, 16);
        aes.Encrypt(iv, plain, cipher, tag);
        var sealedBytes = new byte[12 + cipher.Length + 16];
        iv.CopyTo(sealedBytes, 0); cipher.CopyTo(sealedBytes, 12); tag.CopyTo(sealedBytes, 12 + cipher.Length);
        return sealedBytes;
    }

    /// <summary>Throws <see cref="CryptographicException"/> for a wrong key or a changed message.</summary>
    public static byte[] Open(byte[] key, byte[] sealedBytes)
    {
        if (sealedBytes.Length < 12 + 16) throw new CryptographicException("Message too short.");
        var cipherLength = sealedBytes.Length - 12 - 16;
        var plain = new byte[cipherLength];
        using var aes = new AesGcm(key, 16);
        aes.Decrypt(sealedBytes.AsSpan(0, 12), sealedBytes.AsSpan(12, cipherLength), sealedBytes.AsSpan(12 + cipherLength, 16), plain);
        return plain;
    }

    public static string Sha256Hex(byte[] data) => Convert.ToHexString(SHA256.HashData(data)).ToLowerInvariant();

    public static byte[] FromHex(string hex) => Convert.FromHexString(hex);
    public static string ToHex(byte[] bytes) => Convert.ToHexString(bytes).ToLowerInvariant();

    /// <summary>The request line must match exactly (no query string); anything else is null.</summary>
    public static SyncRequest? ParseRequest(string head)
    {
        var lines = head.Split("\r\n");
        var first = lines[0].Split(' ');
        if (first.Length != 3 || !first[2].StartsWith("HTTP/1.", StringComparison.Ordinal)) return null;
        SyncPath? path = (first[0], first[1]) switch
        {
            ("POST", HelloPath) => SyncPath.Hello,
            ("POST", PairPath) => SyncPath.Pair,
            ("GET", SnapshotPath) => SyncPath.Snapshot,
            ("POST", HistoryPath) => SyncPath.History,
            _ => null,
        };
        if (path == null) return null;
        var headers = new Dictionary<string, string>();
        foreach (var l in lines.Skip(1))
        {
            var i = l.IndexOf(':');
            if (i > 0) headers[l[..i].Trim().ToLowerInvariant()] = l[(i + 1)..].Trim();
        }
        return new SyncRequest(path.Value, headers);
    }

    /// <summary>Printable, one line, short: it is shown on the other box's screen.</summary>
    public static string CleanName(string? s, string fallback = "A box")
    {
        var t = new string((s ?? "").Where(c => !char.IsControl(c)).ToArray()).Trim();
        if (t.Length > 40) t = t[..40];
        return t.Length == 0 ? fallback : t;
    }
}

/// <summary>One pairing on the master: the code on screen, at most <see cref="SyncProtocol.PairTries"/> guesses, for <see cref="SyncProtocol.PairMs"/>.</summary>
public sealed class Pairing
{
    private readonly long _startedAt;
    private readonly Func<long> _now;
    private int _tries;

    public Pairing(string followerName, string? code = null, Func<long>? now = null)
    {
        FollowerName = followerName;
        Code = code ?? SyncProtocol.NewPairCode();
        _now = now ?? (() => Environment.TickCount64);
        _startedAt = _now();
    }

    public string FollowerName { get; }
    public string Code { get; }
    public bool IsOpen { get { lock (this) return _tries < SyncProtocol.PairTries && _now() - _startedAt < SyncProtocol.PairMs; } }

    public bool TryCode(string guess)
    {
        lock (this)
        {
            if (!IsOpen) return false;
            _tries++;
            var ok = CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(guess), Encoding.UTF8.GetBytes(Code));
            if (ok) _tries = SyncProtocol.PairTries; // one use
            return ok;
        }
    }
}
