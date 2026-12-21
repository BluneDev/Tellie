using Tellie.Core.Security;

namespace Tellie.Data.Services;

public static class CredentialProtectors
{
    /// <summary>DPAPI on Windows; elsewhere a key file at <paramref name="keyFilePath"/>.</summary>
    public static ICredentialProtector CreateDefault(string keyFilePath) =>
        OperatingSystem.IsWindows() ? new DpapiProtector() : new FileKeyProtector(keyFilePath);
}
