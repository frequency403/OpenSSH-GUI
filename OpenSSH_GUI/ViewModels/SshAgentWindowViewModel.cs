using JetBrains.Annotations;
using Material.Icons;
using Microsoft.Extensions.Logging;
using OpenSSH_GUI.Core.Interfaces;
using OpenSSH_GUI.Core.Lib.Agent;
using OpenSSH_GUI.Core.Lib.Keys;
using OpenSSH_GUI.Core.MVVM;
using OpenSSH_GUI.Core.Services;
using OpenSSH_GUI.Dialogs.Enums;
using OpenSSH_GUI.Dialogs.Interfaces;
using OpenSSH_GUI.Extensions;
using OpenSSH_GUI.Resources;
using OpenSSH_GUI.Services;
using ReactiveUI.SourceGenerators;

namespace OpenSSH_GUI.ViewModels;

/// <summary>Shows and changes the keys held by the SSH agent. Every change takes effect immediately.</summary>
[UsedImplicitly]
public sealed partial class SshAgentWindowViewModel(
    ILogger<SshAgentWindowViewModel> logger,
    ISshAgentService agentService,
    ISecurityKeyService securityKeyService,
    IMessageBoxProvider messageBoxProvider,
    SshKeyManager sshKeyManager,
    ActivityLog activities) : ViewModelBase
{
    /// <summary>The unlocked keys and the keys of security keys that the agent does not hold yet.</summary>
    [Reactive] private IReadOnlyList<SshKeyFile> _availableKeys = [];

    /// <summary>Whether a key is missing in <see cref="AvailableKeys" /> only because its passphrase is not known.</summary>
    [Reactive] private bool _hasLockedKeys;

    [Reactive] private IReadOnlyList<SshAgentIdentity> _identities = [];
    [Reactive] private bool _isAvailable;
    [Reactive] private bool _isEmpty;
    [Reactive] private SshKeyFile? _selectedKey;

    /// <summary>How to start the agent on this operating system.</summary>
    public string UnavailableHint { get; } = OperatingSystem.IsWindows()
        ? StringsAndTexts.SshAgentWindowUnavailableWindows
        : StringsAndTexts.SshAgentWindowUnavailableUnix;

    /// <inheritdoc />
    public override async ValueTask InitializeAsync(CancellationToken cancellationToken = default)
    {
        await RefreshAsync(cancellationToken);
        await base.InitializeAsync(cancellationToken);
    }

    [ReactiveCommand]
    private async Task RefreshAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            Identities = await agentService.GetIdentitiesAsync(cancellationToken);
            IsAvailable = true;
        }
        catch (SshAgentUnavailableException e)
        {
            logger.LogInformation(e, "No SSH agent available");
            Identities = [];
            IsAvailable = false;
        }

        IsEmpty = IsAvailable && Identities.Count == 0;
        var loaded = Identities.Select(identity => identity.Fingerprint).ToHashSet();
        var missing = sshKeyManager.SshKeys.Where(key => !loaded.Contains(key.Fingerprint)).ToArray();
        AvailableKeys = [..missing.Where(key => key.PrivateKeyFile is not null || (key.IsSecurityKey && securityKeyService.IsAvailable))];
        HasLockedKeys = IsAvailable && missing.Any(key => key.NeedsPassword);
        SelectedKey = AvailableKeys.FirstOrDefault();
    }

    [ReactiveCommand]
    private Task AddKeyAsync(CancellationToken cancellationToken = default)
    {
        return SelectedKey switch
        {
            { IsSecurityKey: true } key => AddAsync(key, () => securityKeyService.AddToAgentAsync(key, cancellationToken)),
            { PrivateKeyFile: { } privateKey } key => AddAsync(key, () => agentService.AddAsync(privateKey, cancellationToken)),
            _ => Task.CompletedTask
        };

        Task AddAsync(SshKeyFile key, Func<Task> change) =>
            ChangeAsync(change, string.Format(StringsAndTexts.ActivityAgentKeyAdded, key.FileName), cancellationToken);
    }

    [ReactiveCommand]
    private Task RemoveKeyAsync(SshAgentIdentity identity, CancellationToken cancellationToken = default) =>
        ChangeAsync(() => agentService.RemoveAsync(identity, cancellationToken), string.Format(StringsAndTexts.ActivityAgentKeyRemoved, identity.Comment is { Length: > 0 } comment ? comment : identity.Fingerprint), cancellationToken);

    [ReactiveCommand]
    private async Task RemoveAllKeysAsync(CancellationToken cancellationToken = default)
    {
        if (!await messageBoxProvider.ConfirmRemovalAsync(StringsAndTexts.SshAgentWindowRemoveAll, StringsAndTexts.SshAgentWindowRemoveAllQuestion)) return;
        await ChangeAsync(() => agentService.RemoveAllAsync(cancellationToken), StringsAndTexts.ActivityAgentCleared, cancellationToken);
    }

    private async Task ChangeAsync(Func<Task> change, string successText, CancellationToken cancellationToken)
    {
        try
        {
            await change();
            activities.AddSuccess(successText);
        }
        catch (OperationCanceledException)
        {
            logger.LogInformation("The change of the SSH agent was cancelled");
        }
        catch (Exception e)
        {
            logger.LogError(e, "The SSH agent did not accept the change");
            var text = string.Format(StringsAndTexts.SshAgentWindowChangeFailed, e.KeyErrorText);
            activities.AddFailure(text);
            await messageBoxProvider.ShowMessageBoxAsync(
                StringsAndTexts.Error, text,
                MessageBoxButtons.Ok, MaterialIconKind.ErrorOutline);
        }

        await RefreshAsync(cancellationToken);
    }
}
