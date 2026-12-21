using System.Security.Cryptography;
using Tellie.Data.Services;

namespace Tellie.Tests;

public sealed class FileKeyProtectorTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "tellie-fk-" + Guid.NewGuid().ToString("N"));
    private string Key(string name = "login.key") => Path.Combine(_dir, name);
    public void Dispose() { try { Directory.Delete(_dir, true); } catch { } }

    [Fact]
    public void RoundTrips()
    {
        var p = new FileKeyProtector(Key());
        Assert.Equal("pa$$ w0rd ünï", p.Unprotect(p.Protect("pa$$ w0rd ünï")));
    }

    [Fact]
    public void Output_has_the_filekey1_prefix_and_is_not_the_plain_text()
    {
        var stored = new FileKeyProtector(Key()).Protect("secret");
        Assert.StartsWith("filekey1:", stored);
        Assert.DoesNotContain("secret", stored);
    }

    [Fact]
    public void Same_input_gives_different_output_each_time()
    {
        var p = new FileKeyProtector(Key());
        Assert.NotEqual(p.Protect("secret"), p.Protect("secret"));
    }

    [Fact]
    public void Already_protected_value_is_not_protected_twice()
    {
        var p = new FileKeyProtector(Key());
        var once = p.Protect("secret");
        Assert.Equal(once, p.Protect(once));
    }

    [Fact]
    public void Unprefixed_value_passes_through_Unprotect()
    {
        Assert.Equal("old plain value", new FileKeyProtector(Key()).Unprotect("old plain value"));
    }

    [Fact]
    public void Empty_and_null_pass_through()
    {
        var p = new FileKeyProtector(Key());
        Assert.Equal("", p.Protect(""));
        Assert.Equal("", p.Unprotect(""));
        Assert.Null(p.Protect(null!));
        Assert.Null(p.Unprotect(null!));
    }

    [Fact]
    public void Wrong_key_throws_CryptographicException()
    {
        var stored = new FileKeyProtector(Key("a.key")).Protect("secret");
        Assert.Throws<AuthenticationTagMismatchException>(() => new FileKeyProtector(Key("b.key")).Unprotect(stored));
    }

    [Fact]
    public void Tampered_value_throws_CryptographicException()
    {
        var p = new FileKeyProtector(Key());
        var stored = p.Protect("secret");
        var bytes = Convert.FromBase64String(stored["filekey1:".Length..]);
        bytes[^1] ^= 0xFF;
        Assert.ThrowsAny<CryptographicException>(() => p.Unprotect("filekey1:" + Convert.ToBase64String(bytes)));
    }

    [Fact]
    public void Missing_key_file_is_created_with_32_bytes()
    {
        var path = Key();
        _ = new FileKeyProtector(path).Protect("x");
        Assert.Equal(32, new FileInfo(path).Length);
    }

    [Fact]
    public void Key_is_reused_by_a_second_instance()
    {
        var stored = new FileKeyProtector(Key()).Protect("secret");
        Assert.Equal("secret", new FileKeyProtector(Key()).Unprotect(stored));
    }

    [Fact]
    public void Corrupt_key_file_throws_InvalidDataException_and_is_not_replaced()
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllBytes(Key(), new byte[] { 1, 2, 3 });
        var p = new FileKeyProtector(Key());
        Assert.Throws<InvalidDataException>(() => p.Protect("x"));
        Assert.Equal(new byte[] { 1, 2, 3 }, File.ReadAllBytes(Key()));
    }

    [Fact]
    public void Key_file_is_owner_only_on_unix()
    {
        if (OperatingSystem.IsWindows()) return;
        _ = new FileKeyProtector(Key()).Protect("x");
        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(Key()));
    }

    [Fact]
    public void Default_on_Windows_is_dpapi_and_still_reads_an_existing_dpapi1_value()
    {
        if (!OperatingSystem.IsWindows()) return;
        var stored = new DpapiProtector().Protect("secret");
        Assert.StartsWith("dpapi1:", stored);
        Assert.Equal("secret", CredentialProtectors.CreateDefault(Key()).Unprotect(stored));
    }

    [Fact]
    public void Default_off_Windows_is_the_key_file_protector()
    {
        if (OperatingSystem.IsWindows()) return;
        Assert.StartsWith("filekey1:", CredentialProtectors.CreateDefault(Key()).Protect("x"));
    }
}
