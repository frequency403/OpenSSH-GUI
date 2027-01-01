using System.ComponentModel;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Platform.Storage;
using Material.Icons;
using Microsoft.Extensions.Logging;
using OpenSSH_GUI.Core.Extensions;
using OpenSSH_GUI.Core.Lib.Git;
using OpenSSH_GUI.Core.Lib.Keys;
using OpenSSH_GUI.Core.Lib.Misc;
using OpenSSH_GUI.Dialogs.Enums;
using OpenSSH_GUI.Dialogs.Extensions;
using OpenSSH_GUI.Extensions;
using OpenSSH_GUI.Resources;
using OpenSSH_GUI.Views;
using ReactiveUI.SourceGenerators;
using Renci.SshNet.Common;

namespace OpenSSH_GUI.ViewModels;

/// <summary>Sets a key up for the Git hosts of the settings and for Git.</summary>
public partial class MainWindowViewModel
{
    /// <summary>The Git hosts of the settings. The file can be edited while the application is running, so they are checked here too.</summary>
    public IEnumerable<GitHost> GitHosts => _applicationConfiguration.Current.GitHosts.Where(host => host is { IsValid: true });

    /// <summary>Opens the settings at the list of the Git hosts.</summary>
    [ReactiveCommand]
    private async Task ManageGitHostsAsync(CancellationToken cancellationToken = default)
    {
        var window = await _serviceProvider.ResolveViewAsync<ApplicationSettingsWindow, ApplicationSettingsViewModel>(token: cancellationToken);
        window.ScrollToGitHosts();
        await _dialogHost.ShowDialog(window);
    }

    /// <summary>Copies the public key and opens the page where the user adds it to the account.</summary>
    [ReactiveCommand]
    private async Task OpenGitKeyPageAsync(GitHostKey target)
    {
        try
        {
            if (GetTopLevel() is not { Clipboard: { } clipboard, Launcher: { } launcher }) return;
            await clipboard.SetValueAsync(DataFormat.Text, target.Key.PublicKey);
            await clipboard.FlushAsync();
            Activities.AddSuccess(string.Format(StringsAndTexts.ActivityPublicKeyCopied, target.Key.FileName));
            if (!await launcher.LaunchUriAsync(target.Host.KeyPage))
                await _messageBoxProvider.ShowMessageBoxAsync(
                    target.Host.Name, string.Format(StringsAndTexts.MainWindowGitPageNotOpened, target.Host.KeyPage),
                    MessageBoxButtons.Ok, MaterialIconKind.WarningOutline);
        }
        catch (Exception e)
        {
            _logger.LogError(e, "Error opening the key page of {host}", target.Host.Name);
            await _messageBoxProvider.ShowErrorMessageBoxAsync(e);
        }
    }

    /// <summary>Opens the SSH config editor with a new block for the key. Nothing is saved until the user confirms.</summary>
    [ReactiveCommand]
    private async Task AddGitHostAsync(GitHostKey target, CancellationToken cancellationToken = default)
    {
        var window = await _serviceProvider.ResolveViewAsync<EditSshConfigWindow, EditSshConfigViewModel>(token: cancellationToken);
        window.ViewModel!.AddGitHost(target);
        await _dialogHost.ShowDialog(window);
    }

    /// <summary>Logs in like <c>ssh -T git@github.com</c> and shows the answer, which names the account.</summary>
    [ReactiveCommand]
    private async Task TestGitLoginAsync(GitHostKey target, CancellationToken cancellationToken = default)
    {
        var (host, key) = target;
        using var activity = Activities.Start(string.Format(StringsAndTexts.ActivityGitTestingLogin, host.Name));
        try
        {
            var answer = await ServerConnectionService.GetLoginMessageAsync(
                new KeyConnectionCredentials(host.Address, host.User, key), cancellationToken);
            var text = string.Format(StringsAndTexts.MainWindowGitLoginSucceeded, host.Name, key.FileName);
            activity.Succeed(text);
            await _messageBoxProvider.ShowMessageBoxAsync(
                host.Name, $"{text}\n\n{answer}".TrimEnd(),
                MessageBoxButtons.Ok, MaterialIconKind.InformationOutline);
        }
        catch (SshAuthenticationException e)
        {
            _logger.LogInformation(e, "{host} rejected the key", host.Name);
            var text = string.Format(StringsAndTexts.MainWindowGitLoginRejected, host.Name, key.FileName);
            activity.Fail(text);
            await _messageBoxProvider.ShowMessageBoxAsync(
                host.Name, text,
                MessageBoxButtons.Ok, MaterialIconKind.WarningOutline);
        }
        catch (Exception e)
        {
            _logger.LogError(e, "Error testing the login at {host}", host.Name);
            activity.Fail(e.KeyErrorText);
            await _messageBoxProvider.ShowKeyErrorAsync(host.Name, e);
        }
    }

    /// <summary>Lets Git sign every commit with the key, after a confirmation that names all changes. A Flatpak cannot start Git, so there the user gets the commands.</summary>
    [ReactiveCommand]
    private async Task SignCommitsAsync(SshKeyFile key, CancellationToken cancellationToken = default)
    {
        var title = StringsAndTexts.MainWindowGitSignCommits;
        try
        {
            if (!_gitConfigService.IsAvailable)
            {
                var commands = _gitConfigService.GetSigningCommands(key);
                if (GetTopLevel() is not { Clipboard: { } clipboard }) return;
                await clipboard.SetValueAsync(DataFormat.Text, commands);
                await clipboard.FlushAsync();
                await _messageBoxProvider.ShowMessageBoxAsync(
                    title, string.Format(StringsAndTexts.MainWindowGitSignCommands, commands), MessageBoxButtons.Ok, MaterialIconKind.InformationOutline);
                return;
            }

            var changes = await _gitConfigService.GetSigningChangesAsync(key, cancellationToken);
            if (changes.Count > 0)
            {
                var list = string.Join(Environment.NewLine, changes.Select(DescribeChange));
                if (!await _messageBoxProvider.ConfirmAsync(title, string.Format(StringsAndTexts.MainWindowGitSignQuestion, list))) return;
                await _gitConfigService.ApplyAsync(changes, cancellationToken);
                Activities.AddSuccess(string.Format(StringsAndTexts.ActivityGitSigning, key.FileName));
            }

            await _messageBoxProvider.ShowMessageBoxAsync(
                title, string.Format(StringsAndTexts.MainWindowGitSignDone, key.FileName), MessageBoxButtons.Ok, MaterialIconKind.InformationOutline);
        }
        catch (Win32Exception e)
        {
            _logger.LogInformation(e, "Git could not be started");
            await _messageBoxProvider.ShowMessageBoxAsync(title, StringsAndTexts.MainWindowGitNotFound, MessageBoxButtons.Ok, MaterialIconKind.WarningOutline);
        }
        catch (Exception e)
        {
            _logger.LogError(e, "Error changing the Git configuration");
            Activities.AddFailure(title, e.Message);
            await _messageBoxProvider.ShowErrorMessageBoxAsync(e);
        }
    }

    private static string DescribeChange(GitSetting change)
    {
        var line = $"{change.Name} = {change.Value}";
        return change.CurrentValue is null ? line : $"{line} {string.Format(StringsAndTexts.MainWindowGitSettingBefore, change.CurrentValue)}";
    }
}
