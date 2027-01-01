using OpenSSH_GUI.Core.Interfaces;
using OpenSSH_GUI.Dialogs.Interfaces;
using OpenSSH_GUI.Dialogs.Models;
using OpenSSH_GUI.Resources;

namespace OpenSSH_GUI.Services;

/// <summary>Asks for the secrets that OpenSSH needs for a security key.</summary>
public sealed class SecurityKeyPrompt(IMessageBoxProvider messageBoxProvider) : ISecurityKeyPrompt
{
    /// <inheritdoc />
    public Task<SecureInputResult?> RequestPinAsync(bool isRetry) => messageBoxProvider.ShowSecureInputAsync(
        StringsAndTexts.SecurityKeyPinTitle, isRetry ? StringsAndTexts.SecurityKeyPinRetry : StringsAndTexts.SecurityKeyPinPrompt);

    /// <inheritdoc />
    public Task<SecureInputResult?> RequestPassphraseAsync(string fileName, bool isRetry) => messageBoxProvider.ShowSecureInputAsync(
        StringsAndTexts.SecurityKeyPassphraseTitle,
        string.Format(isRetry ? StringsAndTexts.SecurityKeyPassphraseRetry : StringsAndTexts.SecurityKeyPassphrasePrompt, fileName));
}
