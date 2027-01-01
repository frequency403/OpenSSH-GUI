using System.Diagnostics;
using System.Net.Sockets;
using Microsoft.Extensions.Logging;
using OpenSSH_GUI.Core.Enums;
using OpenSSH_GUI.Core.Interfaces;
using OpenSSH_GUI.Core.Lib.Agent;
using OpenSSH_GUI.Core.Lib.AuthorizedKeys;
using OpenSSH_GUI.Core.Lib.HostKeys;
using OpenSSH_GUI.Core.Lib.Keys;
using OpenSSH_GUI.Core.Lib.Misc;
using OpenSSH_GUI.Core.Lib.ServerKeys;
using ReactiveUI;
using ReactiveUI.Primitives;
using ReactiveUI.Primitives.Disposables;
using ReactiveUI.Primitives.Signals;
using ReactiveUI.SourceGenerators;
using Renci.SshNet.Common;

namespace OpenSSH_GUI.Core.Services;

public sealed partial class ServerConnectionService : ReactiveObject, IDisposable
{
    /// <summary>The limit for connecting. It does not include the time the user needs to confirm a host key.</summary>
    private static readonly TimeSpan ConnectTimeout = TimeSpan.FromSeconds(15);

    private static readonly TimeSpan RefreshInterval = TimeSpan.FromSeconds(5);

    private const int LoginTestAttempts = 5;
    private static readonly TimeSpan LoginTestInterval = TimeSpan.FromSeconds(1);

    private readonly SemaphoreSlim _connectLock = new(1, 1);
    private readonly MultipleDisposable _disposables = new();

    private readonly ISshAgentService _agentService;

    private readonly IHostKeyTrustPrompt _hostKeyTrustPrompt;

    private readonly IKnownHostKeyStore _knownHostKeyStore;

    private readonly ILogger<ServerConnectionService> _logger;

    private readonly IServerKeyStore _serverKeyStore;

    private long? _lastRefresh;

    /// <summary>
    ///     Indicates whether the current server connection is active.
    /// </summary>
    /// <remarks>
    ///     This property returns <c>true</c> if a connection to the server exists
    ///     and is currently active. If the connection is not established or has
    ///     been terminated, it returns <c>false</c>.
    /// </remarks>
    [ObservableAsProperty]
    public partial bool IsConnected { get; }

    /// <summary>The connection to the server, or <see langword="null" />. It stays when the server ends it, see <see cref="IsConnected" />.</summary>
    [Reactive(SetModifier = AccessModifier.Private)]
    private ServerConnection? _serverConnection;

    public ServerConnectionService(ILogger<ServerConnectionService> logger, IKnownHostKeyStore knownHostKeyStore,
        IHostKeyTrustPrompt hostKeyTrustPrompt, ISshAgentService agentService, IServerKeyStore serverKeyStore)
    {
        _agentService = agentService;
        _logger = logger;
        _knownHostKeyStore = knownHostKeyStore;
        _hostKeyTrustPrompt = hostKeyTrustPrompt;
        _serverKeyStore = serverKeyStore;

        _isConnectedHelper = this.WhenAnyValue(vm => vm.ServerConnection)
            .SwitchMap(connection => connection is null ? Signal.Return(false) : connection.WhenAnyValue(server => server.IsConnected))
            .ToProperty(this, obj => obj.IsConnected)
            .DisposeWith(_disposables);
    }

    public void Dispose()
    {
        _disposables.Dispose();
        _serverConnection?.Dispose();
    }

    /// <summary>
    ///     Establishes a connection to a server using the provided connection credentials.
    /// </summary>
    /// <param name="connectionCredentials">
    ///     The connection credentials containing the necessary information to connect to the server (e.g., hostname, port,
    ///     username, and authentication type).
    /// </param>
    /// <param name="token">
    ///     A cancellation token that can be used to propagate a cancellation request or observe cancellations of the
    ///     asynchronous operation.
    /// </param>
    /// <returns>
    ///     A <see cref="ValueTask{TResult}" /> representing the result of the connection attempt.
    ///     Returns <c>true</c> if the connection is successfully established; otherwise, <c>false</c>.
    /// </returns>
    public async ValueTask<bool> EstablishConnection(ConnectionCredentials connectionCredentials,
        CancellationToken token = default)
    {
        // One attempt after the other. Otherwise a slow one that was cancelled could replace the connection of the next one.
        await _connectLock.WaitAsync(token);
        try
        {
            CloseCurrentConnection();
            var (connection, usable) = await ConnectWithPromptAsync(
                connectionCredentials, (connection, timeout) => connection.ConnectToServerAsync(timeout), token);
            if (usable)
            {
                connection.AuthorizedKeysSeen = keys => RememberAuthorizedKeysAsync(connectionCredentials, keys);
                await ReadAuthorizedKeysAsync(connection, token);
            }

            if (usable && !token.IsCancellationRequested)
            {
                ServerConnection = connection;
                return true;
            }

            connection.Dispose();
            token.ThrowIfCancellationRequested();
            return false;
        }
        catch (Exception e) when (!token.IsCancellationRequested)
        {
            _logger.LogError(e, "Error connecting to server");
            throw;
        }
        finally
        {
            _connectLock.Release();
        }
    }

    /// <summary>
    ///     Reads again which keys the server has, because others can change the file during the connection. It does nothing
    ///     without a connection or shortly after the last call, and it only logs errors.
    /// </summary>
    public async ValueTask RefreshAuthorizedKeysAsync(CancellationToken token = default)
    {
        if (!IsConnected || ServerConnection is not { } connection || (_lastRefresh is { } last && Stopwatch.GetElapsedTime(last) < RefreshInterval)) return;
        _lastRefresh = Stopwatch.GetTimestamp();
        await ReadAuthorizedKeysAsync(connection, token);
    }

    /// <summary>Reads which keys the server already has. The connection is usable without this information.</summary>
    private async ValueTask ReadAuthorizedKeysAsync(ServerConnection connection, CancellationToken token)
    {
        try
        {
            await connection.GetAuthorizedKeysFromServerAsync(token);
        }
        catch (Exception e)
        {
            _logger.LogWarning(e, "The authorized keys of the server could not be read");
        }
    }

    /// <summary>Remembers which keys the server has.</summary>
    private ValueTask RememberAuthorizedKeysAsync(ConnectionCredentials server, IReadOnlyList<AuthorizedKey> keys) =>
        RememberAsync(() => _serverKeyStore.SaveAsync(CreateRecord(server, keys, false)));

    private static ServerKeyRecord CreateRecord(ConnectionCredentials server, IReadOnlyList<AuthorizedKey> keys, bool isGitHost) => new(
        server.Hostname.ToLowerInvariant(), server.Port, server.Username, DateTimeOffset.Now,
        [..keys.DistinctBy(key => key.Blob).Select(key => new ServerKey(key.Fingerprint, key.KeyType, key.Comment))], isGitHost);

    /// <summary>An error must not disturb the work with the server.</summary>
    private async ValueTask RememberAsync(Func<ValueTask> save)
    {
        try
        {
            await save();
        }
        catch (Exception e)
        {
            _logger.LogWarning(e, "The keys of the server could not be remembered");
        }
    }

    /// <summary>
    ///     Tests a login at a server that offers neither a shell nor SFTP, such as GitHub. It uses a connection of its own,
    ///     <see cref="ServerConnection" /> stays as it is.
    /// </summary>
    /// <returns>The message of the server after the login. It can be empty.</returns>
    /// <exception cref="SshAuthenticationException">The server does not accept the key.</exception>
    /// <exception cref="HostKeyVerificationException">The host key is not trusted.</exception>
    public async ValueTask<string> GetLoginMessageAsync(ConnectionCredentials credentials, CancellationToken token = default)
    {
        try
        {
            var (connection, message) = await ConnectWithPromptAsync(
                credentials, (connection, timeout) => connection.GetLoginMessageAsync(timeout), token);
            connection.Dispose();
            await RememberLoginTestAsync(credentials, true);
            return message;
        }
        catch (SshAuthenticationException)
        {
            await RememberLoginTestAsync(credentials, false);
            throw;
        }
    }

    /// <summary>Remembers whether the Git host accepts the key. With several keys it is unknown which one it accepted.</summary>
    private async ValueTask RememberLoginTestAsync(ConnectionCredentials server, bool accepted)
    {
        if (server.Keys is not [{ AuthorizedKey: var key }]) return;
        await RememberAsync(() => _serverKeyStore.SaveLoginTestAsync(CreateRecord(server, [key], true), accepted));
    }

    /// <summary>
    ///     Adds the public key to the <c>authorized_keys</c> file of the connected server and then logs in with the key to
    ///     test it. The test uses a connection of its own, <see cref="ServerConnection" /> stays as it is.
    /// </summary>
    /// <param name="key">The unlocked key.</param>
    /// <param name="token">A token to cancel the operation.</param>
    /// <exception cref="InvalidOperationException">There is no connection to a server.</exception>
    public async ValueTask<KeyInstallation> InstallPublicKeyAsync(SshKeyFile key, CancellationToken token = default)
    {
        var server = ServerConnection ?? throw new InvalidOperationException("There is no connection to a server.");
        try
        {
            var authorizedKeys = await server.GetAuthorizedKeysFromServerAsync(token);
            var added = authorizedKeys.Add(key.AuthorizedKey);
            await server.WriteAuthorizedKeysChangesToServerAsync(authorizedKeys, token);
            return new KeyInstallation(added, server.ServerOs, await TestLoginAsync(server.ConnectionCredentials, key, server.JumpHost, token));
        }
        catch (Exception e)
        {
            _logger.LogError(e, "Error setting up the key on the server");
            throw;
        }
    }

    /// <summary>
    ///     Logs in again with the credentials of the current connection, which stays as it is. The host key has to be the one that
    ///     is known for the current port, also when the server listens on another port now.
    /// </summary>
    /// <param name="port">The port to connect to.</param>
    /// <param name="token">A token to cancel the operation.</param>
    /// <returns>Whether the server accepts the login.</returns>
    public async ValueTask<bool> TestCurrentLoginAsync(int port, CancellationToken token = default)
    {
        var server = ServerConnection ?? throw new InvalidOperationException("There is no connection to a server.");
        var credentials = server.ConnectionCredentials;
        for (var attempt = 1;; attempt++)
            try
            {
                int? tunnelPort = server.JumpHost is { } jumpHost
                    ? port == credentials.Port ? jumpHost.TunnelPort : jumpHost.ForwardPort(credentials.Hostname, port)
                    : null;
                using var connection = ServerConnection.WithCredentials(
                    credentials.WithPort(port),
                    hostKey => _knownHostKeyStore.Verify(hostKey with { Port = credentials.Port }) is HostKeyVerificationStatus.Trusted,
                    GetKnownKeyTypes(credentials), tunnelPort);
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
                timeout.CancelAfter(credentials.AgentKeys.Count > 0 ? SshAgentService.SignatureTimeout : ConnectTimeout);
                return await connection.TestLoginAsync(timeout.Token);
            }
            catch (SocketException e) when (attempt < LoginTestAttempts)
            {
                // The service can need a moment to open its port again.
                _logger.LogInformation(e, "The server does not accept connections yet");
                await Task.Delay(LoginTestInterval, token);
            }
            catch (Exception e) when (!token.IsCancellationRequested)
            {
                _logger.LogWarning(e, "The login after the change of the server configuration failed");
                return false;
            }
    }

    private async ValueTask<bool> TestLoginAsync(ConnectionCredentials server, SshKeyFile key, ServerConnection? jumpHost, CancellationToken token)
    {
        try
        {
            var credentials = new KeyConnectionCredentials($"[{server.Hostname}]:{server.Port}", server.Username, key);
            await AddAgentKeysAsync([credentials], token);
            if (await TryConnectAsync(credentials, (connection, timeout) => connection.ConnectToServerAsync(timeout), jumpHost, token) is not Connected<bool> attempt) return false;
            attempt.Connection.Dispose();
            return true;
        }
        catch (Exception e) when (!token.IsCancellationRequested)
        {
            _logger.LogWarning(e, "The server does not accept the login with the key");
            return false;
        }
    }

    /// <summary>
    ///     Connects through the <see cref="ConnectionCredentials.JumpHosts" /> and asks the user about unknown host keys. The host
    ///     key of every server on the way is verified.
    /// </summary>
    /// <exception cref="HostKeyVerificationException">A host key is not trusted.</exception>
    private async ValueTask<(ServerConnection Connection, T Result)> ConnectWithPromptAsync<T>(
        ConnectionCredentials credentials, Func<ServerConnection, CancellationToken, ValueTask<T>> connect, CancellationToken token)
    {
        await AddAgentKeysAsync([..credentials.JumpHosts, credentials], token);
        ServerConnection? jumpHost = null;
        try
        {
            for (var i = 0; i < credentials.JumpHosts.Count; i++)
            {
                var next = i + 1 < credentials.JumpHosts.Count ? credentials.JumpHosts[i + 1] : credentials;
                jumpHost = await ConnectToJumpHostAsync(credentials.JumpHosts[i], next, jumpHost, token);
            }

            var (connection, result) = await ConnectWithPromptAsync(credentials, connect, jumpHost, token);
            connection.JumpHost = jumpHost;
            return (connection, result);
        }
        catch
        {
            jumpHost?.Dispose();
            throw;
        }
    }

    /// <summary>
    ///     Looks up the keys of the logins that only the SSH agent can use: those of security keys, and with
    ///     <see cref="ConnectionCredentials.UsesAgent" /> all that are not in the key list. Without the agent, a login uses its
    ///     other keys.
    /// </summary>
    /// <exception cref="KeyOperationException">A login has only security keys, and the agent holds none of them.</exception>
    private async Task AddAgentKeysAsync(IReadOnlyList<ConnectionCredentials> logins, CancellationToken token)
    {
        if (!logins.Any(login => login.UsesAgent || login.Keys.Any(key => key.IsSecurityKey))) return;
        IReadOnlyList<SshAgentIdentity> identities = [];
        try
        {
            identities = await _agentService.GetIdentitiesAsync(token);
        }
        catch (SshAgentUnavailableException e)
        {
            _logger.LogInformation(e, "No SSH agent available for the login");
        }

        foreach (var login in logins)
        {
            var fromFiles = login.Keys.Where(key => key.PrivateKeyFile is not null).Select(key => key.Fingerprint).ToHashSet();
            var securityKeys = login.Keys.Where(key => key.IsSecurityKey).Select(key => key.Fingerprint).ToHashSet();
            login.AgentKeys =
            [
                ..identities.Where(identity => securityKeys.Contains(identity.Fingerprint) || (login.UsesAgent && !fromFiles.Contains(identity.Fingerprint)))
            ];
            if (login.AgentKeys.Count == 0 && securityKeys.Count > 0 && login.Keys.All(key => key.IsSecurityKey))
                throw new KeyOperationException(KeyOperationError.NotInAgent, login.Keys[0].AbsoluteFilePath);
        }
    }

    private async ValueTask<ServerConnection> ConnectToJumpHostAsync(
        ConnectionCredentials credentials, ConnectionCredentials next, ServerConnection? previous, CancellationToken token)
    {
        try
        {
            var (connection, _) = await ConnectWithPromptAsync(
                credentials, (connection, timeout) => connection.OpenTunnelAsync(next.Hostname, next.Port, timeout), previous, token);
            connection.JumpHost = previous;
            return connection;
        }
        catch (Exception e) when (e is not HostKeyVerificationException && !token.IsCancellationRequested)
        {
            throw new SshConnectionException($"The connection to the jump host {GetName(credentials)} failed: {e.Message}", e);
        }
    }

    /// <summary>
    ///     Connects like <see cref="TryConnectAsync{T}" /> and asks the user about an unknown host key.
    /// </summary>
    /// <exception cref="HostKeyVerificationException">The host key is not trusted.</exception>
    private async ValueTask<(ServerConnection Connection, T Result)> ConnectWithPromptAsync<T>(
        ConnectionCredentials credentials, Func<ServerConnection, CancellationToken, ValueTask<T>> connect, ServerConnection? jumpHost,
        CancellationToken token)
    {
        var attempt = await TryConnectAsync(credentials, connect, jumpHost, token);
        // Trust on first use: the user has to confirm the fingerprint before the key is stored.
        if (attempt is RejectedHostKey { Status: HostKeyVerificationStatus.Unknown } unknown &&
            await _hostKeyTrustPrompt.ConfirmUnknownHostKeyAsync(unknown.HostKey, GetKnownKeyTypes(credentials)))
        {
            _knownHostKeyStore.Add(unknown.HostKey);
            attempt = await TryConnectAsync(credentials, connect, jumpHost, token);
        }

        return GetResult(attempt);

        static (ServerConnection, T) GetResult(ConnectionAttempt<T> attempt) => attempt switch
        {
            Connected<T> connected => (connected.Connection, connected.Result),
            RejectedHostKey rejected => throw new HostKeyVerificationException(rejected.HostKey, rejected.Status)
        };
    }

    /// <summary>
    ///     Connects with host key verification against <c>known_hosts</c>.
    /// </summary>
    /// <returns>
    ///     The open connection and the result of <paramref name="connect" />, or the rejected host key if the connection was
    ///     aborted because the host key could not be verified.
    /// </returns>
    private async ValueTask<ConnectionAttempt<T>> TryConnectAsync<T>(
        ConnectionCredentials connectionCredentials, Func<ServerConnection, CancellationToken, ValueTask<T>> connect, ServerConnection? jumpHost,
        CancellationToken token)
    {
        RejectedHostKey? rejectedKey = null;
        var serverAnswered = false;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        var connection = ServerConnection.WithCredentials(
            connectionCredentials, hostKey =>
            {
                serverAnswered = true;
                var status = _knownHostKeyStore.Verify(hostKey);
                if (status is HostKeyVerificationStatus.Trusted)
                {
                    // The server answers, from here on the login can wait for the user to touch the security key.
                    if (connectionCredentials.AgentKeys.Count > 0) timeout.CancelAfter(SshAgentService.SignatureTimeout);
                    return true;
                }

                rejectedKey ??= new RejectedHostKey(hostKey, status);
                return false;
            }, GetKnownKeyTypes(connectionCredentials), jumpHost?.TunnelPort);

        try
        {
            timeout.CancelAfter(ConnectTimeout);
            return new Connected<T>(connection, await connect(connection, timeout.Token));
        }
        catch (Exception e)
        {
            connection.Dispose();
            // SSH.NET closes the local connection without a reason when the jump host rejects the forwarding.
            if (jumpHost is not null && !serverAnswered && e is SshConnectionException)
                throw new SshConnectionException(
                    $"The jump host {GetName(jumpHost.ConnectionCredentials)} did not connect to {GetName(connectionCredentials)}. " +
                    "Either it cannot reach the server, or it does not allow TCP forwarding.", e);
            if (rejectedKey is null) throw;
            _logger.LogWarning(
                e, "Host key {fingerprint} of {host} rejected: {status}", rejectedKey.HostKey.FingerprintSha256,
                rejectedKey.HostKey.KnownHostsName, rejectedKey.Status);
            return rejectedKey;
        }
    }

    private IReadOnlyList<string> GetKnownKeyTypes(ConnectionCredentials credentials) =>
        _knownHostKeyStore.GetKeyTypes(GetName(credentials));

    private static string GetName(ConnectionCredentials credentials) => HostKeyInfo.GetKnownHostsName(credentials.Hostname, credentials.Port);

    private void CloseCurrentConnection()
    {
        var connection = ServerConnection;
        ServerConnection = null;
        connection?.Dispose();
    }

    private sealed record Connected<T>(ServerConnection Connection, T Result);

    private sealed record RejectedHostKey(HostKeyInfo HostKey, HostKeyVerificationStatus Status);

    private union ConnectionAttempt<T>(Connected<T>, RejectedHostKey);

    /// <summary>Closes the connection to the server, if there is one.</summary>
    public async ValueTask CloseConnectionAsync(CancellationToken token = default)
    {
        await _connectLock.WaitAsync(token);
        try
        {
            CloseCurrentConnection();
        }
        finally
        {
            _connectLock.Release();
        }
    }
}
