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

    /// <summary>Makes the keys of the connected smart cards available, like <c>ssh-add -s</c>.</summary>
    /// <param name="driver">The path of the PKCS#11 library. The agent loads it.</param>
    /// <param name="pin">The PIN of the card.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    Task AddSmartcardAsync(string driver, string pin, CancellationToken cancellationToken = default);

    /// <summary>Removes the keys of the smart cards that the agent uses through the driver, like <c>ssh-add -e</c>.</summary>
    Task RemoveSmartcardAsync(string driver, CancellationToken cancellationToken = default);

    /// <summary>Removes all keys from the agent. The key files are not changed.</summary>
    Task RemoveAllAsync(CancellationToken cancellationToken = default);
}
