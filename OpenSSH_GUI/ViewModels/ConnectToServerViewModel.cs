using System.Collections.ObjectModel;
using System.Collections.Specialized;
using JetBrains.Annotations;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using OpenSSH_GUI.Core.Extensions;
using OpenSSH_GUI.Core.Lib.Keys;
using OpenSSH_GUI.Core.Lib.Misc;
using OpenSSH_GUI.Core.MVVM;
using OpenSSH_GUI.Core.Services;
using OpenSSH_GUI.Extensions;
using OpenSSH_GUI.Resources;
using OpenSSH_GUI.Services;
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
    private readonly ActivityLog _activities;
    private readonly IConfiguration _configuration;
    private readonly ILogger<ConnectToServerViewModel> _logger;
    private readonly ServerConnectionService _serverConnectionService;

    private SshConfiguration _sshConfiguration = new();

    [Reactive] private bool _authWithAllKeys;

    [Reactive] private bool _authWithPublicKey;

    /// <summary>Why the last attempt failed.</summary>
    [Reactive(SetModifier = AccessModifier.Private)]
    private string? _errorMessage;

    [Reactive(SetModifier = AccessModifier.Private)]
    private bool _isConnecting;

    /// <summary>The server that the application is connecting to.</summary>
    [Reactive(SetModifier = AccessModifier.Private)]
    private string? _progress;

    private CancellationTokenSource? _connecting;

    [Reactive(SetModifier = AccessModifier.Private)]
    private bool _enablePreConfiguredHosts;

    [Reactive] private string _hostName = string.Empty;

    [Reactive] private bool _keyComboBoxEnabled;

    [Reactive] private string _password = string.Empty;
    [Reactive] private SshHostSettings? _selectedHostSettings;

    [Reactive] private SshKeyFile? _selectedPublicKey;

    [ReactiveCollection] private ObservableCollection<SshHostSettings> _sshHostSettings = [];

    [Reactive] private SshKeyManager _sshKeyManager;

    [Reactive] private string _username = string.Empty;

    public ConnectToServerViewModel(ILogger<ConnectToServerViewModel> logger,
        ServerConnectionService serverConnectionService,
        IConfiguration configuration,
        SshKeyManager sshKeyManager,
        ActivityLog activities)
    {
        _activities = activities;
        _logger = logger;
        _configuration = configuration;
        _serverConnectionService = serverConnectionService;
        SshKeyManager = sshKeyManager;
        SelectedPublicKey = SshKeyManager.SshKeys.FirstOrDefault();

        this
            .WhenAnyValue(viewModel => viewModel.SelectedHostSettings)
            .SelectMany(settings => Signal.FromAsync(async () =>
            {
                if (settings is not null) await ConnectAsync(() => GetCredentials(settings));
                return RxVoid.Default;
            }))
            .Subscribe()
            .DisposeWith(Disposables);

        this
            .WhenAnyValue(
                viewModel => viewModel.AuthWithPublicKey, model => model.AuthWithAllKeys, model => model.IsConnecting,
                (withPublicKey, withAllKeys, isConnecting) => withPublicKey && !withAllKeys && !isConnecting)
            .Subscribe(enabled => { KeyComboBoxEnabled = enabled; })
            .DisposeWith(Disposables);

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
        .._sshConfiguration.GetJumpHosts(settings).Select(jumpHost => new KeyConnectionCredentials(
            $"[{jumpHost.HostName}]:{jumpHost.Port ?? 22}", jumpHost.User ?? Environment.UserName, GetKeys(jumpHost)))
    ];

    /// <summary>The login for a host of the SSH config. The fields show it, so that it can be changed after a failure.</summary>
    private ConnectionCredentials GetCredentials(SshHostSettings hostSettings)
    {
        HostName = GetAddress(hostSettings);
        Username = hostSettings.User!;
        AuthWithPublicKey = AuthWithAllKeys = true;
        return new KeyConnectionCredentials(HostName, Username, GetKeys(hostSettings))
        {
            JumpHosts = GetJumpHosts(hostSettings)
        };
    }

    /// <summary>The login of the fields.</summary>
    private ConnectionCredentials GetCredentials()
    {
        if (string.IsNullOrWhiteSpace(HostName) || string.IsNullOrWhiteSpace(Username) ||
            (AuthWithPublicKey ? SelectedPublicKey is null && !AuthWithAllKeys : string.IsNullOrEmpty(Password)))
            throw new ArgumentException(StringsAndTexts.ConnectToServerValidationError);
        ConnectionCredentials credentials = AuthWithPublicKey switch
        {
            true when AuthWithAllKeys => new KeyConnectionCredentials(HostName, Username, SshKeyManager.SshKeys),
            true => new KeyConnectionCredentials(HostName, Username, SelectedPublicKey!),
            false => new PasswordConnectionCredentials(HostName, Username, Password)
        };

        // The selected host can be entered again with another login. Its address does not have to match its Host block.
        credentials.JumpHosts = GetJumpHosts(
            SelectedHostSettings is { } selected && GetAddress(selected) == HostName ? selected : Resolve(credentials.Hostname));
        return credentials;
    }

    /// <summary>Connects and closes the window. After a failure, the window stays open and shows the reason.</summary>
    private async Task ConnectAsync(Func<ConnectionCredentials> getCredentials)
    {
        if (IsConnecting) return;
        using var cancellation = new CancellationTokenSource();
        _connecting = cancellation;
        ErrorMessage = null;
        Activity? activity = null;
        try
        {
            var credentials = getCredentials();
            var server = $"{Username}@{HostName}";
            Progress = credentials.JumpHosts.Count == 0
                ? string.Format(StringsAndTexts.ConnectToServerConnecting, server)
                : string.Format(
                    StringsAndTexts.ConnectToServerConnectingWithJumpHosts, server, string.Join(", ", credentials.JumpHosts.Select(jumpHost => jumpHost.Hostname)));
            if (credentials.Keys.Concat(credentials.JumpHosts.SelectMany(jumpHost => jumpHost.Keys)).Any(key => key.IsSecurityKey))
                Progress = string.Join(Environment.NewLine, Progress, StringsAndTexts.ConnectToServerTouchSecurityKey);
            activity = _activities.Start(string.Format(StringsAndTexts.ActivityConnecting, server));
            IsConnecting = true;
            if (await _serverConnectionService.EstablishConnection(credentials, cancellation.Token))
            {
                activity.Succeed(string.Format(StringsAndTexts.ActivityConnected, server));
                RequestClose();
                return;
            }

            ErrorMessage = StringsAndTexts.ConnectToServerConnectionFailed;
            activity.Fail(null);
        }
        catch (Exception e)
        {
            if (cancellation.IsCancellationRequested) return;
            ErrorMessage = e.KeyErrorText;
            activity?.Fail(e.KeyErrorText);
        }
        finally
        {
            activity?.Dispose();
            _connecting = null;
            IsConnecting = false;
        }
    }

    /// <summary>Closing the window ends an attempt to connect.</summary>
    public override Task<bool> CanCloseAsync()
    {
        _connecting?.Cancel();
        return Task.FromResult(true);
    }

    protected override Task<bool> BooleanSubmitAsync(bool inputParameter, CancellationToken cancellationToken = default)
    {
        // The command is not busy while the application connects, because the same command cancels.
        if (inputParameter) _ = ConnectAsync(GetCredentials);
        return Task.FromResult(!inputParameter);
    }
}
