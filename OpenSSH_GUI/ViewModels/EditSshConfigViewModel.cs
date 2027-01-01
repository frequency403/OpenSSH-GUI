using AvaloniaEdit.Document;
using JetBrains.Annotations;
using Microsoft.Extensions.Logging;
using OpenSSH_GUI.Core.Enums;
using OpenSSH_GUI.Core.Extensions;
using OpenSSH_GUI.Core.Interfaces;
using OpenSSH_GUI.Core.Lib.Git;
using OpenSSH_GUI.Core.MVVM;
using OpenSSH_GUI.Core.Services;
using OpenSSH_GUI.Dialogs.Interfaces;
using OpenSSH_GUI.Resources;
using OpenSSH_GUI.Services;
using OpenSSH_GUI.SshConfig.Editing;
using OpenSSH_GUI.SshConfig.Exceptions;
using ReactiveUI.SourceGenerators;
using SshNet.Keygen;

namespace OpenSSH_GUI.ViewModels;

/// <summary>Edits the ssh_config file of the current user as text.</summary>
[UsedImplicitly]
public sealed partial class EditSshConfigViewModel(
    ILogger<EditSshConfigViewModel> logger,
    ITextConfigFileService fileService,
    SshKeyManager sshKeyManager,
    IMessageBoxProvider messageBoxProvider,
    ActivityLog activities) : ViewModelBase
{
    /// <summary>The text in the editor, with its undo history.</summary>
    [Reactive] private TextDocument _document = new();

    [Reactive] private string _errorText = string.Empty;

    /// <summary>The private keys that OpenSSH can use, with an empty entry for no key.</summary>
    [Reactive] private IReadOnlyList<string> _identityFiles = [string.Empty];

    [Reactive] private string _newHostAlias = string.Empty;
    [Reactive] private string _newHostIdentityFile = string.Empty;
    [Reactive] private string _newHostName = string.Empty;
    [Reactive] private decimal? _newHostPort;
    [Reactive] private string _newHostUser = string.Empty;
    private string _originalText = string.Empty;
    private bool _isSaved;

    /// <summary>The file that is edited.</summary>
    public string FilePath { get; } = SshConfigFiles.Config.GetPathOfFile();

    /// <inheritdoc />
    public override async ValueTask InitializeAsync(CancellationToken cancellationToken = default)
    {
        _originalText = await fileService.ReadAsync(FilePath, cancellationToken);
        Document = new TextDocument(_originalText);
        IdentityFiles =
        [
            string.Empty,
            ..sshKeyManager.SshKeys
                .Where(key => key.Format is SshKeyFormat.OpenSSH && !string.IsNullOrWhiteSpace(key.AbsoluteFilePath))
                .Select(key => ToConfigPath(key.AbsoluteFilePath!))
                .Distinct()
        ];
        await base.InitializeAsync(cancellationToken);
    }

    private bool HasChanges => WithNewLinesOfFile(Document.Text) != WithNewLinesOfFile(_originalText);

    /// <inheritdoc />
    public override Task<bool> CanCloseAsync() => _isSaved || !HasChanges
        ? Task.FromResult(true)
        : messageBoxProvider.ConfirmRemovalAsync(StringsAndTexts.EditSshConfigWindowTitle, StringsAndTexts.DiscardChanges);

    private string WithNewLinesOfFile(string text) => text.ReplaceLineEndings(SshConfigTextEditor.DetectNewLine(_originalText));

    /// <inheritdoc />
    protected override async Task<bool> BooleanSubmitAsync(bool inputParameter, CancellationToken cancellationToken = default)
    {
        if (!inputParameter) return true;
        try
        {
            if (!HasChanges) return true;
            var text = WithNewLinesOfFile(Document.Text);
            SshConfigTextEditor.Validate(text, Path.GetDirectoryName(FilePath));
            await fileService.WriteAsync(FilePath, text, _originalText, cancellationToken);
            activities.AddSuccess(string.Format(StringsAndTexts.ActivityFileSaved, FilePath));
            return _isSaved = true;
        }
        catch (Exception e)
        {
            logger.LogError(e, "Error saving SSH config");
            ErrorText = e is SshConfigParseException
                ? string.Format(StringsAndTexts.EditSshConfigWindowSyntaxError, e.Message)
                : e.Message;
            return false;
        }
    }

    /// <summary>
    ///     Adds a block for a Git host to the text. If its name is already in use, for example by the key of another account,
    ///     the block gets an alias of its own. A block that already exists is not added again.
    /// </summary>
    public void AddGitHost(GitHostKey target)
    {
        var (host, key) = target;
        var keyName = string.Join('-', (key.FileName ?? string.Empty).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        SshHostEntry[] entries =
        [
            ..new[] { host.HostName, $"{host.HostName}-{keyName}" }.Select(alias =>
                new SshHostEntry(alias, host.HostName, host.User, host.Port is GitHost.DefaultPort ? null : host.Port, ToConfigPath(key.AbsoluteFilePath!), true))
        ];
        try
        {
            if (entries.Any(entry => SshConfigTextEditor.ContainsBlock(Document.Text, entry))) return;
            if (entries.FirstOrDefault(entry => !SshConfigTextEditor.ContainsHost(Document.Text, entry.Alias)) is { } free)
                Document.Text = SshConfigTextEditor.AddHost(Document.Text, free);
            else
                ErrorText = string.Format(StringsAndTexts.EditSshConfigWindowHostExists, entries[^1].Alias);
        }
        catch (ArgumentException e)
        {
            logger.LogWarning(e, "Invalid host entry");
            ErrorText = StringsAndTexts.EditSshConfigWindowInvalidHost;
        }
    }

    [ReactiveCommand]
    private void AddHost()
    {
        ErrorText = string.Empty;
        var alias = NewHostAlias.Trim();
        if (SshConfigTextEditor.ContainsHost(Document.Text, alias))
        {
            ErrorText = string.Format(StringsAndTexts.EditSshConfigWindowHostExists, alias);
            return;
        }

        try
        {
            Document.Text = SshConfigTextEditor.AddHost(
                Document.Text, new SshHostEntry(alias, NewHostName.Trim(), NewHostUser.Trim(), (int?)NewHostPort, NewHostIdentityFile));
        }
        catch (ArgumentException e)
        {
            logger.LogWarning(e, "Invalid host entry");
            ErrorText = StringsAndTexts.EditSshConfigWindowInvalidHost;
            return;
        }

        NewHostAlias = NewHostName = NewHostUser = NewHostIdentityFile = string.Empty;
        NewHostPort = null;
    }

    private static string ToConfigPath(string path)
    {
        var relative = Path.GetRelativePath(SshConfigFilesExtension.GetBaseSshPath(), path);
        var isInSshDirectory = !Path.IsPathRooted(relative) && !relative.StartsWith("..", StringComparison.Ordinal);
        var result = isInSshDirectory ? $"~/.ssh/{relative}" : path;
        return OperatingSystem.IsWindows() ? result.Replace('\\', '/') : result;
    }
}
