using JetBrains.Annotations;
using Material.Icons;
using OpenSSH_GUI.Core.Interfaces;
using OpenSSH_GUI.Core.Lib.Backup;
using OpenSSH_GUI.Core.MVVM;
using OpenSSH_GUI.Core.Services;
using OpenSSH_GUI.Resources;
using ReactiveUI;
using ReactiveUI.SourceGenerators;

namespace OpenSSH_GUI.ViewModels;

/// <summary>What a backup contains: keys and configuration files.</summary>
public union SshBackupContent(SshBackupKey, SshBackupFile);

/// <summary>One key or configuration file of a backup.</summary>
public sealed partial class RestoreBackupItem : ReactiveObject
{
    [Reactive] private bool _isSelected;

    public required string FileName { get; init; }
    public required MaterialIconKind Icon { get; init; }

    /// <summary>Why the file is not selected.</summary>
    public string? Note { get; init; }

    public required bool CanRestore { get; init; }
    public required SshBackupContent Content { get; init; }
}

/// <summary>Lets the user choose which files of a backup are restored. The window itself writes nothing.</summary>
[UsedImplicitly]
public partial class RestoreBackupWindowViewModel(ISshBackupService backupService, SshKeyManager sshKeyManager) : ViewModelBase<SshBackup>
{
    [Reactive] private IReadOnlyList<RestoreBackupItem> _items = [];

    /// <summary>The selected files after the user confirmed, otherwise empty.</summary>
    public IReadOnlyList<RestoreBackupItem> ConfirmedItems { get; private set; } = [];

    public override async ValueTask InitializeAsync(SshBackup? parameter, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(parameter);
        var listedKeys = new List<byte[]>();
        foreach (var path in sshKeyManager.SshKeys.Select(key => key.AbsoluteFilePath).OfType<string>().Where(File.Exists))
            listedKeys.Add(await File.ReadAllBytesAsync(path, cancellationToken));

        Items =
        [
            ..parameter.Keys.Select(key => CreateItem(key, listedKeys.Any(listed => listed.AsSpan().SequenceEqual(key.PrivateKey)))),
            ..parameter.Files.Select(CreateItem)
        ];
        await base.InitializeAsync(parameter, cancellationToken);
    }

    protected override Task<bool> BooleanSubmitAsync(bool inputParameter, CancellationToken cancellationToken = default)
    {
        if (inputParameter) ConfirmedItems = [..Items.Where(item => item is { CanRestore: true, IsSelected: true })];
        return Task.FromResult(true);
    }

    private static RestoreBackupItem CreateItem(SshBackupKey key, bool isListed) => new()
    {
        FileName = key.FileName,
        Icon = MaterialIconKind.KeyVariant,
        Content = key,
        CanRestore = !isListed,
        IsSelected = !isListed,
        Note = isListed ? StringsAndTexts.RestoreBackupWindowKeyExists : null
    };

    private RestoreBackupItem CreateItem(SshBackupFile file)
    {
        var canRestore = backupService.CanRestore(file);
        // An old copy can allow a login or trust a server again.
        var grantsAccess = file.FileName is "authorized_keys" or "known_hosts";
        return new RestoreBackupItem
        {
            FileName = file.FileName,
            Icon = MaterialIconKind.FileCogOutline,
            Content = file,
            CanRestore = canRestore,
            IsSelected = canRestore && !grantsAccess,
            Note = !canRestore ? StringsAndTexts.RestoreBackupWindowFileHasContent
                : grantsAccess ? StringsAndTexts.RestoreBackupWindowOldAccess
                : null
        };
    }
}
