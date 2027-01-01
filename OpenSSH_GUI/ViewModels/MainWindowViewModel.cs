using System.Collections.Specialized;
using System.Reflection;
using System.Security.Authentication;
using System.Text;
using Avalonia.Collections;
using Avalonia.Input.Platform;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using JetBrains.Annotations;
using Material.Icons;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using OpenSSH_GUI.Core.Configuration;
using OpenSSH_GUI.Core.Enums;
using OpenSSH_GUI.Core.Extensions;
using OpenSSH_GUI.Core.Interfaces;
using OpenSSH_GUI.Core.Interfaces.Hosts;
using OpenSSH_GUI.Core.Lib.Keys;
using OpenSSH_GUI.Core.Lib.Misc;
using OpenSSH_GUI.Core.MVVM;
using OpenSSH_GUI.Core.Resources.Wrapper;
using OpenSSH_GUI.Core.Services;
using OpenSSH_GUI.Dialogs.Enums;
using OpenSSH_GUI.Dialogs.Extensions;
using OpenSSH_GUI.Dialogs.Interfaces;
using OpenSSH_GUI.Dialogs.Models;
using OpenSSH_GUI.Extensions;
using OpenSSH_GUI.Resources;
using OpenSSH_GUI.Services;
using OpenSSH_GUI.Views;
using ReactiveUI;
using ReactiveUI.Primitives;
using ReactiveUI.Primitives.Disposables;
using ReactiveUI.Primitives.Signals;
using ReactiveUI.SourceGenerators;
using Renci.SshNet;
using SshNet.Keygen.Extensions;

namespace OpenSSH_GUI.ViewModels;

[UsedImplicitly]
public partial class MainWindowViewModel : ViewModelBase
{
    private static readonly string ProjectUrl = Assembly.GetExecutingAssembly().GetMetadata("ProjectUrl");
    private static readonly string SourceUrl = Assembly.GetExecutingAssembly().GetMetadata("SourceUrl");

    private static readonly TimeSpan CopiedDuration = TimeSpan.FromSeconds(2);

    private readonly IMutableConfiguration<ApplicationConfiguration> _applicationConfiguration;
    private readonly ISshBackupService _backupService;
    private readonly IDialogHost _dialogHost;
    private readonly IGitConfigService _gitConfigService;
    private readonly ISshdConfigService _sshdConfigService;
    private readonly ILogger<MainWindowViewModel> _logger;
    private readonly IMessageBoxProvider _messageBoxProvider;
    private readonly IFileOwnershipService _ownershipService;
    private readonly IServiceProvider _serviceProvider;

    [ObservableAsProperty]
    public partial bool IsProvidePasswordExecuting { get; }

    [ObservableAsProperty]
    public partial string ItemsCountTooltip { get; }

    [Reactive] private SshKeyFile? _selectedKey;

    /// <summary>The key whose public key was copied a moment ago.</summary>
    [Reactive(SetModifier = AccessModifier.Private)]
    private SshKeyFile? _copiedKey;

    [Reactive] private string? _searchText;

    /// <summary>Whether there are keys, but the search hides all of them.</summary>
    [Reactive(SetModifier = AccessModifier.Private)]
    private bool _hasNoMatches;

    [Reactive(SetModifier = AccessModifier.Private)]
    private string _version;

    [ObservableAsProperty]
    public partial string WindowTitle { get; }

    public MainWindowViewModel(
        ILogger<MainWindowViewModel> logger,
        SshKeyManager sshKeyManager,
        ServerConnectionService serverConnectionService,
        IServiceProvider serviceProvider,
        IConfiguration configuration,
        IMessageBoxProvider messageBoxProvider,
        IDialogHost dialogHost,
        IMutableConfiguration<ApplicationConfiguration> applicationConfiguration,
        IGitConfigService gitConfigService,
        ISshBackupService backupService,
        IFileOwnershipService ownershipService,
        ISshdConfigService sshdConfigService,
        ActivityLog activities)
    {
        SshKeyManager = sshKeyManager;
        ServerConnectionService = serverConnectionService;
        Activities = activities;
        _logger = logger;
        _serviceProvider = serviceProvider;
        _messageBoxProvider = messageBoxProvider;
        _dialogHost = dialogHost;
        _applicationConfiguration = applicationConfiguration;
        _gitConfigService = gitConfigService;
        _backupService = backupService;
        _ownershipService = ownershipService;
        _sshdConfigService = sshdConfigService;
        Version = configuration[Program.VersionEnvVar] ?? "VERSION ERROR";

        Keys = new DataGridCollectionView(SshKeyManager.SshKeys) { Filter = key => MatchesSearch((SshKeyFile)key) };

        _windowTitleHelper = this.WhenAnyValue(vm => vm.Version)
            .Select(v => string.Join(" v", Program.AppName, v))
            .ToProperty(this, vm => vm.WindowTitle, string.Empty)
            .DisposeWith(Disposables);

        var sshKeysCountChanged = Signal.FromEventPattern<NotifyCollectionChangedEventHandler, NotifyCollectionChangedEventArgs>(
                h => ((INotifyCollectionChanged)SshKeyManager.SshKeys).CollectionChanged += h,
                h => ((INotifyCollectionChanged)SshKeyManager.SshKeys).CollectionChanged -= h)
            .Select(_ => SshKeyManager.SshKeys.Count)
            .StartWith(SshKeyManager.SshKeys.Count)
            .ObserveOnUiThread();

        this.WhenAnyValue(vm => vm.SearchText).Subscribe(_ =>
        {
            Keys.Refresh();
            UpdateHasNoMatches();
        }).DisposeWith(Disposables);
        sshKeysCountChanged.Subscribe(_ => UpdateHasNoMatches()).DisposeWith(Disposables);

        _itemsCountTooltipHelper = sshKeysCountChanged
            .Select(count => string.Format(StringsAndTexts.MainWindowFoundKeyPairsCountLabel, count))
            .ToProperty(this, vm => vm.ItemsCountTooltip, string.Empty)
            .DisposeWith(Disposables);
        _isProvidePasswordExecutingHelper = ProvidePasswordCommand.IsExecuting
            .ToProperty(this, vm => vm.IsProvidePasswordExecuting)
            .DisposeWith(Disposables);

        string? server = null;
        this.WhenAnyValue(vm => vm.ServerConnectionService.IsConnected).ObserveOnUiThread().Subscribe(isConnected =>
        {
            // A lost connection stays as an object, but it no longer has a name.
            if (isConnected) server = ServerConnectionService.ServerConnection?.ConnectionString;
            else if (ServerConnectionService.ServerConnection is not null)
                Activities.AddFailure(string.Format(StringsAndTexts.ActivityConnectionLost, server));
        }).DisposeWith(Disposables);
    }

    public ServerConnectionService ServerConnectionService { get; }
    public SshKeyManager SshKeyManager { get; }
    public ActivityLog Activities { get; }

    /// <summary>The keys that match the search.</summary>
    public DataGridCollectionView Keys { get; }

    /// <summary>Whether the server configuration can be edited without a connection to a server.</summary>
    public bool CanEditLocalSshdConfig => _sshdConfigService.IsLocalAvailable;

    private void UpdateHasNoMatches() => HasNoMatches = Keys.IsEmpty && SshKeyManager.SshKeys.Count > 0;

    private bool MatchesSearch(SshKeyFile key) =>
        SearchText?.Trim() is not { Length: > 0 } text
        || new[] { key.FileName, key.Comment, key.Fingerprint, key.KeyType.ToString() }.Any(value => value?.Contains(text, StringComparison.OrdinalIgnoreCase) is true);

    [ReactiveCommand]
    private Task OpenApplicationSettingsWindowAsync(CancellationToken cancellationToken = default) =>
        OpenWindow<ApplicationSettingsWindow, ApplicationSettingsViewModel>(cancellationToken);

    [ReactiveCommand]
    private Task OpenFileInfoWindowAsync(SshKeyFileSource source, CancellationToken cancellationToken = default) =>
        OpenWindow<FileInfoWindow, FileInfoWindowViewModel, SshKeyFileSource>(
            source,
            cancellationToken);

    [ReactiveCommand]
    private Task OpenCreateKeyWindowAsync(CancellationToken cancellationToken = default) => OpenWindow<AddKeyWindow, AddKeyWindowViewModel>(cancellationToken);

    [ReactiveCommand]
    private async Task PickKeysToImportAsync(CancellationToken cancellationToken = default)
    {
        if (GetTopLevel() is not { StorageProvider: { } storageProvider }) return;
        // No filter, because OpenSSH keys have no extension.
        var files = await storageProvider.OpenFilePickerAsync(
            new FilePickerOpenOptions
            {
                Title = StringsAndTexts.MainWindowImportKeyTitle,
                AllowMultiple = true,
                SuggestedStartLocation = await storageProvider.TryGetWellKnownFolderAsync(WellKnownFolder.Downloads)
            });
        await ImportKeysAsync(files, cancellationToken);
    }

    /// <summary>
    ///     Copies the private keys, also those of a backup, into the first lookup path that exists. The original files stay as
    ///     they are.
    /// </summary>
    [ReactiveCommand]
    private async Task ImportKeysAsync(IReadOnlyList<IStorageItem> items, CancellationToken cancellationToken = default)
    {
        var directory = GetImportDirectory();
        var names = items.Select(item => item.TryGetLocalPath() ?? item.Name).ToArray();
        var errors = new List<string>();
        // A public key is copied together with its private key.
        foreach (var path in names.Where(name => !names.Any(other => other != name && Path.WithOpenSshPublicKeyExtension(other) == name)))
            if (path.EndsWith(BackupExtension, StringComparison.OrdinalIgnoreCase))
                errors.AddRange(await RestoreBackupAsync(path, directory, cancellationToken));
            else if (await ImportKeyAsync(Path.GetFileName(path), name => SshKeyManager.ImportKeyAsync(path, directory, name, cancellationToken)) is { } error)
                errors.Add(error);

        await ShowErrorsAsync(StringsAndTexts.MainWindowImportKeyTitle, errors);
    }

    private async Task ShowErrorsAsync(string title, IReadOnlyList<string> errors)
    {
        if (errors.Count == 0) return;
        foreach (var error in errors) Activities.AddFailure(error);
        await _messageBoxProvider.ShowMessageBoxAsync(title, string.Join(Environment.NewLine, errors));
    }

    /// <returns>The first lookup path that exists.</returns>
    private string GetImportDirectory() =>
        _applicationConfiguration.Current.LookupPaths.FirstOrDefault(Directory.Exists) ?? SshConfigFilesExtension.GetBaseSshPath();

    /// <summary>Imports one key and asks for another name as long as the name is not available.</summary>
    /// <returns>The error message, or <see langword="null" /> after a success or a cancellation.</returns>
    private async Task<string?> ImportKeyAsync(string fileName, Func<string?, ValueTask<KeyManagerOperationResult>> importAsync)
    {
        var result = await importAsync(null);
        for (var name = fileName; result is KeyManagerOperationResult.Conflict; result = await importAsync(name))
        {
            var input = await _messageBoxProvider.ShowValidatedInputAsync(
                new ValidatedInputParams
                {
                    Title = StringsAndTexts.MainWindowImportKeyTitle,
                    Buttons = MessageBoxButtons.OkCancel,
                    Icon = MaterialIconKind.FileEditOutline,
                    InitialValue = Path.WithoutKeyExtension(name),
                    Prompt = string.Format(StringsAndTexts.MainWindowImportKeyNameNotAvailable, name),
                    Watermark = StringsAndTexts.FileInfoWindowEnterNewFilename,
                    Validator = FileInfoWindowViewModel.ValidateFileName
                });
            if (input is not { IsConfirmed: true, Value: { Length: > 0 } newName }) return null;
            name = newName;
        }

        switch (result)
        {
            case KeyManagerOperationResult.KeyAdded added:
                SearchText = null;
                SelectedKey = added.Key;
                Activities.AddSuccess(string.Format(StringsAndTexts.ActivityKeyImported, added.Key.FileName));
                return null;
            case KeyManagerOperationResult.Failure { Error: KeyOperationException { Error: KeyOperationError.NotAPrivateKey } }:
                return string.Format(StringsAndTexts.MainWindowImportKeyNotAPrivateKey, fileName);
            case KeyManagerOperationResult.Failure failure:
                return string.Format(StringsAndTexts.MainWindowImportKeyFailed, fileName, failure.Error.KeyErrorText);
            default:
                return null;
        }
    }

    [ReactiveCommand]
    private Task OpenEditAuthorizedKeysWindowAsync(CancellationToken cancellationToken = default) =>
        OpenWindow<EditAuthorizedKeysWindow, EditAuthorizedKeysViewModel>(cancellationToken);

    [ReactiveCommand]
    private Task OpenEditKnownHostsWindowAsync(CancellationToken cancellationToken = default) => OpenWindow<EditKnownHostsWindow, EditKnownHostsWindowViewModel>(cancellationToken);

    [ReactiveCommand]
    private Task OpenEditSshConfigWindowAsync(CancellationToken cancellationToken = default) => OpenWindow<EditSshConfigWindow, EditSshConfigViewModel>(cancellationToken);

    [ReactiveCommand]
    private Task OpenEditSshdConfigWindowAsync(CancellationToken cancellationToken = default) => OpenWindow<EditSshdConfigWindow, EditSshdConfigViewModel>(cancellationToken);

    [ReactiveCommand]
    private Task OpenSshAgentWindowAsync(CancellationToken cancellationToken = default) => OpenWindow<SshAgentWindow, SshAgentWindowViewModel>(cancellationToken);

    [ReactiveCommand]
    private Task OpenKeyMapWindowAsync(CancellationToken cancellationToken = default) => OpenWindow<KeyMapWindow, KeyMapViewModel>(cancellationToken);

    [ReactiveCommand]
    private Task OpenConnectToServerWindowAsync(CancellationToken cancellationToken = default) => OpenWindow<ConnectToServerWindow, ConnectToServerViewModel>(cancellationToken);

    [ReactiveCommand]
    private void ResetKey(SshKeyFile keyFile)
    {
        try
        {
            keyFile.Reset();
            Activities.AddSuccess(string.Format(StringsAndTexts.ActivityKeyLocked, keyFile.FileName));
        }
        catch (Exception e)
        {
            _logger.LogError(e, "Unhandled error during key reset");
        }
    }

    [ReactiveCommand]
    private async Task ReloadKeysAsync(CancellationToken cancellationToken = default)
    {
        if (await LoadKeysAsync(cancellationToken) is KeyManagerOperationResult.Failure failure)
            await _messageBoxProvider.ShowKeyErrorAsync(StringsAndTexts.Error, failure.Error);
        else
            _logger.LogInformation("Keys reloaded");
    }

    /// <summary>Searches the keys on the disk, also at the start of the application.</summary>
    public async Task<KeyManagerOperationResult> LoadKeysAsync(CancellationToken cancellationToken = default)
    {
        using var activity = Activities.Start(StringsAndTexts.ActivityLoadingKeys);
        var result = await SshKeyManager.RerunSearchAsync(cancellationToken);
        if (result is KeyManagerOperationResult.Failure failure) activity.Fail(failure.Error.KeyErrorText);
        else activity.Succeed(string.Format(StringsAndTexts.ActivityKeysLoaded, SshKeyManager.SshKeys.Count));
        return result;
    }

    [ReactiveCommand]
    private async Task ShowPrivateKeyExportWindow(SshKeyFile key, CancellationToken token = default)
    {
        if (key is not { PrivateKeyFile: { } keyFile })
        {
            _logger.LogError("The key is not unlocked");
            return;
        }

        var encryption = key.Password.ToSshKeyEncryption();
        var content = await Task.Run(() => keyFile.ToOpenSshFormat(encryption), token);
        await ShowExportWindow(key, content, true, token);
    }

    [ReactiveCommand]
    private Task ShowPublicKeyExportWindow(SshKeyFile key, CancellationToken token = default) =>
        ShowExportWindow(key, key.PublicKey, false, token);

    [ReactiveCommand]
    private async Task CopyPublicKeyAsync(SshKeyFile key, CancellationToken cancellationToken = default)
    {
        if (key.PublicKey is not { Length: > 0 } publicKey)
        {
            await _messageBoxProvider.ShowMessageBoxAsync(StringsAndTexts.Error, StringsAndTexts.MainWindowViewModelExportKeyErrorMessage);
            return;
        }

        if (GetTopLevel() is not { Clipboard: { } clipboard }) return;
        await clipboard.SetTextAsync(publicKey);
        await clipboard.FlushAsync();
        Activities.AddSuccess(string.Format(StringsAndTexts.ActivityPublicKeyCopied, key.FileName));
        CopiedKey = key;
        DispatcherTimer.RunOnce(() =>
        {
            if (ReferenceEquals(CopiedKey, key)) CopiedKey = null;
        }, CopiedDuration);
    }

    /// <summary>Saves the public key in a file that the user chooses. Keys in the PuTTY format have no such file.</summary>
    [ReactiveCommand]
    private async Task SavePublicKeyAsync(SshKeyFile key, CancellationToken cancellationToken = default)
    {
        try
        {
            if (GetTopLevel() is not { StorageProvider: { } storageProvider }) return;
            var publicKey = $"{key.PublicKey.TrimEnd()}\n";
            var name = Path.WithOpenSshPublicKeyExtension(key.FileName!);
            using var file = await storageProvider.SaveFilePickerAsync(
                new FilePickerSaveOptions
                {
                    Title = StringsAndTexts.MainWindowPublicKeyExportToFile,
                    SuggestedFileName = name,
                    DefaultExtension = Path.GetExtension(name).TrimStart('.'),
                    ShowOverwritePrompt = true
                });
            if (file is null) return;
            await using (var stream = await file.OpenWriteAsync())
            {
                await stream.WriteAsync(Encoding.UTF8.GetBytes(publicKey), cancellationToken);
            }

            Activities.AddSuccess(string.Format(StringsAndTexts.ActivityPublicKeyExported, key.FileName, file.TryGetLocalPath() ?? file.Name));
        }
        catch (Exception e)
        {
            _logger.LogError(e, "Error saving the public key");
            Activities.AddFailure(StringsAndTexts.MainWindowPublicKeyExportToFile, e.Message);
            await _messageBoxProvider.ShowErrorMessageBoxAsync(e);
        }
    }

    /// <summary>Adds the public key to the server that is connected, after a confirmation.</summary>
    [ReactiveCommand]
    private async Task UploadPublicKeyAsync(SshKeyFile key, CancellationToken cancellationToken = default)
    {
        var title = StringsAndTexts.MainWindowUploadKeyTitle;
        var server = ServerConnectionService.ServerConnection?.ConnectionString;
        if (!await _messageBoxProvider.ConfirmAsync(title, string.Format(StringsAndTexts.MainWindowUploadKeyQuestion, key.FileName, server))) return;
        using var activity = Activities.Start(string.Format(StringsAndTexts.ActivityUploadingKey, key.FileName, server));
        try
        {
            var result = await ServerConnectionService.InstallPublicKeyAsync(key, cancellationToken);
            var text = DescribeUpload(result);
            if (result.LoginWorks) activity.Succeed(string.Format(StringsAndTexts.ActivityPublicKeyExported, key.FileName, server));
            else activity.Fail(text);
            await _messageBoxProvider.ShowMessageBoxAsync(
                title, text, MessageBoxButtons.Ok,
                result.LoginWorks ? MaterialIconKind.InformationOutline : MaterialIconKind.WarningOutline);
        }
        catch (Exception e)
        {
            _logger.LogError(e, "Error uploading the public key");
            activity.Fail(e.Message);
            await _messageBoxProvider.ShowErrorMessageBoxAsync(e);
        }
    }

    /// <summary>
    ///     Removes the access of other accounts to the key file, after a confirmation. If the file belongs to another
    ///     account, a second question precedes the prompt of the operating system for elevated rights.
    /// </summary>
    [ReactiveCommand]
    private async Task RestrictPermissionsAsync(SshKeyFile key, CancellationToken cancellationToken = default)
    {
        if (!await ConfirmAsync(StringsAndTexts.MainWindowRestrictPermissionsQuestion)) return;
        var result = await SshKeyManager.RestrictPermissionsAsync(key, token: cancellationToken);
        if (result is KeyManagerOperationResult.Failure { Error: UnauthorizedAccessException })
        {
            if (!_ownershipService.IsAvailable)
            {
                await _messageBoxProvider.ShowMessageBoxAsync(StringsAndTexts.MainWindowRestrictPermissionsTitle,
                    string.Format(StringsAndTexts.MainWindowRestrictPermissionsFlatpak, key.FileName));
                return;
            }

            if (!await ConfirmAsync(StringsAndTexts.MainWindowRestrictPermissionsElevationQuestion)) return;
            result = await SshKeyManager.RestrictPermissionsAsync(key, true, cancellationToken);
        }

        if (result is KeyManagerOperationResult.Failure { Error: var error })
        {
            var text = error is AuthenticationException ? StringsAndTexts.MainWindowRestrictPermissionsNotGranted : error.KeyErrorText;
            Activities.AddFailure(StringsAndTexts.MainWindowRestrictPermissionsTitle, text);
            await _messageBoxProvider.ShowMessageBoxAsync(StringsAndTexts.MainWindowRestrictPermissionsTitle, text);
        }
        else
        {
            Activities.AddSuccess(string.Format(StringsAndTexts.ActivityPermissionsRestricted, key.FileName));
        }

        Task<bool> ConfirmAsync(string question) => _messageBoxProvider.ConfirmAsync(
            StringsAndTexts.MainWindowRestrictPermissionsTitle, string.Format(question, key.FileName));
    }

    private static string DescribeUpload(KeyInstallation result) => string.Join(
        " ",
        result.Added ? StringsAndTexts.MainWindowUploadKeyAdded : StringsAndTexts.MainWindowUploadKeyAlreadyAdded,
        result switch
        {
            { LoginWorks: true } => StringsAndTexts.MainWindowUploadKeyLoginSucceeded,
            { ServerOs: PlatformID.Win32NT } => StringsAndTexts.MainWindowUploadKeyLoginFailedWindows,
            _ => StringsAndTexts.MainWindowUploadKeyLoginFailed
        });

    private async Task ShowExportWindow(SshKeyFile key, string content, bool isConfidential, CancellationToken token)
    {
        var windowTitle = string.Format(
            StringsAndTexts.MainWindowViewModelDynamicExportWindowTitle,
            key.KeyType, key.FileName);
        if (string.IsNullOrWhiteSpace(content))
        {
            await _messageBoxProvider.ShowMessageBoxAsync(
                StringsAndTexts.Error,
                StringsAndTexts.MainWindowViewModelExportKeyErrorMessage);
            return;
        }

        var view = await _serviceProvider
            .ResolveViewAsync<ExportWindow, ExportWindowViewModel, ExportContent>(new ExportContent(windowTitle, content, IsConfidential: isConfidential), token: token);
        await _dialogHost.ShowDialog(view);
    }

    [ReactiveCommand]
    private async Task OpenBrowserAsync(int commandTypeParameter, CancellationToken cancellationToken = default)
    {
        var url = commandTypeParameter switch
        {
            1 => $"{SourceUrl}/discussions",
            2 => $"{SourceUrl}#authors",
            3 => SourceUrl,
            _ => ProjectUrl
        };

        if(GetTopLevel() is { Launcher: { } launcher})
            await launcher.LaunchUriAsync(new Uri(url));
    }

    [ReactiveCommand]
    private async Task DisconnectFromServerAsync(CancellationToken cancellationToken)
    {
        var messageBoxText = StringsAndTexts.MainWindowDisconnectBoxTextSuccess;
        var messageBoxIcon = MaterialIconKind.InformationOutline;
        if (ServerConnectionService.IsConnected)
        {
            var server = ServerConnectionService.ServerConnection?.ConnectionString;
            try
            {
                await ServerConnectionService.CloseConnectionAsync(cancellationToken);
                Activities.AddSuccess(string.Format(StringsAndTexts.ActivityDisconnected, server));
            }
            catch (Exception exception)
            {
                Activities.AddFailure(StringsAndTexts.MainWindowDisconnectBoxTitle, exception.Message);
                messageBoxText = exception.Message;
                messageBoxIcon = MaterialIconKind.ErrorOutline;
            }
        }
        else
        {
            messageBoxText = StringsAndTexts.MainWindowDisconnectBoxTextNone;
            messageBoxIcon = MaterialIconKind.ErrorOutline;
        }

        await _messageBoxProvider.ShowMessageBoxAsync(
            StringsAndTexts.MainWindowDisconnectBoxTitle, messageBoxText,
            MessageBoxButtons.Ok, messageBoxIcon);
    }


    [ReactiveCommand]
    private async Task DeleteKeyAsync(SshKeyFile sshKeyFile, CancellationToken cancellationToken = default)
    {
        var name = sshKeyFile.FileName;
        var title = string.Format(StringsAndTexts.MainWindowViewModelDeleteKeyTitleText, name);
        if (!await _messageBoxProvider.ConfirmRemovalAsync(title, string.Format(StringsAndTexts.MainWindowViewModelDeleteKeyQuestionTextPair, name))) return;
        if (await SshKeyManager.TryDeleteKeyAsync(sshKeyFile, cancellationToken) is KeyManagerOperationResult.Failure failure)
        {
            Activities.AddFailure(title, failure.Error.KeyErrorText);
            await _messageBoxProvider.ShowKeyErrorAsync(title, failure.Error);
        }
        else
        {
            Activities.AddSuccess(string.Format(StringsAndTexts.ActivityKeyDeleted, name));
        }
    }

    [ReactiveCommand]
    private async Task ProvidePasswordAsync(SshKeyFile key, CancellationToken cancellationToken = default)
    {
        var result = await _messageBoxProvider.ShowRetryMessageBoxAsync(
                async () =>
                {
                    using var secureInputResult = await _messageBoxProvider.ShowSecureInputAsync(
                        new SecureInputParams
                        {
                            Title = StringsAndTexts.MainWindowViewModelProvidePasswordPromptHeading,
                            Prompt = string.Join(
                                Environment.NewLine,
                                StringsAndTexts.MainWindowViewModelProvidePasswordPromptBodyHeading,
                                Path.GetFileName(key.AbsoluteFilePath))
                        });
                    // An empty password is no attempt to unlock the key.
                    if (secureInputResult is not { Value.Length: > 0 }) return RetryResult.Cancelled;
                    return await key.SetPasswordAsync(secureInputResult.Value) ? RetryResult.Succeeded : RetryResult.Failed;
                }, StringsAndTexts.MainWindowViewModelProvidePasswordErrorHeading,
                StringsAndTexts.MainWindowViewModelProvidePasswordErrorContent,
                retries: 3, showTryCountInTitle: true, icon: MaterialIconKind.WarningOutline);
        if (result is RetryResult.Succeeded) Activities.AddSuccess(string.Format(StringsAndTexts.ActivityKeyUnlocked, key.FileName));
        if (result is not RetryResult.Failed) return;
        var error = string.Format(StringsAndTexts.MainWindowViewModelProvidePasswordFailed, key.FileName);
        Activities.AddFailure(error);
        await _messageBoxProvider.ShowErrorMessageBoxAsync(customMessage: error);
    }

    private async Task OpenWindow<TWindow, TViewModel, TInitializer>(TInitializer param,
        CancellationToken token = default)
        where TWindow : WindowBase<TViewModel, TInitializer>
        where TViewModel : ViewModelBase<TInitializer>
    {
        await _dialogHost.ShowDialog(
            await _serviceProvider.ResolveViewAsync<TWindow, TViewModel, TInitializer>(param, token: token)
        );
    }

    private async Task OpenWindow<TWindow, TViewModel>(CancellationToken token = default)
        where TWindow : WindowBase<TViewModel>
        where TViewModel : ViewModelBase
    {
        await _dialogHost.ShowDialog(
            await _serviceProvider.ResolveViewAsync<TWindow, TViewModel>(token: token));
    }
}
