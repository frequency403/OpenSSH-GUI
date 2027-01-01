using Material.Icons;
using OpenSSH_GUI.Core.Enums;
using OpenSSH_GUI.Core.Lib.Keys;
using OpenSSH_GUI.Dialogs.Enums;
using OpenSSH_GUI.Dialogs.Interfaces;
using OpenSSH_GUI.Resources;

namespace OpenSSH_GUI.Extensions;

/// <summary>Shows the errors of the key manager in the language of the user.</summary>
public static class KeyErrorExtensions
{
    extension(Exception exception)
    {
        /// <summary>The translated text of a <see cref="KeyOperationException" />. Errors of the operating system keep their own message.</summary>
        public string KeyErrorText => exception switch
        {
            KeyOperationException { Error: KeyOperationError.Busy } => StringsAndTexts.KeyErrorBusy,
            KeyOperationException { Error: KeyOperationError.FileExists } e => string.Format(StringsAndTexts.KeyErrorFileExists, e.FileName),
            KeyOperationException { Error: KeyOperationError.InvalidFileName } => StringsAndTexts.FileInfoWindowFilenameInvalid,
            KeyOperationException { Error: KeyOperationError.NotLoaded } => StringsAndTexts.KeyErrorNotLoaded,
            KeyOperationException { Error: KeyOperationError.NotAPrivateKey } e => string.Format(StringsAndTexts.MainWindowImportKeyNotAPrivateKey, e.FileName),
            KeyOperationException { Error: KeyOperationError.OpenSshMissing } e => string.Format(StringsAndTexts.KeyErrorOpenSshMissing, e.FileName),
            KeyOperationException { Error: KeyOperationError.SecurityKeyNotFound } => StringsAndTexts.KeyErrorSecurityKeyNotFound,
            KeyOperationException { Error: KeyOperationError.SecurityKeyNotSupported } => StringsAndTexts.KeyErrorSecurityKeyNotSupported,
            KeyOperationException { Error: KeyOperationError.SecurityKeyWrongPin } => StringsAndTexts.KeyErrorSecurityKeyWrongPin,
            KeyOperationException { Error: KeyOperationError.NotInAgent } e => string.Format(StringsAndTexts.KeyErrorNotInAgent, e.FileName),
            KeyOperationException { Error: KeyOperationError.SmartcardDriverFailed } e => string.Format(StringsAndTexts.KeyErrorSmartcardDriverFailed, e.FileName),
            KeyOperationException { Error: KeyOperationError.SmartcardRefused } => StringsAndTexts.KeyErrorSmartcardRefused,
            AggregateException e => string.Join(Environment.NewLine, e.InnerExceptions.Select(inner => inner.KeyErrorText)),
            _ => exception.Message
        };
    }

    extension(IMessageBoxProvider messageBoxProvider)
    {
        public Task ShowKeyErrorAsync(string title, Exception exception) =>
            messageBoxProvider.ShowMessageBoxAsync(title, exception.KeyErrorText, MessageBoxButtons.Ok, MaterialIconKind.ErrorOutline);
    }
}
