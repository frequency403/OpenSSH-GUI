using System.Collections.Specialized;
using System.Reflection;
using Avalonia.Platform.Storage;
using JetBrains.Annotations;
using Material.Icons;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using OpenSSH_GUI.Core.Extensions;
using OpenSSH_GUI.Core.Interfaces;
using OpenSSH_GUI.Core.Interfaces.Hosts;
using OpenSSH_GUI.Core.Lib.Keys;
using OpenSSH_GUI.Core.Lib.Misc;
using OpenSSH_GUI.Core.MVVM;
using OpenSSH_GUI.Core.Resources.Wrapper;
using OpenSSH_GUI.Core.Services;
using OpenSSH_GUI.Dialogs.Enums;
using OpenSSH_GUI.Dialogs.Interfaces;
using OpenSSH_GUI.Dialogs.Models;
using OpenSSH_GUI.Extensions;
using OpenSSH_GUI.Resources;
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

    private readonly IDialogHost _dialogHost;
    private readonly IGitConfigService _gitConfigService;
    private readonly ILogger<MainWindowViewModel> _logger;
    private readonly IMessageBoxProvider _messageBoxProvider;
    private readonly IServiceProvider _serviceProvider;

    [ObservableAsProperty]
    public partial bool IsProvidePasswordExecuting { get; }

    [ObservableAsProperty]
    public partial string ItemsCountTooltip { get; }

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
        IGitConfigService gitConfigService)
    {
        SshKeyManager = sshKeyManager;
        ServerConnectionService = serverConnectionService;
        _logger = logger;
        _serviceProvider = serviceProvider;
        _messageBoxProvider = messageBoxProvider;
        _dialogHost = dialogHost;
        _gitConfigService = gitConfigService;
        Version = configuration[Program.VersionEnvVar] ?? "VERSION ERROR";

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

        _itemsCountTooltipHelper = sshKeysCountChanged
            .Select(count => string.Format(StringsAndTexts.MainWindowFoundKeyPairsCountLabel, count))
            .ToProperty(this, vm => vm.ItemsCountTooltip, string.Empty)
            .DisposeWith(Disposables);
        _isProvidePasswordExecutingHelper = ProvidePasswordCommand.IsExecuting
            .ToProperty(this, vm => vm.IsProvidePasswordExecuting)
            .DisposeWith(Disposables);
    }

    public ServerConnectionService ServerConnectionService { get; }
    public SshKeyManager SshKeyManager { get; }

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
    private Task OpenEditAuthorizedKeysWindowAsync(CancellationToken cancellationToken = default) =>
        OpenWindow<EditAuthorizedKeysWindow, EditAuthorizedKeysViewModel>(cancellationToken);

    [ReactiveCommand]
    private Task OpenEditKnownHostsWindowAsync(CancellationToken cancellationToken = default) => OpenWindow<EditKnownHostsWindow, EditKnownHostsWindowViewModel>(cancellationToken);

    [ReactiveCommand]
    private Task OpenEditSshConfigWindowAsync(CancellationToken cancellationToken = default) => OpenWindow<EditSshConfigWindow, EditSshConfigViewModel>(cancellationToken);

    [ReactiveCommand]
    private Task OpenSshAgentWindowAsync(CancellationToken cancellationToken = default) => OpenWindow<SshAgentWindow, SshAgentWindowViewModel>(cancellationToken);

    [ReactiveCommand]
    private Task OpenConnectToServerWindowAsync(CancellationToken cancellationToken = default) => OpenWindow<ConnectToServerWindow, ConnectToServerViewModel>(cancellationToken);

    [ReactiveCommand]
    private void ResetKey(SshKeyFile keyFile)
    {
        try
        {
            keyFile.Reset();
        }
        catch (Exception e)
        {
            _logger.LogError(e, "Unhandled error during key reset");
        }
    }

    [ReactiveCommand]
    private async Task ReloadKeysAsync(CancellationToken cancellationToken = default)
    {
        switch (await SshKeyManager.RerunSearchAsync(cancellationToken))
        {
            case { IsSuccess: false } x:
                await _messageBoxProvider.ShowMessageBoxAsync(StringsAndTexts.Error, x.Exception.Message);
                break;
            default:
                _logger.LogInformation("Keys reloaded");
                break;
        }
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
        await ShowExportWindow(key, content, null, token);
    }

    [ReactiveCommand]
    private Task ShowPublicKeyExportWindow(SshKeyFile key, CancellationToken token = default) =>
        ShowExportWindow(key, key.PublicKey, null, token);

    /// <summary>Adds the public key to the server that is connected, after a confirmation.</summary>
    [ReactiveCommand]
    private async Task UploadPublicKeyAsync(SshKeyFile key, CancellationToken cancellationToken = default)
    {
        var title = StringsAndTexts.MainWindowUploadKeyTitle;
        var server = ServerConnectionService.ServerConnection.ConnectionString;
        if (await _messageBoxProvider.ShowMessageBoxAsync(
                title, string.Format(StringsAndTexts.MainWindowUploadKeyQuestion, key.FileName, server),
                MessageBoxButtons.YesNo, MaterialIconKind.QuestionBoxOutline) is not MessageBoxResult.Yes) return;
        try
        {
            var result = await ServerConnectionService.InstallPublicKeyAsync(key, cancellationToken);
            await _messageBoxProvider.ShowMessageBoxAsync(
                title, DescribeUpload(result), MessageBoxButtons.Ok,
                result.LoginWorks ? MaterialIconKind.InformationOutline : MaterialIconKind.WarningOutline);
        }
        catch (Exception e)
        {
            _logger.LogError(e, "Error uploading the public key");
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
        if (result is { IsSuccess: false, Exception: UnauthorizedAccessException })
        {
            if (!await ConfirmAsync(StringsAndTexts.MainWindowRestrictPermissionsElevationQuestion)) return;
            result = await SshKeyManager.RestrictPermissionsAsync(key, true, cancellationToken);
        }

        if (result is { IsSuccess: false, Exception: { } error and not OperationCanceledException })
            await _messageBoxProvider.ShowMessageBoxAsync(StringsAndTexts.MainWindowRestrictPermissionsTitle, error.Message);

        async Task<bool> ConfirmAsync(string question) => await _messageBoxProvider.ShowMessageBoxAsync(
            StringsAndTexts.MainWindowRestrictPermissionsTitle, string.Format(question, key.FileName),
            MessageBoxButtons.YesNo, MaterialIconKind.QuestionBoxOutline) is MessageBoxResult.Yes;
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

    private async Task ShowExportWindow(SshKeyFile key, string content, string? windowTitle = null,
        CancellationToken token = default)
    {
        windowTitle ??= string.Format(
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
            .ResolveViewAsync<ExportWindow, ExportWindowViewModel, (string WindowTitle, string Export)>(
                new ValueTuple<string, string>
                {
                    Item1 = windowTitle,
                    Item2 = content
                }, token: token);
        await _dialogHost.ShowDialog(view);
    }

    [ReactiveCommand]
    private async Task OpenBrowserAsync(int commandTypeParameter, CancellationToken cancellationToken = default)
    {
        var url = commandTypeParameter switch
        {
            1 => $"{SourceUrl}/discussions",
            2 => $"{SourceUrl}#authors",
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
            try
            {
                await ServerConnectionService.CloseConnection(true, cancellationToken);
            }
            catch (Exception exception)
            {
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
        if (await _messageBoxProvider.ShowMessageBoxAsync(
                string.Format(StringsAndTexts.MainWindowViewModelDeleteKeyTitleText, sshKeyFile.FileName),
                StringsAndTexts.MainWindowViewModelDeleteKeyQuestionTextPair, MessageBoxButtons.YesNo,
                MaterialIconKind.QuestionBoxOutline) is MessageBoxResult.Yes)
            if (await SshKeyManager.TryDeleteKeyAsync(sshKeyFile, cancellationToken) is
                { IsSuccess: false, Exception: { } error })
                await _messageBoxProvider.ShowMessageBoxAsync(
                    string.Format(StringsAndTexts.MainWindowViewModelDeleteKeyTitleText, sshKeyFile.FileName)
                    , error.Message);
    }

    [ReactiveCommand]
    private async Task ProvidePasswordAsync(SshKeyFile key, CancellationToken cancellationToken = default)
    {
        if (!await _messageBoxProvider.ShowRetryMessageBoxAsync(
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
                    bool? operationResult = secureInputResult switch
                    {
                        null => null,
                        { Value.Length: <= 0 } => true,
                        { Value.Length: > 0 } => await key.SetPasswordAsync(secureInputResult.Value)
                    };
                    return operationResult;
                }, StringsAndTexts.MainWindowViewModelProvidePasswordErrorHeading,
                StringsAndTexts.MainWindowViewModelProvidePasswordErrorContent,
                retries: 3, showTryCountInTitle: true, icon: MaterialIconKind.WarningOutline))
            await _messageBoxProvider.ShowErrorMessageBoxAsync(
                customMessage: string.Format(StringsAndTexts.MainWindowViewModelProvidePasswordFailed, key.FileName));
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
