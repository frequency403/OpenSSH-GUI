using OpenSSH_GUI.Core.Interfaces;
using OpenSSH_GUI.Dialogs.Interfaces;
using OpenSSH_GUI.Dialogs.Models;
using OpenSSH_GUI.Resources;

namespace OpenSSH_GUI.Services;

/// <summary>Asks for the password that <c>sudo</c> needs on a server.</summary>
public sealed class SudoPasswordPrompt(IMessageBoxProvider messageBoxProvider) : ISudoPasswordPrompt
{
    /// <inheritdoc />
    public Task<SecureInputResult?> RequestPasswordAsync(string account) =>
        messageBoxProvider.ShowSecureInputAsync(StringsAndTexts.SudoPasswordTitle, string.Format(StringsAndTexts.SudoPasswordText, account));
}
