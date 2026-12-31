using System.Diagnostics;
using System.Net.Sockets;
using Microsoft.Extensions.Logging;
using OpenSSH_GUI.Core.Interfaces;
using OpenSSH_GUI.Core.Lib.HostKeys;
using OpenSSH_GUI.Core.Lib.Keys;
using OpenSSH_GUI.Core.Lib.Misc;
using ReactiveUI;
using ReactiveUI.Primitives;
using ReactiveUI.Primitives.Disposables;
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

    private readonly IHostKeyTrustPrompt _hostKeyTrustPrompt;

    private readonly IKnownHostKeyStore _knownHostKeyStore;

    private readonly ILogger<ServerConnectionService> _logger;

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

    /// <summary>
    ///     Gets or sets the server connection instance associated with the service.
    /// </summary>
    /// <remarks>
    ///     This property represents the current server connection being managed. It can be used
    ///     to retrieve or update the instance of the server connection. Setting this property
    ///     raises an internal change notification.
    /// </remarks>
    [Reactive(SetModifier = AccessModifier.Private)]
    private ServerConnection _serverConnection = ServerConnection.Empty;

    public ServerConnectionService(ILogger<ServerConnectionService> logger, IKnownHostKeyStore knownHostKeyStore,
        IHostKeyTrustPrompt hostKeyTrustPrompt)
    {
        _logger = logger;
        _knownHostKeyStore = knownHostKeyStore;
        _hostKeyTrustPrompt = hostKeyTrustPrompt;

        _isConnectedHelper = this.WhenAnyValue(vm => vm.ServerConnection.IsConnected)
            .ToProperty(this, obj => obj.IsConnected)
            .DisposeWith(_disposables);
    }

    public void Dispose()
    {
        _disposables.Dispose();
        _serverConnection.Dispose();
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
            DisposeCurrentConnection();
            ServerConnection = ServerConnection.Empty;
            (ServerConnection, var usable) = await ConnectWithPromptAsync(
                connectionCredentials, (connection, timeout) => connection.ConnectToServerAsync(timeout), token);
            if (IsConnected) await ReadAuthorizedKeysAsync(ServerConnection, token);
            if (!token.IsCancellationRequested) return usable;
            DisposeCurrentConnection();
            ServerConnection = ServerConnection.Empty;
            throw new OperationCanceledException(token);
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
        if (!IsConnected || (_lastRefresh is { } last && Stopwatch.GetElapsedTime(last) < RefreshInterval)) return;
        _lastRefresh = Stopwatch.GetTimestamp();
        await ReadAuthorizedKeysAsync(ServerConnection, token);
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

    /// <summary>
    ///     Tests a login at a server that offers neither a shell nor SFTP, such as GitHub. It uses a connection of its own,
    ///     <see cref="ServerConnection" /> stays as it is.
    /// </summary>
    /// <returns>The message of the server after the login. It can be empty.</returns>
    /// <exception cref="SshAuthenticationException">The server does not accept the key.</exception>
    /// <exception cref="HostKeyVerificationException">The host key is not trusted.</exception>
    public async ValueTask<string> GetLoginMessageAsync(ConnectionCredentials credentials, CancellationToken token = default)
    {
        var (connection, message) = await ConnectWithPromptAsync(
            credentials, (connection, timeout) => connection.GetLoginMessageAsync(timeout), token);
        connection.Dispose();
        return message;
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
        var server = ServerConnection;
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
        var server = ServerConnection;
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
                timeout.CancelAfter(ConnectTimeout);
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
            using var connection = (await TryConnectAsync(
                credentials, (connection, timeout) => connection.ConnectToServerAsync(timeout), jumpHost, token)).Connection;
            return connection is not null;
        }
        catch (Exception e) when (!token.IsCancellationRequested)
        {
            _logger.LogWarning(e, "The login with the new key failed");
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
        var (connection, result, rejectedKey) = await TryConnectAsync(credentials, connect, jumpHost, token);
        if (connection is not null) return (connection, result!);

        if (rejectedKey!.Status is not HostKeyVerificationStatus.Unknown)
            throw new HostKeyVerificationException(rejectedKey.HostKey, rejectedKey.Status);

        // Trust on first use: the user has to confirm the fingerprint before the key is stored.
        if (!await _hostKeyTrustPrompt.ConfirmUnknownHostKeyAsync(rejectedKey.HostKey, GetKnownKeyTypes(credentials)))
            throw new HostKeyVerificationException(rejectedKey.HostKey, rejectedKey.Status);

        _knownHostKeyStore.Add(rejectedKey.HostKey);
        (connection, result, rejectedKey) = await TryConnectAsync(credentials, connect, jumpHost, token);
        return connection is not null
            ? (connection, result!)
            : throw new HostKeyVerificationException(rejectedKey!.HostKey, rejectedKey.Status);
    }

    /// <summary>
    ///     Connects with host key verification against <c>known_hosts</c>.
    /// </summary>
    /// <returns>
    ///     The open connection and the result of <paramref name="connect" />, or the rejected host key if the connection was
    ///     aborted because the host key could not be verified.
    /// </returns>
    private async ValueTask<(ServerConnection? Connection, T? Result, RejectedHostKey? RejectedKey)> TryConnectAsync<T>(
        ConnectionCredentials connectionCredentials, Func<ServerConnection, CancellationToken, ValueTask<T>> connect, ServerConnection? jumpHost,
        CancellationToken token)
    {
        RejectedHostKey? rejectedKey = null;
        var serverAnswered = false;
        var connection = ServerConnection.WithCredentials(
            connectionCredentials, hostKey =>
            {
                serverAnswered = true;
                var status = _knownHostKeyStore.Verify(hostKey);
                if (status is HostKeyVerificationStatus.Trusted) return true;
                rejectedKey ??= new RejectedHostKey(hostKey, status);
                return false;
            }, GetKnownKeyTypes(connectionCredentials), jumpHost?.TunnelPort);

        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
            timeout.CancelAfter(ConnectTimeout);
            return (connection, await connect(connection, timeout.Token), null);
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
            return (null, default, rejectedKey);
        }
    }

    private IReadOnlyList<string> GetKnownKeyTypes(ConnectionCredentials credentials) =>
        _knownHostKeyStore.GetKeyTypes(GetName(credentials));

    private static string GetName(ConnectionCredentials credentials) => HostKeyInfo.GetKnownHostsName(credentials.Hostname, credentials.Port);

    private void DisposeCurrentConnection()
    {
        if (!ReferenceEquals(ServerConnection, ServerConnection.Empty))
            ServerConnection.Dispose();
    }

    private sealed record RejectedHostKey(HostKeyInfo HostKey, HostKeyVerificationStatus Status);

    /// <summary>
    ///     Closes the current connection to the server if a connection exists.
    /// </summary>
    /// <param name="throwOnNoConnection">Indicates whether to throw an exception if no connection exists.</param>
    /// <param name="token">
    ///     A <see cref="CancellationToken" /> used to cancel the operation if necessary.
    /// </param>
    /// <returns>
    ///     A <see cref="ValueTask{TResult}" /> that represents the asynchronous operation.
    ///     The result is <see langword="true" /> if the connection was successfully closed; otherwise,
    ///     <see langword="false" />.
    ///     Throws <see cref="InvalidOperationException" /> if there is no active connection.
    /// </returns>
    public async ValueTask<bool> CloseConnection(bool throwOnNoConnection = true, CancellationToken token = default)
    {
        if (!IsConnected)
            return throwOnNoConnection ? throw new InvalidOperationException("No connection to disconnect from") : true;
        var disconnectResult = await ServerConnection.DisconnectFromServerAsync(token);
        ServerConnection.Dispose();
        if (disconnectResult)
            ServerConnection = ServerConnection.Empty;
        return disconnectResult;
    }
}