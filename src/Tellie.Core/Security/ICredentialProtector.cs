namespace Tellie.Core.Security;

/// <summary>Protects playlist addresses and logins at rest. There is deliberately no "store plain on failure" mode.</summary>
public interface ICredentialProtector
{
    string Protect(string plain);
    string Unprotect(string stored);
}

/// <summary>Pass-through for tests only.</summary>
public sealed class NullProtector : ICredentialProtector
{
    public string Protect(string plain) => plain;
    public string Unprotect(string stored) => stored;
}
