using Microsoft.Extensions.Logging;
using OpenSSH_GUI.Core.Interfaces;
using OpenSSH_GUI.Core.Lib.HostKeys;
using OpenSSH_GUI.Core.Lib.Keys;
using OpenSSH_GUI.Core.Lib.Misc;
using ReactiveUI;
using ReactiveUI.Primitives;
using ReactiveUI.Primitives.Disposables;
using ReactiveUI.SourceGenerators;

namespace OpenSSH_GUI.Core.Services;

public sealed partial class ServerConnectionService : ReactiveObject, IDisposable
{
    /// <summary>The limit for connecting. It does not include the time the user needs to confirm a host key.</summary>
    private static readonly TimeSpan ConnectTimeout = TimeSpan.FromSeconds(15);

    private readonly MultipleDisposable _disposables = new();

    private readonly IHostKeyTrustPrompt _hostKeyTrustPrompt;

    private readonly IKnownHostKeyStore _knownHostKeyStore;

    private readonly ILogger<ServerConnectionService> _logger;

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
        try
        {
            DisposeCurrentConnection();
            ServerConnection = ServerConnection.Empty;
            (ServerConnection, var usable) = await OpenConnectionAsync(connectionCredentials, token);
            return usable;
        }
        catch (Exception e)
        {
            _logger.LogError(e, "Error connecting to server");
            throw;
        }
    }

    /// <summary>
    ///     Adds the public key to the <c>authorized_keys</c> file of the server and then logs in with the key to test it.
    ///     It uses connections of its own, <see cref="ServerConnection" /> stays as it is.
    /// </summary>
    /// <param name="connectionCredentials">A login that already works, for example with a password.</param>
    /// <param name="key">The key to set up. It can be locked, but then the login is not tested.</param>
    /// <param name="token">A token to cancel the operation.</param>
    /// <exception cref="HostKeyVerificationException">The host key is not trusted.</exception>
    /// <exception cref="NotSupportedException">The operating system of the server is unknown.</exception>
    public async ValueTask<KeyInstallation> InstallPublicKeyAsync(ConnectionCredentials connectionCredentials, SshKeyFile key,
        CancellationToken token = default)
    {
        try
        {
            var publicKey = key.AuthorizedKey;
            var (connection, usable) = await OpenConnectionAsync(connectionCredentials, token);
            using (connection)
            {
                if (!usable) throw new NotSupportedException("The operating system of the server is unknown.");
                var authorizedKeys = await connection.GetAuthorizedKeysFromServerAsync(token);
                var added = authorizedKeys.Add(publicKey);
                await connection.WriteAuthorizedKeysChangesToServerAsync(authorizedKeys, token);
                return new KeyInstallation(added, connection.ServerOs, await TestLoginAsync(connectionCredentials, key, token));
            }
        }
        catch (Exception e)
        {
            _logger.LogError(e, "Error setting up the key on the server");
            throw;
        }
    }

    private async ValueTask<KeyLoginTest> TestLoginAsync(ConnectionCredentials server, SshKeyFile key, CancellationToken token)
    {
        if (key.PrivateKeyFile is null) return KeyLoginTest.KeyIsLocked;
        try
        {
            var credentials = new KeyConnectionCredentials($"[{server.Hostname}]:{server.Port}", server.Username, key);
            (await OpenConnectionAsync(credentials, token)).Connection.Dispose();
            return KeyLoginTest.Succeeded;
        }
        catch (Exception e) when (!token.IsCancellationRequested)
        {
            _logger.LogWarning(e, "The login with the new key failed");
            return KeyLoginTest.Failed;
        }
    }

    /// <summary>Connects and asks the user to confirm an unknown host key.</summary>
    /// <returns>The open connection, and whether the operating system of the server is supported.</returns>
    private async ValueTask<(ServerConnection Connection, bool Usable)> OpenConnectionAsync(ConnectionCredentials connectionCredentials,
        CancellationToken token)
    {
        var (connection, usable, rejectedKey) = await TryConnectAsync(connectionCredentials, token);
        if (connection is not null) return (connection, usable);

        if (rejectedKey!.Status is not HostKeyVerificationStatus.Unknown)
            throw new HostKeyVerificationException(rejectedKey.HostKey, rejectedKey.Status);

        // Trust on first use: the user has to confirm the fingerprint before the key is stored.
        if (!await _hostKeyTrustPrompt.ConfirmUnknownHostKeyAsync(rejectedKey.HostKey, GetKnownKeyTypes(connectionCredentials)))
            throw new HostKeyVerificationException(rejectedKey.HostKey, rejectedKey.Status);

        _knownHostKeyStore.Add(rejectedKey.HostKey);
        (connection, usable, rejectedKey) = await TryConnectAsync(connectionCredentials, token);
        return connection is not null
            ? (connection, usable)
            : throw new HostKeyVerificationException(rejectedKey!.HostKey, rejectedKey.Status);
    }

    /// <summary>
    ///     Connects with host key verification against <c>known_hosts</c>.
    /// </summary>
    /// <returns>
    ///     The open connection, or the rejected host key if the connection was aborted
    ///     because the host key could not be verified.
    /// </returns>
    private async ValueTask<(ServerConnection? Connection, bool Usable, RejectedHostKey? RejectedKey)> TryConnectAsync(
        ConnectionCredentials connectionCredentials, CancellationToken token)
    {
        RejectedHostKey? rejectedKey = null;
        var connection = ServerConnection.WithCredentials(
            connectionCredentials, hostKey =>
            {
                var status = _knownHostKeyStore.Verify(hostKey);
                if (status is HostKeyVerificationStatus.Trusted) return true;
                rejectedKey ??= new RejectedHostKey(hostKey, status);
                return false;
            }, GetKnownKeyTypes(connectionCredentials));

        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
            timeout.CancelAfter(ConnectTimeout);
            return (connection, await connection.ConnectToServerAsync(timeout.Token), null);
        }
        catch (Exception e)
        {
            connection.Dispose();
            if (rejectedKey is null) throw;
            _logger.LogWarning(
                e, "Host key {fingerprint} of {host} rejected: {status}", rejectedKey.HostKey.FingerprintSha256,
                rejectedKey.HostKey.KnownHostsName, rejectedKey.Status);
            return (null, false, rejectedKey);
        }
    }

    private IReadOnlyList<string> GetKnownKeyTypes(ConnectionCredentials credentials) =>
        _knownHostKeyStore.GetKeyTypes(HostKeyInfo.GetKnownHostsName(credentials.Hostname, credentials.Port));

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