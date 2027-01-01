using JetBrains.Annotations;
using Microsoft.Extensions.Logging;
using OpenSSH_GUI.Core.Extensions;
using OpenSSH_GUI.Core.Interfaces;
using OpenSSH_GUI.Core.Interfaces.Hosts;
using OpenSSH_GUI.Core.Lib.Health;
using OpenSSH_GUI.Core.Lib.Keys;
using OpenSSH_GUI.Core.Lib.Misc;
using OpenSSH_GUI.Core.MVVM;
using OpenSSH_GUI.Core.Services;
using OpenSSH_GUI.Dialogs.Interfaces;
using OpenSSH_GUI.Extensions;
using OpenSSH_GUI.Resources;
using OpenSSH_GUI.Services;
using OpenSSH_GUI.Views;
using ReactiveUI.SourceGenerators;

namespace OpenSSH_GUI.ViewModels;

/// <summary>Shows the problems with keys and SSH files and corrects them, each after a question or in the window for it.</summary>
[UsedImplicitly]
public sealed partial class HealthCheckWindowViewModel(
    ILogger<HealthCheckWindowViewModel> logger,
    IHealthCheckService healthCheck,
    SshKeyManager keyManager,
    KeyActions keyActions,
    IMessageBoxProvider messageBoxProvider,
    IDialogHost dialogHost,
    IServiceProvider serviceProvider,
    ActivityLog activities) : ViewModelBase
{
    [Reactive] private IReadOnlyList<HealthCheckSection> _sections = [];

    /// <summary>Whether the check is done and found nothing.</summary>
    [Reactive] private bool _isHealthy;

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
            var items = (await healthCheck.CheckAsync(cancellationToken)).ToLookup(finding => finding.IsProblem, finding => new HealthCheckItem(finding));
            Sections =
            [
                ..new HealthCheckSection[]
                {
                    new(StringsAndTexts.HealthCheckWindowProblems, StringsAndTexts.HealthCheckWindowProblemsHint, [..items[true]]),
                    new(StringsAndTexts.HealthCheckWindowRecommendations, StringsAndTexts.HealthCheckWindowRecommendationsHint, [..items[false]])
                }.Where(section => section.Items.Count > 0)
            ];
            IsHealthy = Sections.Count == 0;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            logger.LogError(e, "The health check failed");
            await messageBoxProvider.ShowErrorMessageBoxAsync(e);
        }
    }

    [ReactiveCommand]
    private async Task FixAsync(HealthCheckItem item, CancellationToken cancellationToken = default)
    {
        switch (item.Finding)
        {
            case HealthFinding.AccessibleByOthers { Key: var key }:
                await keyActions.RestrictPermissionsAsync(key, cancellationToken);
                break;
            case HealthFinding.WithoutPassphrase { Key: var key }:
                await keyActions.ChangePassphraseAsync(key, 1, cancellationToken);
                break;
            case HealthFinding.ShortRsaKey { Key: var key }:
                await keyActions.ReplaceAsync(key, cancellationToken);
                break;
            case HealthFinding.UnfinishedReplacement { Key: var key }:
                await keyActions.ReplaceAsync(key, cancellationToken);
                break;
            case HealthFinding.MissingIdentityFile { Line: var line }:
                var editor = await serviceProvider.ResolveViewAsync<EditSshConfigWindow, EditSshConfigViewModel>(token: cancellationToken);
                editor.SelectLine(line);
                await dialogHost.ShowDialog(editor);
                break;
            case HealthFinding.OrphanedPublicKey { FilePath: var path }:
                await DeletePublicKeyAsync(path, cancellationToken);
                break;
            case HealthFinding.OutdatedEntries entries:
                await RemoveEntriesAsync(entries, cancellationToken);
                break;
        }

        await RefreshAsync(cancellationToken);
    }

    [ReactiveCommand]
    private async Task OpenKeyAsync(SshKeyFile key, CancellationToken cancellationToken = default)
    {
        if (key.KeyFileInfo is not { KeyFileSource: var source }) return;
        await dialogHost.ShowDialog(await serviceProvider.ResolveViewAsync<FileInfoWindow, FileInfoWindowViewModel, SshKeyFileSource>(source, token: cancellationToken));
        await RefreshAsync(cancellationToken);
    }

    private async Task DeletePublicKeyAsync(string path, CancellationToken cancellationToken)
    {
        var (title, name) = (StringsAndTexts.HealthCheckDeletePublicKey, Path.GetFileName(path));
        if (!await messageBoxProvider.ConfirmRemovalAsync(title, string.Format(StringsAndTexts.HealthCheckDeletePublicKeyQuestion, name))) return;
        if (await keyManager.DeleteOrphanedPublicKeyAsync(path, cancellationToken) is KeyManagerOperationResult.Failure { Error: var error })
        {
            activities.AddFailure(title, error.KeyErrorText);
            await messageBoxProvider.ShowKeyErrorAsync(title, error);
        }
        else
        {
            activities.AddSuccess(string.Format(StringsAndTexts.ActivityKeyDeleted, name));
        }
    }

    private async Task RemoveEntriesAsync(HealthFinding.OutdatedEntries entries, CancellationToken cancellationToken)
    {
        var title = StringsAndTexts.HealthCheckRemoveEntries;
        if (!await messageBoxProvider.ConfirmRemovalAsync(title, string.Format(StringsAndTexts.HealthCheckRemoveEntriesQuestion, Path.GetFileName(entries.FilePath)))) return;
        try
        {
            await healthCheck.RemoveOutdatedEntriesAsync(entries, cancellationToken);
            activities.AddSuccess(string.Format(StringsAndTexts.ActivityFileSaved, entries.FilePath));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            logger.LogError(e, "Error removing outdated entries");
            activities.AddFailure(title, e.Message);
            await messageBoxProvider.ShowErrorMessageBoxAsync(e);
        }
    }
}
