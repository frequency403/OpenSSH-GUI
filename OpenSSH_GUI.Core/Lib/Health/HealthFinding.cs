using OpenSSH_GUI.Core.Lib.Keys;

namespace OpenSSH_GUI.Core.Lib.Health;

/// <summary>Something that <see cref="Interfaces.IHealthCheckService" /> found in the keys and SSH files of the user.</summary>
public closed record HealthFinding
{
    /// <summary>
    ///     Whether OpenSSH ignores the file or the entry. All other findings are recommendations: OpenSSH works, but something is
    ///     insecure or no longer in use.
    /// </summary>
    public bool IsProblem => this is AccessibleByOthers or OutdatedKey or UnreadableKey or MissingIdentityFile;

    /// <summary>Other accounts can access the private key.</summary>
    public sealed record AccessibleByOthers(SshKeyFile Key) : HealthFinding;

    /// <summary>A DSA key. OpenSSH does not use them by default since version 7.0 and does not know them since version 10.0.</summary>
    /// <param name="FilePath">The private key.</param>
    public sealed record OutdatedKey(string FilePath) : HealthFinding;

    /// <summary>A private key that could not be loaded, so it is missing in the list of keys.</summary>
    public sealed record UnreadableKey(string FilePath) : HealthFinding;

    /// <summary>An <c>IdentityFile</c> that does not exist.</summary>
    /// <param name="IdentityFile">The path as it is written in the SSH config.</param>
    /// <param name="ConfigFile">The SSH config or one of the files that it includes.</param>
    /// <param name="Line">The line, starting at 1.</param>
    public sealed record MissingIdentityFile(string IdentityFile, string ConfigFile, int Line) : HealthFinding;

    /// <summary>A private key that is not encrypted.</summary>
    public sealed record WithoutPassphrase(SshKeyFile Key) : HealthFinding;

    /// <summary>An RSA key that is shorter than the default of <c>ssh-keygen</c>.</summary>
    public sealed record ShortRsaKey(SshKeyFile Key) : HealthFinding;

    /// <summary>A key that is being replaced, while servers still had it at the last connection.</summary>
    public sealed record UnfinishedReplacement(SshKeyFile Key, IReadOnlyList<string> Servers) : HealthFinding;

    /// <summary>A public key without its private key, which is neither in the SSH agent nor used by the SSH config.</summary>
    public sealed record OrphanedPublicKey(string FilePath) : HealthFinding;

    /// <summary>Entries with DSA keys in <c>authorized_keys</c> or <c>known_hosts</c>.</summary>
    public sealed record OutdatedEntries(string FilePath, int Count) : HealthFinding;
}
