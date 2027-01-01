using JetBrains.Annotations;
using Material.Icons;
using Microsoft.Extensions.Logging;
using OpenSSH_GUI.Core.Enums;
using OpenSSH_GUI.Core.Extensions;
using OpenSSH_GUI.Core.Interfaces;
using OpenSSH_GUI.Core.Lib.AuthorizedKeys;
using OpenSSH_GUI.Core.Lib.Keys;
using OpenSSH_GUI.Core.Lib.Misc;
using OpenSSH_GUI.Core.MVVM;
using OpenSSH_GUI.Core.Services;
using OpenSSH_GUI.Dialogs.Enums;
using OpenSSH_GUI.Dialogs.Interfaces;
using OpenSSH_GUI.Resources;
using OpenSSH_GUI.Services;
using ReactiveUI;
using ReactiveUI.Primitives;
using ReactiveUI.Primitives.Disposables;
using ReactiveUI.SourceGenerators;

namespace OpenSSH_GUI.ViewModels;

[UsedImplicitly]
public partial class EditAuthorizedKeysViewModel : ViewModelBase
{
    private string FilePath { get; } = SshConfigFiles.Authorized_Keys.GetPathOfFile();
    private readonly ActivityLog _activities;
    private readonly ITextConfigFileService _fileService;
    private readonly ILogger<EditAuthorizedKeysViewModel> _logger;
    private readonly IMessageBoxProvider _messageBoxProvider;
    private bool _isSaved;

    /// <summary>The server of <see cref="AuthorizedKeysFileRemote" />. The changes go to the same one.</summary>
    private ServerConnection? _server;

    [Reactive(SetModifier = AccessModifier.Private)]
    private bool _addButtonEnabled;

    [Reactive] private AuthorizedKeysFile _authorizedKeysFileLocal = AuthorizedKeysFile.Parse(string.Empty);

    /// <summary>The file of the connected server, or <see langword="null" /> without a connection.</summary>
    [Reactive] private AuthorizedKeysFile? _authorizedKeysFileRemote;

    [Reactive] private SshKeyFile? _selectedKey;

    public EditAuthorizedKeysViewModel(
        ILogger<EditAuthorizedKeysViewModel> logger,
        ITextConfigFileService fileService,
        IMessageBoxProvider messageBoxProvider,
        SshKeyManager sshKeyManager,
        ServerConnectionService serverConnectionService,
        ActivityLog activities)
    {
        _activities = activities;
        _logger = logger;
        _fileService = fileService;
        _messageBoxProvider = messageBoxProvider;
        SshKeyManager = sshKeyManager;
        ServerConnectionService = serverConnectionService;
        SelectedKey = SshKeyManager.SshKeys.FirstOrDefault();

        this.WhenAnyValue(vm => vm.SelectedKey, vm => vm.AuthorizedKeysFileRemote)
            .Subscribe(_ => UpdateAddButton())
            .DisposeWith(Disposables);
    }

    public SshKeyManager SshKeyManager { get; }
    public ServerConnectionService ServerConnectionService { get; }

    /// <summary>Whether there is a key that can be added.</summary>
    public bool KeyAddPossible => SshKeyManager.SshKeys.Count > 0;

    /// <inheritdoc />
    public override Task<bool> CanCloseAsync() => _isSaved || !(AuthorizedKeysFileLocal.ChangesMade || AuthorizedKeysFileRemote is { ChangesMade: true })
        ? Task.FromResult(true)
        : _messageBoxProvider.ConfirmRemovalAsync(StringsAndTexts.MainWindowEditAuthorizedKeys, StringsAndTexts.DiscardChanges);

    protected override async Task<bool> BooleanSubmitAsync(bool inputParameter,
        CancellationToken cancellationToken = default)
    {
        if (!inputParameter) return true;
        try
        {
            if (AuthorizedKeysFileRemote is { } changed && _server!.WouldLockOut(changed) &&
                !await _messageBoxProvider.ConfirmRemovalAsync(StringsAndTexts.EditAuthorizedKeysLockOutTitle, StringsAndTexts.EditAuthorizedKeysLockOutText))
                return false;

            if (AuthorizedKeysFileLocal.ChangesMade)
            {
                var current = await _fileService.ReadAsync(FilePath, cancellationToken);
                await _fileService.WriteAsync(FilePath, AuthorizedKeysFileLocal.ApplyTo(current), current, cancellationToken);
                _activities.AddSuccess(string.Format(StringsAndTexts.ActivityFileSaved, FilePath));
            }

            if (AuthorizedKeysFileRemote is { ChangesMade: true } remote)
            {
                await _server!.WriteAuthorizedKeysChangesToServerAsync(remote, cancellationToken);
                _activities.AddSuccess(string.Format(StringsAndTexts.ActivityFileSavedOnServer, Path.GetFileName(FilePath), _server.ConnectionString));
            }

            return _isSaved = true;
        }
        catch (Exception e)
        {
            _logger.LogError(e, "Error saving authorized keys");
            _activities.AddFailure(StringsAndTexts.MainWindowEditAuthorizedKeys, e.Message);
            await _messageBoxProvider.ShowErrorMessageBoxAsync(e);
            return false;
        }
    }

    public override async ValueTask InitializeAsync(CancellationToken cancellationToken = default)
    {
        AuthorizedKeysFileLocal = AuthorizedKeysFile.Parse(await _fileService.ReadAsync(FilePath, cancellationToken));
        if (ServerConnectionService.IsConnected)
        {
            _server = ServerConnectionService.ServerConnection!;
            AuthorizedKeysFileRemote = await _server.GetAuthorizedKeysFromServerAsync(cancellationToken);
        }

        await base.InitializeAsync(cancellationToken);
    }

    [ReactiveCommand]
    private void AddKey(SshKeyFile key)
    {
        AuthorizedKeysFileRemote?.Add(key.AuthorizedKey);
        UpdateAddButton();
    }

    private void UpdateAddButton()
    {
        // The first key is preselected, also when it is locked.
        AddButtonEnabled = SelectedKey is { PrivateKeyFile: not null } key
                           && AuthorizedKeysFileRemote is { } remote
                           && remote.CanAdd(key.AuthorizedKey);
    }
}
