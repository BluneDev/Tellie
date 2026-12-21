using System.Security.Cryptography;
using System.Text;
using Tellie.Core.Security;

namespace Tellie.Data.Services;

/// <summary>
/// Login protection for systems without DPAPI: AES-256-GCM with a random key kept in a file only its owner can read.
/// A key file that is damaged is reported, never replaced: a new key would make every saved login unreadable.
/// </summary>
public sealed class FileKeyProtector : ICredentialProtector
{
    private const string Prefix = "filekey1:";
    private const int KeySize = 32, NonceSize = 12, TagSize = 16;
    private readonly string _keyFile;
    private readonly object _gate = new();
    private byte[]? _key;

    public FileKeyProtector(string keyFilePath) => _keyFile = keyFilePath;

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
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(_keyFile))!);
            var fresh = RandomNumberGenerator.GetBytes(KeySize);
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

    private byte[] Read()
    {
        var bytes = File.ReadAllBytes(_keyFile);
        if (bytes.Length != KeySize) throw new InvalidDataException("The login key file is damaged: " + _keyFile);
        return bytes;
    }
}
