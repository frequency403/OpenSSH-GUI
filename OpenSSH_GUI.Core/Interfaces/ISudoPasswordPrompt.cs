using OpenSSH_GUI.Dialogs.Models;

namespace OpenSSH_GUI.Core.Interfaces;

/// <summary>Asks for the password that <c>sudo</c> needs on a server.</summary>
public interface ISudoPasswordPrompt
{
    /// <param name="account">The user and the server.</param>
    /// <returns>The password, or <see langword="null" /> if the user cancels. The caller disposes it.</returns>
    Task<SecureInputResult?> RequestPasswordAsync(string account);
}
