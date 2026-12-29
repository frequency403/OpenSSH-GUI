using OpenSSH_GUI.Core.Lib.HostKeys;

namespace OpenSSH_GUI.Core.Interfaces;

/// <summary>
///     Asks the user whether an unknown server host key should be trusted (trust on first use).
/// </summary>
public interface IHostKeyTrustPrompt
{
    /// <param name="hostKey">The key that the server presented.</param>
    /// <param name="knownKeyTypes">
    ///     The types of the keys that <c>known_hosts</c> already contains for this host. A server normally still has them, so the
    ///     user has to know that this key is an unexpected one.
    /// </param>
    /// <returns><c>true</c> if the user confirmed the fingerprint and the key should be trusted.</returns>
    Task<bool> ConfirmUnknownHostKeyAsync(HostKeyInfo hostKey, IReadOnlyList<string> knownKeyTypes);
}
