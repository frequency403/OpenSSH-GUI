using Material.Icons;
using OpenSSH_GUI.Core.Enums;
using OpenSSH_GUI.Core.Extensions;
using OpenSSH_GUI.Core.Lib.Health;
using OpenSSH_GUI.Core.Lib.Keys;
using OpenSSH_GUI.Resources;

namespace OpenSSH_GUI.ViewModels;

/// <summary>A heading with its findings.</summary>
public sealed record HealthCheckSection(string Title, string Hint, IReadOnlyList<HealthCheckItem> Items);

/// <summary>A finding as the window of the health check shows it.</summary>
public sealed class HealthCheckItem
{
    public HealthCheckItem(HealthFinding finding)
    {
        Finding = finding;
        (Icon, FilePath, Text) = finding switch
        {
            HealthFinding.AccessibleByOthers { Key: var key } => (MaterialIconKind.ShieldAlertOutline, key.AbsoluteFilePath!, StringsAndTexts.HealthCheckAccessibleByOthers),
            HealthFinding.OutdatedKey { FilePath: var path } => (MaterialIconKind.KeyAlert, path, StringsAndTexts.HealthCheckOutdatedKey),
            HealthFinding.UnreadableKey { FilePath: var path } => (MaterialIconKind.FileAlertOutline, path, StringsAndTexts.HealthCheckUnreadableKey),
            HealthFinding.MissingIdentityFile missing => (MaterialIconKind.LinkVariantOff, missing.ConfigFile,
                string.Format(StringsAndTexts.HealthCheckMissingIdentityFile, missing.IdentityFile, missing.Line)),
            HealthFinding.WithoutPassphrase { Key: var key } => (MaterialIconKind.EncryptionOffOutline, key.AbsoluteFilePath!, StringsAndTexts.MainWindowKeyWithoutPassphrase),
            HealthFinding.ShortRsaKey { Key: var key } => (MaterialIconKind.AlertOutline, key.AbsoluteFilePath!, string.Format(StringsAndTexts.MainWindowShortRsaKey, key.KeyLength)),
            HealthFinding.UnfinishedReplacement { Key: var key, Servers: var servers } => (MaterialIconKind.KeyChange, key.AbsoluteFilePath!,
                string.Format(StringsAndTexts.HealthCheckUnfinishedReplacement, string.Join(", ", servers))),
            HealthFinding.OrphanedPublicKey { FilePath: var path } => (MaterialIconKind.FileQuestionOutline, path, StringsAndTexts.HealthCheckOrphanedPublicKey),
            HealthFinding.OutdatedEntries { FilePath: var path, Count: var count } => (MaterialIconKind.PlaylistRemove, path, string.Format(StringsAndTexts.HealthCheckOutdatedEntries, count))
        };
        (FixIcon, FixText) = finding switch
        {
            HealthFinding.AccessibleByOthers => (MaterialIconKind.ShieldCheckOutline, StringsAndTexts.MainWindowRestrictPermissionsTitle),
            HealthFinding.MissingIdentityFile => (MaterialIconKind.FileDocumentEditOutline, StringsAndTexts.HealthCheckMissingIdentityFileFix),
            HealthFinding.WithoutPassphrase => (MaterialIconKind.LockPlusOutline, StringsAndTexts.HealthCheckSetPassphrase),
            HealthFinding.ShortRsaKey => (MaterialIconKind.KeyChange, StringsAndTexts.ReplaceKey),
            HealthFinding.UnfinishedReplacement => (MaterialIconKind.KeyChange, StringsAndTexts.HealthCheckContinueReplacement),
            HealthFinding.OrphanedPublicKey => (MaterialIconKind.TrashCanOutline, StringsAndTexts.HealthCheckDeletePublicKey),
            HealthFinding.OutdatedEntries => (MaterialIconKind.DeleteSweepOutline, StringsAndTexts.HealthCheckRemoveEntries),
            _ => (default, null) // Only a new key helps.
        };
        NotFixableReason = finding switch
        {
            HealthFinding.MissingIdentityFile { ConfigFile: var file } when file != SshConfigFiles.Config.GetPathOfFile() => StringsAndTexts.HealthCheckIncludedFile,
            HealthFinding.WithoutPassphrase { Key: { FileChangesAllowed: false } key } => string.Format(StringsAndTexts.HealthCheckReadOnlyKey, key.AbsoluteFilePath),
            HealthFinding.ShortRsaKey { Key.NeedsPassword: true } or HealthFinding.UnfinishedReplacement { Key.NeedsPassword: true } => StringsAndTexts.KeyReplacementUnlockFirst,
            _ => null
        };
        Key = finding switch
        {
            HealthFinding.AccessibleByOthers { Key: var key } => key,
            HealthFinding.WithoutPassphrase { Key: var key } => key,
            HealthFinding.ShortRsaKey { Key: var key } => key,
            HealthFinding.UnfinishedReplacement { Key: var key } => key,
            _ => null
        };
    }

    public HealthFinding Finding { get; }
    public MaterialIconKind Icon { get; }
    public string FilePath { get; }
    public string FileName => Path.GetFileName(FilePath);

    /// <summary>What is wrong.</summary>
    public string Text { get; }

    public MaterialIconKind FixIcon { get; }

    /// <summary>What the button does, or <see langword="null" /> if the application cannot correct the finding.</summary>
    public string? FixText { get; }

    /// <summary>Whether the correction deletes something.</summary>
    public bool IsRemoval => Finding is HealthFinding.OrphanedPublicKey or HealthFinding.OutdatedEntries;

    /// <summary>Why the button is disabled.</summary>
    public string? NotFixableReason { get; }

    public bool CanFix => NotFixableReason is null;

    /// <summary>The key whose details can be opened.</summary>
    public SshKeyFile? Key { get; }

    /// <summary>Screen readers read it for the entry of the list.</summary>
    public override string ToString() => $"{FileName}: {Text}";
}
