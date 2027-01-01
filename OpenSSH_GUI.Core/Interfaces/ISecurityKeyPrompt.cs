using OpenSSH_GUI.Dialogs.Models;

namespace OpenSSH_GUI.Core.Interfaces;

/// <summary>Asks for the secrets that OpenSSH needs for a security key.</summary>
public interface ISecurityKeyPrompt
{
    /// <param name="isRetry">Whether the previous PIN was wrong.</param>
    /// <returns>The PIN of the security key, or <see langword="null" /> if the user cancels. The caller disposes it.</returns>
    Task<SecureInputResult?> RequestPinAsync(bool isRetry);

    /// <param name="fileName">The name of the key file.</param>
    /// <param name="isRetry">Whether the previous passphrase was wrong.</param>
    /// <returns>The passphrase of the key file, or <see langword="null" /> if the user cancels. The caller disposes it.</returns>
    Task<SecureInputResult?> RequestPassphraseAsync(string fileName, bool isRetry);
}
