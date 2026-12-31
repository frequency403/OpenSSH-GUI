using System.Collections.ObjectModel;
using System.Collections.Specialized;
using Avalonia;
using Avalonia.Media;
using JetBrains.Annotations;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using OpenSSH_GUI.Core.Extensions;
using OpenSSH_GUI.Core.Lib.Keys;
using OpenSSH_GUI.Core.Lib.Misc;
using OpenSSH_GUI.Core.MVVM;
using OpenSSH_GUI.Core.Services;
using OpenSSH_GUI.Dialogs.Interfaces;
using OpenSSH_GUI.Resources;
using OpenSSH_GUI.SshConfig.Models;
using ReactiveUI;
using ReactiveUI.Primitives;
using ReactiveUI.Primitives.Disposables;
using ReactiveUI.Primitives.Signals;
using ReactiveUI.SourceGenerators;

namespace OpenSSH_GUI.ViewModels;

[UsedImplicitly]
public sealed partial class ConnectToServerViewModel : ViewModelBase
{
    private readonly IConfiguration _configuration;
    private readonly ILogger<ConnectToServerViewModel> _logger;
    private readonly IMessageBoxProvider _messageBoxProvider;
    private readonly ServerConnectionService _serverConnectionService;

    private SshConfiguration _sshConfiguration = new();

    [Reactive] private bool _authWithAllKeys;

    [Reactive] private bool _authWithPublicKey;

    [Reactive] private bool _canConnectToServer;

    [Reactive] private ConnectionCredentials? _connectionCredentials;

    [Reactive(SetModifier = AccessModifier.Private)]
    private bool _enablePreConfiguredHosts;

    [Reactive] private string _hostName = string.Empty;

    [Reactive] private bool _keyComboBoxEnabled;

    [Reactive] private string _password = string.Empty;
    [Reactive] private SshHostSettings? _selectedHostSettings;

    [Reactive] private SshKeyFile? _selectedPublicKey;

    [ReactiveCollection] private ObservableCollection<SshHostSettings> _sshHostSettings = [];

    [Reactive] private SshKeyManager _sshKeyManager;

    [Reactive] private IBrush _statusButtonBackground =
        Application.Current?.Resources["OverlayBrush"] as IBrush ?? Brushes.Gray;

    [Reactive] private string _statusButtonText = string.Format(
        StringsAndTexts.ConnectToServerStatusBase,
        StringsAndTexts.ConnectToServerStatusUnknown);

    [Reactive] private string _statusButtonToolTip = string.Format(
        StringsAndTexts.ConnectToServerStatusBase,
        StringsAndTexts.ConnectToServerStatusUntested);

    [Reactive] private bool _tryingToConnect;

    [Reactive] private string _username = string.Empty;

    public ConnectToServerViewModel(ILogger<ConnectToServerViewModel> logger,
        ServerConnectionService serverConnectionService,
        IMessageBoxProvider messageBoxProvider,
        IConfiguration configuration,
        SshKeyManager sshKeyManager)
    {
        _logger = logger;
        _messageBoxProvider = messageBoxProvider;
        _configuration = configuration;
        _serverConnectionService = serverConnectionService;
        SshKeyManager = sshKeyManager;
        SelectedPublicKey = SshKeyManager.SshKeys.FirstOrDefault();

        this
            .WhenAnyValue(viewModel => viewModel.SelectedHostSettings)
            .SelectMany(settings => Signal.FromAsync(async () =>
            {
                try
                {
                    if (settings is not null)
                        await TestConnectionAsync(settings);
                }
                catch (Exception e)
                {
                    logger.LogError(e, "Error testing connection");
                }

                return RxVoid.Default;
            }))
            .Subscribe()
            .DisposeWith(Disposables);

        this
            .WhenAnyValue(
                viewModel => viewModel.AuthWithPublicKey, model => model.AuthWithAllKeys,
                model => model._serverConnectionService.IsConnected,
                (withPublicKey, withAllKeys, isConnected) => withPublicKey && !withAllKeys && !isConnected)
            .Subscribe(enabled => { KeyComboBoxEnabled = enabled; })
            .DisposeWith(Disposables);

        this.WhenAnyValue(viewModel => viewModel.ConnectionCredentials)
            .Subscribe(credentials => { CanConnectToServer = credentials is not null; }).DisposeWith(Disposables);

        Signal.FromEventPattern<NotifyCollectionChangedEventHandler, NotifyCollectionChangedEventArgs>(
                h => ((INotifyCollectionChanged)SshHostSettings).CollectionChanged += h,
                h => ((INotifyCollectionChanged)SshHostSettings).CollectionChanged -= h)
            .Select(_ => SshHostSettings.Count)
            .StartWith(SshHostSettings.Count)
            .Subscribe(count => { EnablePreConfiguredHosts = count > 0; })
            .DisposeWith(Disposables);
    }

    public override ValueTask InitializeAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            SshHostSettings.Clear();
            _sshConfiguration = _configuration.GetSection("SshConfig").Get<SshConfiguration>() ?? new SshConfiguration();
            foreach (var hostSettings in _sshConfiguration.Hosts.Select(GetAlias).OfType<string>().Distinct().Select(Resolve))
            {
                _logger.LogDebug("Found host {host}", hostSettings.HostName);
                SshHostSettings.Add(hostSettings);
            }
        }
        catch (Exception e)
        {
            _logger.LogDebug(e, "Config not readable");
        }

        return base.InitializeAsync(cancellationToken);
    }

    /// <summary>Returns <see langword="null" /> for entries such as <c>Host *</c> that do not name a server.</summary>
    private static string? GetAlias(SshHostSettings settings) =>
        settings.Patterns.FirstOrDefault(pattern => pattern.IndexOfAny(['*', '?', '!']) < 0);

    private SshHostSettings Resolve(string host)
    {
        var settings = _sshConfiguration.Resolve(host);
        return settings with
        {
            User = settings.User ?? Environment.UserName
        };
    }

    private static string GetAddress(SshHostSettings settings) =>
        settings.Port is null or 22 ? settings.HostName! : $"{settings.HostName}:{settings.Port}";

    private IEnumerable<SshKeyFile> GetKeys(SshHostSettings settings)
    {
        var resolvedPaths = (settings.IdentityFiles ?? [])
            .Select(f => f.ResolvePath())
            .ToHashSet(StringComparer.Ordinal);

        // Like ssh, try all keys when the host has no key of its own.
        return SshKeyManager.SshKeys
            .Where(e => resolvedPaths.Count == 0
                        || e.KeyFileInfo?.KeyFileSource.AbsolutePath is { } path && resolvedPaths.Contains(path));
    }

    /// <summary>The logins at the servers that <c>ProxyJump</c> puts before the host. They always use keys.</summary>
    private IReadOnlyList<ConnectionCredentials> GetJumpHosts(SshHostSettings settings) =>
    [
        .._sshConfiguration.GetJumpHosts(settings).Select(jumpHost => new MultiKeyConnectionCredentials(
            $"[{jumpHost.HostName}]:{jumpHost.Port ?? 22}", jumpHost.User ?? Environment.UserName, GetKeys(jumpHost)))
    ];

    private void TestConnectionAsyncBase()
    {
        if (ConnectionCredentials is not null)
        {
            StatusButtonText = string.Format(
                StringsAndTexts.ConnectToServerStatusBase,
                StringsAndTexts.ConnectToServerStatusSuccess);
            StatusButtonToolTip = ConnectionCredentials.JumpHosts.Count == 0
                ? string.Format(StringsAndTexts.ConnectToServerSshConnectionString, Username, HostName)
                : string.Format(
                    StringsAndTexts.ConnectToServerSshConnectionStringWithJumpHosts, Username, HostName,
                    string.Join(", ", ConnectionCredentials.JumpHosts.Select(jumpHost => jumpHost.Hostname)));
            StatusButtonBackground = Application.Current?.Resources["SuccessBrush"] as IBrush ?? Brushes.Green;
        }
        else
        {
            StatusButtonText = string.Format(
                StringsAndTexts.ConnectToServerStatusBase,
                StringsAndTexts.ConnectToServerStatusFailed);
            StatusButtonBackground = Application.Current?.Resources["ErrorBrush"] as IBrush ?? Brushes.Red;
        }

        TryingToConnect = false;
    }

    private async ValueTask TestConnectionAsync(SshHostSettings? hostSettings = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(hostSettings);
        ConnectionCredentials = null;
        try
        {
            TryingToConnect = true;
            HostName = GetAddress(hostSettings);
            Username = hostSettings.User!;

            var connectionCredentials = new MultiKeyConnectionCredentials(HostName, Username, GetKeys(hostSettings))
            {
                JumpHosts = GetJumpHosts(hostSettings)
            };

            if (await _serverConnectionService.EstablishConnection(connectionCredentials, cancellationToken))
                ConnectionCredentials = connectionCredentials;
        }
        catch (Exception exception)
        {
            StatusButtonToolTip = exception.Message;
        }

        TestConnectionAsyncBase();
    }

    [ReactiveCommand]
    private async Task TestConnectionAsync(CancellationToken cancellationToken = default)
    {
        ConnectionCredentials = null;
        try
        {
            if (string.IsNullOrWhiteSpace(HostName) || string.IsNullOrWhiteSpace(Username) ||
                (AuthWithPublicKey ? SelectedPublicKey is null && !AuthWithAllKeys : string.IsNullOrEmpty(Password)))
                throw new ArgumentException(StringsAndTexts.ConnectToServerValidationError);
            TryingToConnect = true;
            ConnectionCredentials? connectionCredentials;
            if (AuthWithPublicKey && AuthWithAllKeys)
                connectionCredentials = new MultiKeyConnectionCredentials(HostName, Username, SshKeyManager.SshKeys);
            else if (AuthWithPublicKey)
                connectionCredentials = new KeyConnectionCredentials(HostName, Username, SelectedPublicKey);
            else
                connectionCredentials = new PasswordConnectionCredentials(HostName, Username, Password);

            // The selected host can be entered again with another login. Its address does not have to match its Host block.
            connectionCredentials.JumpHosts = GetJumpHosts(
                SelectedHostSettings is { } selected && GetAddress(selected) == HostName ? selected : Resolve(connectionCredentials.Hostname));
            if (await _serverConnectionService.EstablishConnection(connectionCredentials, cancellationToken))
                ConnectionCredentials = connectionCredentials;
        }
        catch (Exception exception)
        {
            StatusButtonToolTip = exception.Message;
        }

        TestConnectionAsyncBase();
    }

    protected override async Task BooleanSubmitAsync(bool inputParameter, CancellationToken cancellationToken = default)
    {
        if (ConnectionCredentials is null) return;
        try
        {
            // The test already connected. Without a confirmation this connection must not stay open.
            if (!inputParameter)
                await _serverConnectionService.CloseConnection(false, cancellationToken);
            else if (!_serverConnectionService.IsConnected &&
                     !await _serverConnectionService.EstablishConnection(ConnectionCredentials, cancellationToken))
                await _messageBoxProvider.ShowMessageBoxAsync(
                    StringsAndTexts.Error,
                    StringsAndTexts.ConnectToServerConnectionFailed);
        }
        catch (Exception e)
        {
            _logger.LogError(e, "Unhandled error during connection");
            await _messageBoxProvider.ShowMessageBoxAsync(StringsAndTexts.Error, e.Message);
        }
    }

    [ReactiveCommand]
    private async Task ResetAsync(CancellationToken cancellationToken = default)
    {
        await _serverConnectionService.CloseConnection(false, cancellationToken);
        HostName = string.Empty;
        Username = string.Empty;
        Password = string.Empty;
        StatusButtonText = string.Format(
            StringsAndTexts.ConnectToServerStatusBase,
            StringsAndTexts.ConnectToServerStatusUnknown);
        StatusButtonToolTip = string.Format(
            StringsAndTexts.ConnectToServerStatusBase,
            StringsAndTexts.ConnectToServerStatusUntested);
        StatusButtonBackground = Application.Current?.Resources["OverlayBrush"] as IBrush ?? Brushes.Gray;
        SelectedHostSettings = null;
        AuthWithAllKeys = false;
        AuthWithPublicKey = false;
        ConnectionCredentials = null;
    }
}