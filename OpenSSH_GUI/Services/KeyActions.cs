using System.Security.Authentication;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Platform.Storage;
using Material.Icons;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using OpenSSH_GUI.Core.Extensions;
using OpenSSH_GUI.Core.Interfaces;
using OpenSSH_GUI.Core.Interfaces.Hosts;
using OpenSSH_GUI.Core.Lib.Git;
using OpenSSH_GUI.Core.Lib.Keys;
using OpenSSH_GUI.Core.Lib.Misc;
using OpenSSH_GUI.Core.Services;
using OpenSSH_GUI.Dialogs.Enums;
using OpenSSH_GUI.Dialogs.Extensions;
using OpenSSH_GUI.Dialogs.Interfaces;
using OpenSSH_GUI.Dialogs.Models;
using OpenSSH_GUI.Extensions;
using OpenSSH_GUI.Resources;
using OpenSSH_GUI.ViewModels;
using OpenSSH_GUI.Views;

namespace OpenSSH_GUI.Services;

/// <summary>Changes of a key that several windows offer, with their questions, error messages and entries in the history.</summary>
public sealed class KeyActions(
    ILogger<KeyActions> logger,
    SshKeyManager keyManager,
    IFileOwnershipService ownershipService,
    IMessageBoxProvider messageBoxProvider,
    IServiceProvider serviceProvider,
    ActivityLog activities)
{
    /// <summary>
    ///     Removes the access of other accounts to the key file, after a confirmation. If the file belongs to another
    ///     account, a second question precedes the prompt of the operating system for elevated rights.
    /// </summary>
    public async Task RestrictPermissionsAsync(SshKeyFile key, CancellationToken cancellationToken = default)
    {
        if (!await ConfirmAsync(StringsAndTexts.MainWindowRestrictPermissionsQuestion)) return;
        var result = await keyManager.RestrictPermissionsAsync(key, token: cancellationToken);
        if (result is KeyManagerOperationResult.Failure { Error: UnauthorizedAccessException })
        {
            if (!ownershipService.IsAvailable)
            {
                await messageBoxProvider.ShowMessageBoxAsync(StringsAndTexts.MainWindowRestrictPermissionsTitle,
                    string.Format(StringsAndTexts.MainWindowRestrictPermissionsFlatpak, key.FileName));
                return;
            }

            if (!await ConfirmAsync(StringsAndTexts.MainWindowRestrictPermissionsElevationQuestion)) return;
            result = await keyManager.RestrictPermissionsAsync(key, true, cancellationToken);
        }

        if (result is KeyManagerOperationResult.Failure { Error: var error })
        {
            var text = error is AuthenticationException ? StringsAndTexts.MainWindowRestrictPermissionsNotGranted : error.KeyErrorText;
            activities.AddFailure(StringsAndTexts.MainWindowRestrictPermissionsTitle, text);
            await messageBoxProvider.ShowMessageBoxAsync(StringsAndTexts.MainWindowRestrictPermissionsTitle, text);
        }
        else
        {
            activities.AddSuccess(string.Format(StringsAndTexts.ActivityPermissionsRestricted, key.FileName));
        }

        Task<bool> ConfirmAsync(string question) => messageBoxProvider.ConfirmAsync(
            StringsAndTexts.MainWindowRestrictPermissionsTitle, string.Format(question, key.FileName));
    }

    /// <summary>Asks for a new passphrase and encrypts the key file with it.</summary>
    /// <param name="key">The key. It has to be unlocked.</param>
    /// <param name="minLength">0 if an empty passphrase removes the encryption.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>Whether the file was changed.</returns>
    public async Task<bool> ChangePassphraseAsync(SshKeyFile key, int minLength, CancellationToken cancellationToken = default)
    {
        try
        {
            using var input = await messageBoxProvider.ShowSecureInputAsync(
                new SecureInputParams
                {
                    Buttons = MessageBoxButtons.OkCancel,
                    Icon = MaterialIconKind.KeyOutline,
                    MinLength = minLength,
                    Prompt = string.Format(StringsAndTexts.FileInfoWindowEnterNewPassword, key.FileName),
                    Title = StringsAndTexts.FileInfoWindowChangePassword
                });
            if (input is null)
            {
                logger.LogInformation("User canceled password change");
                return false;
            }

            (await keyManager.ChangePasswordOfKeyAsync(key, input.Value, token: cancellationToken)).ThrowIfFailure();
            logger.LogInformation("Key file password changed");
            activities.AddSuccess(string.Format(StringsAndTexts.ActivityKeyPassphraseChanged, key.FileName));
            return true;
        }
        catch (Exception e)
        {
            logger.LogError(e, "Error changing password of key file");
            activities.AddFailure(StringsAndTexts.FileInfoWindowChangePassword, e.KeyErrorText);
            await messageBoxProvider.ShowKeyErrorAsync(StringsAndTexts.FileInfoWindowChangePassword, e);
            return false;
        }
    }

    /// <summary>Copies the public key and opens the page where the user adds it to the account.</summary>
    /// <param name="target">The Git host and the key.</param>
    /// <param name="topLevel">The window that the user clicked in.</param>
    public async Task OpenGitKeyPageAsync(GitHostKey target, TopLevel? topLevel)
    {
        try
        {
            if (topLevel is not { Clipboard: { } clipboard, Launcher: { } launcher }) return;
            await clipboard.SetValueAsync(DataFormat.Text, target.Key.PublicKey);
            await clipboard.FlushAsync();
            activities.AddSuccess(string.Format(StringsAndTexts.ActivityPublicKeyCopied, target.Key.FileName));
            if (!await launcher.LaunchUriAsync(target.Host.KeyPage))
                await messageBoxProvider.ShowMessageBoxAsync(
                    target.Host.Name, string.Format(StringsAndTexts.MainWindowGitPageNotOpened, target.Host.KeyPage),
                    MessageBoxButtons.Ok, MaterialIconKind.WarningOutline);
        }
        catch (Exception e)
        {
            logger.LogError(e, "Error opening the key page of {host}", target.Host.Name);
            await messageBoxProvider.ShowErrorMessageBoxAsync(e);
        }
    }

    /// <summary>Opens the window that replaces the key on all servers.</summary>
    /// <param name="key">The key to replace. It has to be unlocked, because the application logs in with it.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    public async Task ReplaceAsync(SshKeyFile key, CancellationToken cancellationToken = default) =>
        await serviceProvider.GetRequiredService<IDialogHost>()
            .ShowDialog(await serviceProvider.ResolveViewAsync<KeyRotationWindow, KeyRotationViewModel, SshKeyFile>(key, token: cancellationToken));
}
