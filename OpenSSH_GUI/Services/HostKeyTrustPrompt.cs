using Avalonia.Threading;
using Material.Icons;
using OpenSSH_GUI.Core.Interfaces;
using OpenSSH_GUI.Core.Lib.HostKeys;
using OpenSSH_GUI.Dialogs.Extensions;
using OpenSSH_GUI.Dialogs.Interfaces;
using OpenSSH_GUI.Resources;

namespace OpenSSH_GUI.Services;

/// <summary>
///     Shows the fingerprint of an unknown server host key and lets the user decide whether to trust it.
/// </summary>
public sealed class HostKeyTrustPrompt(IMessageBoxProvider messageBoxProvider) : IHostKeyTrustPrompt
{
    /// <inheritdoc />
    public async Task<bool> ConfirmUnknownHostKeyAsync(HostKeyInfo hostKey, IReadOnlyList<string> knownKeyTypes)
    {
        var text = string.Format(
            StringsAndTexts.HostKeyUnknownText, hostKey.KnownHostsName, hostKey.KeyType, hostKey.FingerprintSha256);
        if (knownKeyTypes.Count > 0)
            text = $"{string.Format(StringsAndTexts.HostKeyOtherTypeText, string.Join(", ", knownKeyTypes))}\n\n{text}";
        return await Dispatcher.UIThread.InvokeAsync(() => messageBoxProvider.ConfirmAsync(
            StringsAndTexts.HostKeyUnknownTitle, text, MaterialIconKind.ShieldAlertOutline));
    }
}
