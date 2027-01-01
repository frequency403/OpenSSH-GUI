using OpenSSH_GUI.Core.Lib.Agent;
using OpenSSH_GUI.Core.Lib.AuthorizedKeys;
using OpenSSH_GUI.Core.Lib.Keys;

namespace OpenSSH_GUI.Core.Interfaces;

/// <summary>
///     Works with the keys of smart cards and tokens. The private keys stay on the card, and a PKCS#11 driver of its
///     manufacturer or of OpenSC makes them available to OpenSSH.
/// </summary>
public interface ISmartcardService
{
    /// <summary>A Flatpak cannot start programs of the system.</summary>
    bool IsAvailable { get; }

    /// <summary>Finds the drivers of OpenSC and Yubico in the directories where their packages install them.</summary>
    IReadOnlyList<string> FindDrivers();

    /// <summary>Reads the public keys of all connected cards. This needs no PIN.</summary>
    /// <param name="driver">The path of the PKCS#11 library.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The keys, or an empty list if there is no card or no key on it.</returns>
    /// <exception cref="KeyOperationException">OpenSSH is not installed, or it cannot use the driver.</exception>
    Task<IReadOnlyList<AuthorizedKey>> GetKeysAsync(string driver, CancellationToken cancellationToken = default);

    /// <summary>
    ///     Makes the keys of the connected cards available through the SSH agent. The PIN is used exactly once, because a card
    ///     locks itself after a few wrong attempts.
    /// </summary>
    /// <exception cref="KeyOperationException">The agent refused the driver or the PIN.</exception>
    /// <exception cref="SshAgentUnavailableException">No agent answers.</exception>
    Task AddToAgentAsync(string driver, ReadOnlyMemory<byte> pin, CancellationToken cancellationToken = default);

    /// <summary>Removes the keys of the driver from the SSH agent. The card is not changed.</summary>
    /// <exception cref="SshAgentUnavailableException">No agent answers.</exception>
    Task RemoveFromAgentAsync(string driver, CancellationToken cancellationToken = default);
}
