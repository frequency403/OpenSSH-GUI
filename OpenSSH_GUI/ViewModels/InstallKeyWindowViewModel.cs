using JetBrains.Annotations;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using OpenSSH_GUI.Core.Enums;
using OpenSSH_GUI.Core.Extensions;
using OpenSSH_GUI.Core.Interfaces;
using OpenSSH_GUI.Core.Lib.Keys;
using OpenSSH_GUI.Core.Lib.Misc;
using OpenSSH_GUI.Core.MVVM;
using OpenSSH_GUI.Core.Services;
using OpenSSH_GUI.Extensions;
using OpenSSH_GUI.Resources;
using OpenSSH_GUI.SshConfig.Editing;
using OpenSSH_GUI.SshConfig.Models;
using ReactiveUI;
using ReactiveUI.Primitives;
using ReactiveUI.Primitives.Disposables;
using ReactiveUI.SourceGenerators;
using SshNet.Keygen;

namespace OpenSSH_GUI.ViewModels;

/// <summary>Adds a public key to a server, like <c>ssh-copy-id</c>, and offers to save the server in ssh_config.</summary>
[UsedImplicitly]
public sealed partial class InstallKeyWindowViewModel : ViewModelBase<SshKeyFile>
{
    private readonly IConfiguration _configuration;
    private readonly ITextConfigFileService _fileService;
    private readonly ILogger<InstallKeyWindowViewModel> _logger;
    private readonly ServerConnectionService _serverConnectionService;
    private readonly SshKeyManager _sshKeyManager;
    private SshKeyFile? _key;

    /// <summary>The server that has the key now.</summary>
    private ConnectionCredentials? _server;

    [Reactive] private string _alias = string.Empty;

    /// <summary>Whether the server can be saved in ssh_config.</summary>
    [Reactive(SetModifier = AccessModifier.Private)]
    private bool _canSaveHost;

    [Reactive(SetModifier = AccessModifier.Private)]
    private string _errorText = string.Empty;

    [Reactive] private string _hostName = string.Empty;

    [Reactive(SetModifier = AccessModifier.Private)]
    private IReadOnlyList<SshHostSettings> _hosts = [];

    [Reactive(SetModifier = AccessModifier.Private)]
    private bool _isWorking;

    [Reactive] private string _password = string.Empty;

    [Reactive(SetModifier = AccessModifier.Private)]
    private string _resultText = string.Empty;

    [Reactive] private SshHostSettings? _selectedHost;

    /// <summary>Logs in with the unlocked keys instead of a password.</summary>
    [Reactive] private bool _useKeys;

    [Reactive] private string _username = Environment.UserName;

    [Reactive(SetModifier = AccessModifier.Private)]
    private string _windowTitle = string.Empty;

    public InstallKeyWindowViewModel(
        ILogger<InstallKeyWindowViewModel> logger,
        ServerConnectionService serverConnectionService,
        SshKeyManager sshKeyManager,
        IConfiguration configuration,
        ITextConfigFileService fileService)
    {
        _logger = logger;
        _serverConnectionService = serverConnectionService;
        _sshKeyManager = sshKeyManager;
        _configuration = configuration;
        _fileService = fileService;

        this.WhenAnyValue(vm => vm.SelectedHost)
            .Subscribe(host =>
            {
                if (host is null) return;
                HostName = host.Port is null or 22 ? host.HostName! : $"[{host.HostName}]:{host.Port}";
                Username = host.User!;
            })
            .DisposeWith(Disposables);
    }

    /// <inheritdoc />
    public override ValueTask InitializeAsync(SshKeyFile? parameter, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(parameter);
        _key = parameter;
        WindowTitle = string.Format(StringsAndTexts.InstallKeyWindowTitle, parameter.FileName);
        try
        {
            Hosts = [.._configuration.GetSshHosts()];
        }
        catch (Exception e)
        {
            _logger.LogWarning(e, "The hosts of the SSH config could not be read");
        }

        return base.InitializeAsync(parameter, cancellationToken);
    }

    [ReactiveCommand]
    private async Task InstallAsync(CancellationToken cancellationToken = default)
    {
        ErrorText = ResultText = string.Empty;
        CanSaveHost = false;
        if (string.IsNullOrWhiteSpace(HostName) || string.IsNullOrWhiteSpace(Username) || (!UseKeys && Password.Length == 0))
        {
            ErrorText = StringsAndTexts.ConnectToServerValidationError;
            return;
        }

        IsWorking = true;
        try
        {
            ConnectionCredentials login = UseKeys
                ? new MultiKeyConnectionCredentials(HostName, Username.Trim(), _sshKeyManager.SshKeys)
                : new PasswordConnectionCredentials(HostName, Username.Trim(), Password);
            var result = await _serverConnectionService.InstallPublicKeyAsync(login, _key!, cancellationToken);
            Password = string.Empty;
            _server = login;
            if (result.LoginTest is KeyLoginTest.Failed) ErrorText = Describe(result);
            else ResultText = Describe(result);
            OfferToSaveHost(login);
        }
        catch (NotSupportedException)
        {
            ErrorText = StringsAndTexts.ConnectToServerConnectionFailed;
        }
        catch (Exception e)
        {
            ErrorText = e.Message;
        }
        finally
        {
            IsWorking = false;
        }
    }

    private static string Describe(KeyInstallation result) => string.Join(
        " ",
        result.Added ? StringsAndTexts.InstallKeyWindowAdded : StringsAndTexts.InstallKeyWindowAlreadyAdded,
        result.LoginTest switch
        {
            KeyLoginTest.Succeeded => StringsAndTexts.InstallKeyWindowLoginSucceeded,
            KeyLoginTest.KeyIsLocked => StringsAndTexts.InstallKeyWindowLoginNotTested,
            _ when result.ServerOs is PlatformID.Win32NT => StringsAndTexts.InstallKeyWindowLoginFailedWindows,
            _ => StringsAndTexts.InstallKeyWindowLoginFailed
        });

    /// <summary>Only for servers that are not in ssh_config yet, because existing entries are never changed.</summary>
    private void OfferToSaveHost(ConnectionCredentials server)
    {
        CanSaveHost = _key is { Format: SshKeyFormat.OpenSSH, AbsoluteFilePath.Length: > 0 }
                      && !Hosts.Any(host => string.Equals(host.HostName, server.Hostname, StringComparison.OrdinalIgnoreCase)
                                            && (host.Port ?? 22) == server.Port
                                            && host.User == server.Username);
        Alias = CanSaveHost ? server.Hostname : string.Empty;
    }

    [ReactiveCommand]
    private async Task SaveHostAsync(CancellationToken cancellationToken = default)
    {
        ErrorText = string.Empty;
        var path = SshConfigFiles.Config.GetPathOfFile();
        var alias = Alias.Trim();
        try
        {
            var text = await _fileService.ReadAsync(path, cancellationToken);
            if (SshConfigTextEditor.ContainsHost(text, alias))
            {
                ErrorText = string.Format(StringsAndTexts.EditSshConfigWindowHostExists, alias);
                return;
            }

            var entry = new SshHostEntry(
                alias, _server!.Hostname, _server.Username, _server.Port is 22 ? null : _server.Port,
                SshConfigFilesExtension.GetConfigPath(_key!.AbsoluteFilePath!));
            await _fileService.WriteAsync(path, SshConfigTextEditor.AddHost(text, entry), text, cancellationToken);
            CanSaveHost = false;
            ResultText = string.Format(StringsAndTexts.InstallKeyWindowHostSaved, alias);
        }
        catch (ArgumentException e)
        {
            _logger.LogWarning(e, "Invalid host entry");
            ErrorText = StringsAndTexts.EditSshConfigWindowInvalidHost;
        }
        catch (Exception e)
        {
            _logger.LogError(e, "Error saving SSH config");
            ErrorText = e.Message;
        }
    }
}
