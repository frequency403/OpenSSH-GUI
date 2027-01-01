using JetBrains.Annotations;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using OpenSSH_GUI.Core.Configuration;
using OpenSSH_GUI.Core.Interfaces;
using OpenSSH_GUI.Core.Lib.Git;
using OpenSSH_GUI.Core.Lib.Keys;
using OpenSSH_GUI.Core.Lib.ServerKeys;
using OpenSSH_GUI.Core.MVVM;
using OpenSSH_GUI.Core.Services;
using OpenSSH_GUI.Dialogs.Interfaces;
using OpenSSH_GUI.Resources;
using OpenSSH_GUI.Services;
using OpenSSH_GUI.SshConfig.Models;
using ReactiveUI;
using ReactiveUI.Primitives;
using ReactiveUI.Primitives.Disposables;
using ReactiveUI.SourceGenerators;

namespace OpenSSH_GUI.ViewModels;

/// <summary>Shows which key is on which server, as of the last connection to each server.</summary>
[UsedImplicitly]
public sealed partial class KeyMapViewModel : ViewModelBase
{
    private static readonly string[] Brushes = ["PrimaryBrush", "AccentBrush", "InfoBrush", "AdminBrush", "TagBrush", "ExpiredBrush"];

    private const int OrderPasses = 4;

    private readonly ActivityLog _activities;
    private readonly IMutableConfiguration<ApplicationConfiguration> _applicationConfiguration;
    private readonly IConfiguration _configuration;
    private readonly ILogger<KeyMapViewModel> _logger;
    private readonly IMessageBoxProvider _messageBoxProvider;
    private readonly IServerKeyStore _serverKeyStore;
    private readonly SshKeyManager _sshKeyManager;

    [Reactive(SetModifier = AccessModifier.Private)]
    private IReadOnlyList<KeyMapKey> _keys = [];

    [Reactive(SetModifier = AccessModifier.Private)]
    private IReadOnlyList<KeyMapServer> _servers = [];

    /// <summary>The card below the pointer. It is highlighted instead of the selected one.</summary>
    [Reactive] private KeyMapNode? _hoveredNode;

    [Reactive] private KeyMapKey? _selectedKey;
    [Reactive] private KeyMapServer? _selectedServer;

    /// <summary>The card whose connections stand out.</summary>
    [Reactive(SetModifier = AccessModifier.Private)]
    private KeyMapNode? _highlightedNode;

    public KeyMapViewModel(
        ILogger<KeyMapViewModel> logger, IServerKeyStore serverKeyStore, SshKeyManager sshKeyManager, IConfiguration configuration,
        IMutableConfiguration<ApplicationConfiguration> applicationConfiguration, IMessageBoxProvider messageBoxProvider, ActivityLog activities)
    {
        _logger = logger;
        _serverKeyStore = serverKeyStore;
        _sshKeyManager = sshKeyManager;
        _configuration = configuration;
        _applicationConfiguration = applicationConfiguration;
        _messageBoxProvider = messageBoxProvider;
        _activities = activities;

        // Only one card of both lists is selected.
        this.WhenAnyValue(vm => vm.SelectedKey).Subscribe(key =>
        {
            if (key is not null) SelectedServer = null;
        }).DisposeWith(Disposables);
        this.WhenAnyValue(vm => vm.SelectedServer).Subscribe(server =>
        {
            if (server is not null) SelectedKey = null;
        }).DisposeWith(Disposables);
        this.WhenAnyValue(
                vm => vm.HoveredNode, vm => vm.SelectedKey, vm => vm.SelectedServer,
                (hovered, key, server) => hovered ?? key ?? (KeyMapNode?)server)
            .Subscribe(Highlight)
            .DisposeWith(Disposables);
    }

    /// <inheritdoc />
    public override async ValueTask InitializeAsync(CancellationToken cancellationToken = default)
    {
        await LoadAsync(cancellationToken);
        await base.InitializeAsync(cancellationToken);
    }

    /// <summary>Forgets a server that no longer exists. Nothing changes on the server.</summary>
    [ReactiveCommand]
    private async Task ForgetServerAsync(KeyMapServer server, CancellationToken cancellationToken = default)
    {
        if (!await _messageBoxProvider.ConfirmRemovalAsync(
                StringsAndTexts.KeyMapWindowForgetServer, string.Format(StringsAndTexts.KeyMapWindowForgetServerQuestion, server.Address))) return;
        try
        {
            await _serverKeyStore.RemoveAsync(server.Record, cancellationToken);
            _activities.AddSuccess(string.Format(StringsAndTexts.ActivityServerForgotten, server.Address));
            await LoadAsync(cancellationToken);
        }
        catch (Exception e)
        {
            _logger.LogError(e, "Error forgetting a server");
            _activities.AddFailure(StringsAndTexts.KeyMapWindowForgetServer, e.Message);
            await _messageBoxProvider.ShowErrorMessageBoxAsync(e);
        }
    }

    private async Task LoadAsync(CancellationToken cancellationToken)
    {
        HoveredNode = SelectedKey = null;
        SelectedServer = null;
        var aliases = GetAliases();
        GitHost[] gitHosts = [.._applicationConfiguration.Current.GitHosts.Where(host => host is { IsValid: true })];
        var localFingerprints = _sshKeyManager.SshKeys.Select(key => key.Fingerprint).ToHashSet();
        KeyMapServer[] servers =
        [
            ..(await _serverKeyStore.GetAllAsync(cancellationToken))
                .Select(record => new KeyMapServer(
                    record, aliases.GetValueOrDefault((record.Host, record.Port, record.User)),
                    record.IsGitHost ? gitHosts.FirstOrDefault(host => IsSameServer(host, record)) : null,
                    [..record.Keys.Where(key => !localFingerprints.Contains(key.Fingerprint))]))
                .OrderBy(server => server.Title, StringComparer.OrdinalIgnoreCase)
        ];
        (SshKeyFile Key, KeyMapServer[] Servers)[] keys =
        [
            .._sshKeyManager.SshKeys.OrderBy(key => key.FileName, StringComparer.OrdinalIgnoreCase)
                .Select(key => (key, servers.Where(server => server.Record.Contains(key.Fingerprint)).ToArray()))
        ];

        // Every card moves to the average height of its connections until few lines cross. Cards without a connection come last.
        for (var pass = 0; pass < OrderPasses; pass++)
        {
            keys = [..keys.OrderBy(key => AverageIndex(servers, key.Servers.Contains))];
            servers = [..servers.OrderBy(server => AverageIndex(keys, key => key.Servers.Contains(server)))];
        }

        Servers = servers;
        Keys = [..keys.Select((entry, index) => new KeyMapKey(entry.Key, [..servers.Where(entry.Servers.Contains)], entry.Servers.Length > 0 ? Brushes[index % Brushes.Length] : null))];
    }

    private static bool IsSameServer(GitHost host, ServerKeyRecord record) =>
        host.HostName.Equals(record.Host, StringComparison.OrdinalIgnoreCase) && (host.Port, host.User) == (record.Port, record.User);

    private static double AverageIndex<T>(IReadOnlyList<T> cards, Func<T, bool> isConnected) =>
        cards.Index().Where(card => isConnected(card.Item)).Select(card => (double)card.Index).DefaultIfEmpty(double.MaxValue).Average();

    private void Highlight(KeyMapNode? node)
    {
        foreach (var key in Keys) key.IsDimmed = node is not null && node != key && !(node is KeyMapServer server && key.Servers.Contains(server));
        foreach (var server in Servers) server.IsDimmed = node is not null && node != server && !(node is KeyMapKey key && key.Servers.Contains(server));
        HighlightedNode = node;
    }

    /// <summary>The names that the SSH config gives the servers.</summary>
    private Dictionary<(string Host, int Port, string User), string> GetAliases()
    {
        var aliases = new Dictionary<(string, int, string), string>();
        try
        {
            var configuration = _configuration.GetSection("SshConfig").Get<SshConfiguration>() ?? new SshConfiguration();
            foreach (var alias in configuration.Hosts.SelectMany(host => host.Patterns).Where(pattern => pattern.IndexOfAny(['*', '?', '!']) < 0))
            {
                var host = configuration.Resolve(alias);
                aliases.TryAdd(((host.HostName ?? alias).ToLowerInvariant(), host.Port ?? 22, host.User ?? Environment.UserName), alias);
            }
        }
        catch (Exception e)
        {
            _logger.LogDebug(e, "Config not readable");
        }

        return aliases;
    }
}
