using System.Collections.Frozen;
using System.Net;
using OpenSSH_GUI.Core.Enums;
using OpenSSH_GUI.Core.Lib.AuthorizedKeys;
using OpenSSH_GUI.Core.Lib.HostKeys;
using OpenSSH_GUI.Core.Lib.KnownHosts;
using ReactiveUI;
using ReactiveUI.Primitives;
using ReactiveUI.Primitives.Disposables;
using ReactiveUI.SourceGenerators;
using Renci.SshNet;
using Renci.SshNet.Common;

namespace OpenSSH_GUI.Core.Lib.Misc;

public sealed partial class ServerConnection : ReactiveObject, IDisposable
{
    private static readonly TimeSpan KeepAliveInterval = TimeSpan.FromSeconds(10);

    /// <summary>The limit for a single SFTP request. Without it a dead connection would block a window forever.</summary>
    private static readonly TimeSpan FileTransferTimeout = TimeSpan.FromSeconds(30);

    private const string NotConnected = "There is no connection to a server.";

    private readonly SshClient _client;
    private readonly RemoteSshDirectory _files;
    private readonly SftpClient _sftpClient;
    private readonly RemoteShell _shell;

    private readonly MultipleDisposable _disposables = new();

    /// <summary>
    ///     Only one operation at a time reads or saves <c>authorized_keys</c>. Otherwise a slow read could replace
    ///     <see cref="AuthorizedKeyBlobs" /> with the state before a change.
    /// </summary>
    private readonly SemaphoreSlim _authorizedKeysLock = new(1, 1);

    /// <summary>The public keys of the login. The key files can be locked again or deleted while the connection exists.</summary>
    private readonly HashSet<string> _loginKeys;

    /// <summary>The context that connected, usually the UI thread. SSH.NET reports a lost connection on another thread.</summary>
    private SynchronizationContext? _synchronizationContext;

    [ObservableAsProperty]
    public partial string ConnectionString { get; }

    /// <summary>
    ///     The Base64 encoded keys of the <c>authorized_keys</c> file, as of the last time it was read or saved. It is empty as
    ///     long as the file was not read.
    /// </summary>
    [Reactive(SetModifier = AccessModifier.Private)]
    private IReadOnlySet<string> _authorizedKeyBlobs = FrozenSet<string>.Empty;

    [Reactive(SetModifier = AccessModifier.Private)]
    private DateTime _connectionTime = DateTime.Now;

    [Reactive(SetModifier = AccessModifier.Private)]
    private bool _isConnected;

    [Reactive(SetModifier = AccessModifier.Private)]
    private PlatformID _serverOs = PlatformID.Other;

    private ServerConnection(ConnectionCredentials credentials, Func<HostKeyInfo, bool> hostKeyValidator, IEnumerable<string>? knownKeyTypes, int? tunnelPort)
    {
        ConnectionCredentials = credentials;
        _loginKeys = ConnectionCredentials.Keys
            .Where(key => key.PrivateKeyFile is not null).Select(key => key.AuthorizedKey.Blob)
            .Concat(ConnectionCredentials.AgentKeys.Select(key => key.Blob)).ToHashSet();
        var connectionInfo = ConnectionCredentials.GetConnectionInfo(tunnelPort);
        SshAlgorithms.RemoveOutdated(connectionInfo);
        SshAlgorithms.PreferKnownKeyTypes(connectionInfo, knownKeyTypes ?? []);
        _client = new SshClient(connectionInfo)
        {
            KeepAliveInterval = KeepAliveInterval
        };
        _sftpClient = new SftpClient(connectionInfo)
        {
            KeepAliveInterval = KeepAliveInterval,
            OperationTimeout = FileTransferTimeout
        };
        _shell = new RemoteShell(_client);
        _files = new RemoteSshDirectory(_sftpClient);
        _client.ErrorOccurred += OnErrorOccurred;
        _sftpClient.ErrorOccurred += OnErrorOccurred;

        // Both clients need the validator, because without it they accept every host key.
        // The key belongs to the server of the credentials, also when the connection goes to the local port of a tunnel.
        EventHandler<HostKeyEventArgs> onHostKeyReceived = (_, args) =>
            args.CanTrust = hostKeyValidator(
                new HostKeyInfo(ConnectionCredentials.Hostname, ConnectionCredentials.Port, args.HostKey));
        _client.HostKeyReceived += onHostKeyReceived;
        _sftpClient.HostKeyReceived += onHostKeyReceived;

        _connectionStringHelper = this.WhenAnyValue(obj => obj.IsConnected)
            .Select(c => c ? $"{ConnectionCredentials.Username}@{ConnectionCredentials.Hostname}" : string.Empty)
            .ToProperty(this, obj => obj.ConnectionString, string.Empty)
            .DisposeWith(_disposables);
    }

    internal ConnectionCredentials ConnectionCredentials { get; }

    /// <summary>Receives the keys of the <c>authorized_keys</c> file each time it was read or saved. It must not throw.</summary>
    internal Func<IReadOnlyList<AuthorizedKey>, ValueTask>? AuthorizedKeysSeen { get; set; }

    /// <summary>macOS counts as Unix, too.</summary>
    internal bool IsUnix => ServerOs is PlatformID.Unix;

    /// <summary>The connection that carries this one. It is closed together with this connection.</summary>
    internal ServerConnection? JumpHost { get; set; }

    /// <summary>The local port that leads to the next server, see <see cref="OpenTunnelAsync" />.</summary>
    internal int? TunnelPort { get; private set; }

    /// <summary>Runs commands on the connected server.</summary>
    /// <exception cref="InvalidOperationException">There is no connection to the server.</exception>
    internal RemoteShell Shell => IsConnected ? _shell : throw new InvalidOperationException(NotConnected);

    private RemoteSshDirectory Files => IsConnected ? _files : throw new InvalidOperationException(NotConnected);

    /// <inheritdoc />
    public void Dispose()
    {
        _client.ErrorOccurred -= OnErrorOccurred;
        _sftpClient.ErrorOccurred -= OnErrorOccurred;
        _disposables.Dispose();
        _sftpClient.Dispose();
        _client.Dispose();
        JumpHost?.Dispose();
    }

    /// <summary>
    ///     Creates a connection for the given credentials.
    /// </summary>
    /// <param name="credentials">The credentials used to authenticate.</param>
    /// <param name="hostKeyValidator">
    ///     Decides whether the host key presented by the server is trusted. The connection is aborted
    ///     during the key exchange when it returns <c>false</c>.
    /// </param>
    /// <param name="knownKeyTypes">The key types that <c>known_hosts</c> contains for the server. They are requested first.</param>
    /// <param name="tunnelPort">The <see cref="TunnelPort" /> of the jump host, or <see langword="null" /> to connect directly.</param>
    public static ServerConnection WithCredentials(ConnectionCredentials credentials,
        Func<HostKeyInfo, bool> hostKeyValidator, IEnumerable<string>? knownKeyTypes = null, int? tunnelPort = null) =>
        new(credentials, hostKeyValidator, knownKeyTypes, tunnelPort);

    /// <returns>Whether the application can work with the server. It needs SFTP and a shell of Unix or Windows.</returns>
    public async ValueTask<bool> ConnectToServerAsync(CancellationToken token = default)
    {
        _synchronizationContext = SynchronizationContext.Current;
        await _client.ConnectAsync(token);
        if (_client.IsConnected)
            await _sftpClient.ConnectAsync(token);
        IsConnected = _client.IsConnected && _sftpClient.IsConnected;
        if (!IsConnected) return false;
        ServerOs = await _shell.GetOperatingSystemAsync(token);
        ConnectionTime = DateTime.Now;
        return ServerOs != PlatformID.Other && IsConnected;
    }

    /// <summary>
    ///     Logs in without SFTP and forwards a free local port to the next server, like a <c>ProxyJump</c>. Only this computer
    ///     can reach the port. The port is closed together with this connection.
    /// </summary>
    /// <returns>The <see cref="TunnelPort" />.</returns>
    public async ValueTask<int> OpenTunnelAsync(string host, int port, CancellationToken token = default)
    {
        await _client.ConnectAsync(token);
        TunnelPort = ForwardPort(host, port);
        return TunnelPort.Value;
    }

    /// <summary>Forwards another free local port of an open connection, see <see cref="OpenTunnelAsync" />.</summary>
    internal int ForwardPort(string host, int port)
    {
        var tunnel = new ForwardedPortLocal(IPAddress.Loopback.ToString(), 0, host, (uint)port).DisposeWith(_disposables);
        _client.AddForwardedPort(tunnel);
        tunnel.Start();
        return (int)tunnel.BoundPort;
    }

    /// <summary>Only logs in. A server can accept a login without offering a shell or SFTP.</summary>
    internal async ValueTask<bool> TestLoginAsync(CancellationToken token = default)
    {
        await _client.ConnectAsync(token);
        return _client.IsConnected;
    }

    /// <inheritdoc cref="RemoteShell.GetLoginMessageAsync" />
    public async ValueTask<string> GetLoginMessageAsync(CancellationToken token = default)
    {
        await _client.ConnectAsync(token);
        return await _shell.GetLoginMessageAsync(token);
    }

    /// <summary>
    ///     The server ended the connection, or it was lost. SSH.NET raises the event before it updates
    ///     <see cref="BaseClient.IsConnected" />. The error of a single request does not get here.
    /// </summary>
    private void OnErrorOccurred(object? sender, ExceptionEventArgs args)
    {
        if (_synchronizationContext is { } context) context.Post(_ => IsConnected = false, null);
        else IsConnected = false;
    }

    public async ValueTask<KnownHostsFile> GetKnownHostsFromServerAsync(CancellationToken token = default) =>
        KnownHostsFile.Parse((await Files.ReadAsync(SshConfigFiles.Known_Hosts, token)).Text);

    /// <summary>Removes the marked keys from the <c>known_hosts</c> file of the server.</summary>
    public async ValueTask WriteKnownHostsToServerAsync(KnownHostsFile knownHostsFile, CancellationToken token = default)
    {
        if (!knownHostsFile.ChangesMade) return;
        var current = await Files.ReadAsync(SshConfigFiles.Known_Hosts, token);
        await Files.WriteAsync(SshConfigFiles.Known_Hosts, current with { Text = knownHostsFile.ApplyTo(current.Text) }, IsUnix, token);
    }

    /// <summary>Reads the <c>authorized_keys</c> file of the server and updates <see cref="AuthorizedKeyBlobs" />.</summary>
    public async ValueTask<AuthorizedKeysFile> GetAuthorizedKeysFromServerAsync(CancellationToken token = default)
    {
        await _authorizedKeysLock.WaitAsync(token);
        try
        {
            var file = AuthorizedKeysFile.Parse((await Files.ReadAsync(SshConfigFiles.Authorized_Keys, token)).Text);
            await SetAuthorizedKeysAsync(file);
            return file;
        }
        finally
        {
            _authorizedKeysLock.Release();
        }
    }

    /// <summary>
    ///     Whether saving the changes removes the last key from <c>authorized_keys</c> that this connection can log in with.
    /// </summary>
    public bool WouldLockOut(AuthorizedKeysFile authorizedKeysFile)
    {
        var listed = authorizedKeysFile.AuthorizedKeys.Where(key => _loginKeys.Contains(key.Blob)).ToArray();
        return listed.Length > 0 && listed.All(key => key.MarkedForDeletion);
    }

    /// <summary>Applies the changes to the <c>authorized_keys</c> file of the server.</summary>
    public async ValueTask WriteAuthorizedKeysChangesToServerAsync(AuthorizedKeysFile authorizedKeysFile,
        CancellationToken token = default)
    {
        if (!authorizedKeysFile.ChangesMade) return;
        await _authorizedKeysLock.WaitAsync(token);
        try
        {
            var current = await Files.ReadAsync(SshConfigFiles.Authorized_Keys, token);
            var changed = current with { Text = authorizedKeysFile.ApplyTo(current.Text) };
            await Files.WriteAsync(SshConfigFiles.Authorized_Keys, changed, IsUnix, token);
            await SetAuthorizedKeysAsync(AuthorizedKeysFile.Parse(changed.Text));
        }
        finally
        {
            _authorizedKeysLock.Release();
        }
    }

    private ValueTask SetAuthorizedKeysAsync(AuthorizedKeysFile file)
    {
        AuthorizedKeyBlobs = file.AuthorizedKeys.Select(key => key.Blob).ToFrozenSet();
        return AuthorizedKeysSeen?.Invoke(file.AuthorizedKeys) ?? ValueTask.CompletedTask;
    }
}
