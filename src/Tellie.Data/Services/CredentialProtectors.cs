using Tellie.Core.Security;

namespace Tellie.Data.Services;

public static class CredentialProtectors
{
    /// <summary>DPAPI on Windows; elsewhere a key kept in the desktop's keyring, or in a file at <paramref name="keyFilePath"/> where there is none.</summary>
    public static ICredentialProtector CreateDefault(string keyFilePath) =>
        OperatingSystem.IsWindows() ? new DpapiProtector() : new FileKeyProtector(keyFilePath, new SecretServiceKeyring());
}
