using System.Security.Cryptography;
using System.Text;
using Tellie.Core.Security;

namespace Tellie.Data.Services;

/// <summary>
/// Login protection for systems without DPAPI: AES-256-GCM with a random key. The key is kept in the desktop's keyring where
/// there is one, and otherwise in a file only its owner can read. A key that is damaged or cannot be reached is reported,
/// never replaced: a new key would make every saved login unreadable.
/// </summary>
public sealed class FileKeyProtector : ICredentialProtector
{
    private const string Prefix = "filekey1:";
    private const int KeySize = 32, NonceSize = 12, TagSize = 16;
    private readonly string _keyFile;
    private readonly IKeyring? _keyring;
    private readonly object _gate = new();
    private byte[]? _key;

    public FileKeyProtector(string keyFilePath, IKeyring? keyring = null) => (_keyFile, _keyring) = (keyFilePath, keyring);

    /// <summary>Left beside the data when the key is in the keyring, so that a locked keyring is never taken for a new start.</summary>
    private string Marker => _keyFile + ".keyring";

    public string Protect(string plain)
    {
        if (string.IsNullOrEmpty(plain) || plain.StartsWith(Prefix, StringComparison.Ordinal)) return plain;
        var data = Encoding.UTF8.GetBytes(plain);
        var nonce = RandomNumberGenerator.GetBytes(NonceSize);
        var cipher = new byte[data.Length];
        var tag = new byte[TagSize];
        using (var aes = new AesGcm(Key(), TagSize)) aes.Encrypt(nonce, data, cipher, tag);
        var all = new byte[NonceSize + TagSize + cipher.Length];
        nonce.CopyTo(all, 0); tag.CopyTo(all, NonceSize); cipher.CopyTo(all, NonceSize + TagSize);
        return Prefix + Convert.ToBase64String(all);
    }

    /// <summary>Values without the prefix are returned as they are; one that cannot be decrypted throws <see cref="CryptographicException"/>.</summary>
    public string Unprotect(string stored)
    {
        if (string.IsNullOrEmpty(stored) || !stored.StartsWith(Prefix, StringComparison.Ordinal)) return stored;
        var all = Convert.FromBase64String(stored[Prefix.Length..]);
        if (all.Length < NonceSize + TagSize) throw new CryptographicException("The saved login is too short to be valid.");
        var cipher = all.AsSpan(NonceSize + TagSize);
        var plain = new byte[cipher.Length];
        using (var aes = new AesGcm(Key(), TagSize)) aes.Decrypt(all.AsSpan(0, NonceSize), cipher, all.AsSpan(NonceSize, TagSize), plain);
        return Encoding.UTF8.GetString(plain);
    }

    private byte[] Key()
    {
        lock (_gate)
        {
            if (_key != null) return _key;
            if (File.Exists(_keyFile)) return _key = Read();
            var name = Path.GetFullPath(_keyFile); // one key for each data folder
            if (File.Exists(Marker))
                return _key = Parse(_keyring?.Load(name))
                    ?? throw new CryptographicException("The key to the saved logins is in your keyring, which could not be read. Unlock it and start Tellie again.");
            Directory.CreateDirectory(Path.GetDirectoryName(name)!);
            var fresh = RandomNumberGenerator.GetBytes(KeySize);
            if (_keyring != null)
            {
                // One already there is used (the marker was lost); a new one counts only once it has been read back.
                var kept = Parse(_keyring.Load(name))
                    ?? (_keyring.Save(name, Convert.ToBase64String(fresh)) && Parse(_keyring.Load(name)) is { } back && back.AsSpan().SequenceEqual(fresh) ? fresh : null);
                if (kept != null)
                {
                    File.WriteAllText(Marker, "The key to the saved logins is in the keyring of the desktop.\n");
                    return _key = kept;
                }
            }
            try
            {
                // Created with the owner-only mode from the start, so the key is never readable by others even for a moment.
                var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write, Share = FileShare.None };
                if (!OperatingSystem.IsWindows()) options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
                using var stream = new FileStream(_keyFile, options);
                stream.Write(fresh);
            }
            catch (IOException) when (File.Exists(_keyFile)) { return _key = Read(); } // another instance created it first
            return _key = fresh;
        }
    }

    private static byte[]? Parse(string? stored)
    {
        if (stored == null) return null;
        var bytes = new byte[KeySize + 1];
        return Convert.TryFromBase64String(stored, bytes, out var n) && n == KeySize ? bytes[..n] : null;
    }

    private byte[] Read()
    {
        var bytes = File.ReadAllBytes(_keyFile);
        if (bytes.Length != KeySize) throw new InvalidDataException("The login key file is damaged: " + _keyFile);
        return bytes;
    }
}
