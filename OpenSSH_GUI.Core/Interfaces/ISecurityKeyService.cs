using OpenSSH_GUI.Core.Lib.Keys;

namespace OpenSSH_GUI.Core.Interfaces;

/// <summary>Works with FIDO2 security keys through the programs of OpenSSH.</summary>
public interface ISecurityKeyService
{
    /// <summary>A Flatpak has no access to the devices and cannot start programs of the system.</summary>
    bool IsAvailable { get; }

    /// <summary>
    ///     Creates a key on the connected security key, and the files for it. The user has to touch the device, and is asked for
    ///     the PIN if the device needs it. An existing file is never replaced.
    /// </summary>
    /// <exception cref="KeyOperationException">The security key did not create the key.</exception>
    /// <exception cref="OperationCanceledException">The user did not enter the PIN, or the operation was cancelled.</exception>
    Task CreateAsync(string path, SecurityKeyOptions options, CancellationToken cancellationToken = default);

    /// <summary>Adds the key to the SSH agent, and asks for the passphrase if the file has one.</summary>
    /// <exception cref="KeyOperationException">OpenSSH is not installed.</exception>
    /// <exception cref="OperationCanceledException">The user did not enter the passphrase, or the operation was cancelled.</exception>
    Task AddToAgentAsync(SshKeyFile key, CancellationToken cancellationToken = default);
}
