using System.Globalization;
using Avalonia.Platform.Storage;
using Material.Icons;
using Microsoft.Extensions.Logging;
using OpenSSH_GUI.Core.Extensions;
using OpenSSH_GUI.Core.Lib.Backup;
using OpenSSH_GUI.Dialogs.Enums;
using OpenSSH_GUI.Dialogs.Models;
using OpenSSH_GUI.Resources;
using OpenSSH_GUI.Views;
using ReactiveUI.SourceGenerators;

namespace OpenSSH_GUI.ViewModels;

/// <summary>Creates and restores backups of the keys and the configuration files.</summary>
public partial class MainWindowViewModel
{
    private const string BackupExtension = ".zip";

    private static FilePickerFileType BackupFileType { get; } = new("ZIP")
    {
        Patterns = [$"*{BackupExtension}"],
        MimeTypes = ["application/zip"],
        AppleUniformTypeIdentifiers = ["public.zip-archive"]
    };

    /// <summary>Saves the backup in a file that the user chooses, and then shows its password once.</summary>
    [ReactiveCommand]
    private async Task CreateBackupAsync(CancellationToken cancellationToken = default)
    {
        var title = StringsAndTexts.MainWindowCreateBackupTitle;
        using var activity = Activities.Start(StringsAndTexts.ActivityCreatingBackup);
        try
        {
            if (GetTopLevel() is not { StorageProvider: { } storageProvider }) return;
            // The backup is complete before the user chooses a file, because that file can be an older backup.
            var password = _backupService.CreatePassword();
            if (await _backupService.CreateAsync(SshKeyManager.SshKeys.ToArray(), password, cancellationToken) is not { } backup)
            {
                await _messageBoxProvider.ShowMessageBoxAsync(
                    title, StringsAndTexts.MainWindowCreateBackupNothingToSave, MessageBoxButtons.Ok, MaterialIconKind.InformationOutline);
                return;
            }

            using var file = await storageProvider.SaveFilePickerAsync(
                new FilePickerSaveOptions
                {
                    Title = title,
                    SuggestedFileName = $"openssh-gui-backup-{DateTime.Now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}{BackupExtension}",
                    DefaultExtension = BackupExtension.TrimStart('.'),
                    FileTypeChoices = [BackupFileType],
                    ShowOverwritePrompt = true
                });
            if (file is null) return;
            await using (var stream = await file.OpenWriteAsync())
            {
                await stream.WriteAsync(backup.Content, cancellationToken);
            }

            activity.Succeed(string.Format(StringsAndTexts.ActivityFileSaved, file.TryGetLocalPath() ?? file.Name));

            var hint = StringsAndTexts.MainWindowBackupPasswordHint;
            if (backup.MissingIncludes.Count > 0)
                hint = string.Join(Environment.NewLine, [hint, string.Empty, StringsAndTexts.MainWindowBackupMissingIncludes, ..backup.MissingIncludes]);
            await OpenWindow<ExportWindow, ExportWindowViewModel, ExportContent>(
                new ExportContent(StringsAndTexts.MainWindowBackupPasswordTitle, password, hint, true), cancellationToken);
        }
        catch (Exception e)
        {
            _logger.LogError(e, "Error creating a backup");
            activity.Fail(e.Message);
            await _messageBoxProvider.ShowErrorMessageBoxAsync(e);
        }
    }

    /// <summary>Restores a backup that the user chooses.</summary>
    [ReactiveCommand]
    private async Task PickBackupToRestoreAsync(CancellationToken cancellationToken = default)
    {
        if (GetTopLevel() is not { StorageProvider: { } storageProvider }) return;
        var files = await storageProvider.OpenFilePickerAsync(
            new FilePickerOpenOptions
            {
                Title = StringsAndTexts.MainWindowRestoreBackupTitle,
                FileTypeFilter = [BackupFileType]
            });
        if (files is not [var file]) return;
        var errors = await RestoreBackupAsync(file.TryGetLocalPath() ?? file.Name, GetImportDirectory(), cancellationToken);
        await ShowErrorsAsync(StringsAndTexts.MainWindowRestoreBackupTitle, errors);
    }

    /// <summary>Asks for the password and restores what the user selects. Files with content are never replaced.</summary>
    /// <returns>The error messages.</returns>
    private async Task<IReadOnlyList<string>> RestoreBackupAsync(string path, string directory, CancellationToken cancellationToken)
    {
        var fileName = Path.GetFileName(path);
        if (!_backupService.IsBackup(path)) return [string.Format(StringsAndTexts.MainWindowRestoreBackupNotABackup, fileName)];

        var errors = new List<string>();
        try
        {
            using var backup = await OpenBackupAsync(path, cancellationToken);
            if (backup is null) return errors;
            var window = await _serviceProvider.ResolveViewAsync<RestoreBackupWindow, RestoreBackupWindowViewModel, SshBackup>(backup, token: cancellationToken);
            var viewModel = window.ViewModel!;
            await _dialogHost.ShowDialog(window);

            foreach (var item in viewModel.ConfirmedItems)
                if (item.Content is SshBackupKey key)
                {
                    if (await ImportKeyAsync(key.FileName, name => SshKeyManager.ImportKeyAsync(key, directory, name, cancellationToken)) is { } error)
                        errors.Add(error);
                }
                else if (item.Content is SshBackupFile file)
                {
                    try
                    {
                        await _backupService.RestoreAsync(file);
                        Activities.AddSuccess(string.Format(StringsAndTexts.ActivityFileSaved, file.FileName));
                    }
                    catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                    {
                        _logger.LogError(e, "Error restoring a file of a backup");
                        errors.Add(string.Format(StringsAndTexts.MainWindowImportKeyFailed, file.FileName, e.Message));
                    }
                }
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            _logger.LogError(e, "Error restoring a backup");
            errors.Add(string.Format(StringsAndTexts.MainWindowImportKeyFailed, fileName, e.Message));
        }

        return errors;
    }

    /// <returns>The backup, or <see langword="null" /> if the user cancels or enters wrong passwords.</returns>
    private async Task<SshBackup?> OpenBackupAsync(string path, CancellationToken cancellationToken)
    {
        SshBackup? backup = null;
        await _messageBoxProvider.ShowRetryMessageBoxAsync(
            async () =>
            {
                using var input = await _messageBoxProvider.ShowSecureInputAsync(
                    new SecureInputParams
                    {
                        Title = StringsAndTexts.MainWindowRestoreBackupTitle,
                        Prompt = string.Format(StringsAndTexts.MainWindowRestoreBackupPasswordPrompt, Path.GetFileName(path))
                    });
                if (input is null) return RetryResult.Cancelled;
                try
                {
                    backup = await _backupService.ReadAsync(path, input.Value, cancellationToken);
                    return RetryResult.Succeeded;
                }
                catch (InvalidDataException e)
                {
                    _logger.LogInformation(e, "The backup could not be decrypted");
                    return RetryResult.Failed;
                }
            }, StringsAndTexts.MainWindowRestoreBackupTitle, StringsAndTexts.MainWindowRestoreBackupPasswordWrong, MaterialIconKind.WarningOutline);
        return backup;
    }
}
