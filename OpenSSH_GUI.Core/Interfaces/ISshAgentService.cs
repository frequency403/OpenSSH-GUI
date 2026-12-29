using OpenSSH_GUI.Core.Lib.Agent;
using Renci.SshNet;

namespace OpenSSH_GUI.Core.Interfaces;

/// <summary>Lists, adds and removes the keys of the running SSH agent.</summary>
/// <remarks>Every method throws <see cref="SshAgentUnavailableException" /> when no agent answers.</remarks>
public interface ISshAgentService
{
    /// <summary>Gets the keys the agent holds. Key types that SSH.NET does not know are left out.</summary>
    Task<IReadOnlyList<SshAgentIdentity>> GetIdentitiesAsync(CancellationToken cancellationToken = default);

    /// <summary>Hands a decrypted private key to the agent.</summary>
    Task AddAsync(PrivateKeyFile key, CancellationToken cancellationToken = default);

    /// <summary>Removes one key from the agent. The key file is not changed.</summary>
    Task RemoveAsync(SshAgentIdentity identity, CancellationToken cancellationToken = default);

    /// <summary>Removes all keys from the agent. The key files are not changed.</summary>
    Task RemoveAllAsync(CancellationToken cancellationToken = default);
}
