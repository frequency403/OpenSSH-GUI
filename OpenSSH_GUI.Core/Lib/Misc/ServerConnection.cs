using System.Collections.Frozen;
using System.Net;
using System.Text;
using OpenSSH_GUI.Core.Enums;
using OpenSSH_GUI.Core.Extensions;
using OpenSSH_GUI.Core.Lib.AuthorizedKeys;
using OpenSSH_GUI.Core.Lib.HostKeys;
using OpenSSH_GUI.Core.Lib.KnownHosts;
using OpenSSH_GUI.Core.Lib.Sshd;
using ReactiveUI;
using ReactiveUI.Primitives;
using ReactiveUI.Primitives.Disposables;
using ReactiveUI.SourceGenerators;
using Renci.SshNet;
using Renci.SshNet.Common;
using Renci.SshNet.Sftp;

namespace OpenSSH_GUI.Core.Lib.Misc;

public sealed partial class ServerConnection : ReactiveObject, IDisposable
{
    private const string RemoteSshDirectory = ".ssh";

    // SftpClient.ChangePermissions expects the octal digits written as a decimal number (e.g. 700 => rwx------).
    private const short RemoteSshDirectoryMode = 700;

    private const short RemoteSshFileMode = 600;

    private static readonly TimeSpan KeepAliveInterval = TimeSpan.FromSeconds(10);

    /// <summary>The limit for a single SFTP request. Without it a dead connection would block a window forever.</summary>
    private static readonly TimeSpan FileTransferTimeout = TimeSpan.FromSeconds(30);

    /// <summary>The limit for the message after the login. The time for connecting comes on top.</summary>
    private static readonly TimeSpan LoginMessageTimeout = TimeSpan.FromSeconds(5);

    private const int MaximumLoginMessageLength = 500;

    private static readonly TimeSpan CommandTimeout = TimeSpan.FromMinutes(1);
    private static readonly string SshdConfigCommand = $"/bin/sh -c '{SshdConfigScript.Text}'";
    private static readonly string SudoSshdConfigCommand = $"sudo -S -p \"\" {SshdConfigCommand}";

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

    private ServerConnection(ConnectionCredentials? credentials = null,
        Func<HostKeyInfo, bool>? hostKeyValidator = null, IEnumerable<string>? knownKeyTypes = null, int? tunnelPort = null)
    {
        ConnectionCredentials = credentials ?? ConnectionCredentials.Empty;
        _loginKeys = ConnectionCredentials.Keys
            .Where(key => key.PrivateKeyFile is not null).Select(key => key.AuthorizedKey.Blob).ToHashSet();
        var connectionInfo = ConnectionCredentials.GetConnectionInfo(tunnelPort);
        SshAlgorithms.RemoveOutdated(connectionInfo);
        SshAlgorithms.PreferKnownKeyTypes(connectionInfo, knownKeyTypes ?? []);
        ClientConnection = new SshClient(connectionInfo)
        {
            KeepAliveInterval = KeepAliveInterval
        };
        FileTransferConnection = new SftpClient(connectionInfo)
        {
            KeepAliveInterval = KeepAliveInterval,
            OperationTimeout = FileTransferTimeout
        };
        ClientConnection.ErrorOccurred += OnErrorOccurred;
        FileTransferConnection.ErrorOccurred += OnErrorOccurred;

        // Without a validator every host key would be accepted - reject unless explicitly verified.
        // The key belongs to the server of the credentials, also when the connection goes to the local port of a tunnel.
        hostKeyValidator ??= _ => false;
        EventHandler<HostKeyEventArgs> onHostKeyReceived = (_, args) =>
            args.CanTrust = hostKeyValidator(
                new HostKeyInfo(ConnectionCredentials.Hostname, ConnectionCredentials.Port, args.HostKey));
        ClientConnection.HostKeyReceived += onHostKeyReceived;
        FileTransferConnection.HostKeyReceived += onHostKeyReceived;

        _connectionStringHelper = this.WhenAnyValue(obj => obj.IsConnected)
            .Select(c => c ? $"{ConnectionCredentials.Username}@{ConnectionCredentials.Hostname}" : string.Empty)
            .ToProperty(this, obj => obj.ConnectionString, string.Empty)
            .DisposeWith(_disposables);
    }

    public static ServerConnection Empty { get; } = new();

    internal ConnectionCredentials ConnectionCredentials
    {
        get;
        init => this.RaiseAndSetIfChanged(ref field, value);
    }

    /// <summary>The connection that carries this one. It is closed together with this connection.</summary>
    internal ServerConnection? JumpHost { get; set; }

    /// <summary>The local port that leads to the next server, see <see cref="OpenTunnelAsync" />.</summary>
    internal int? TunnelPort { get; private set; }

    private SshClient ClientConnection
    {
        get;
        init => this.RaiseAndSetIfChanged(ref field, value);
    }

    /// <summary>
    ///     SFTP channel used for all remote file access. Transferring file contents over SFTP avoids
    ///     building shell command lines from file paths or file contents.
    /// </summary>
    private SftpClient FileTransferConnection
    {
        get;
        init => this.RaiseAndSetIfChanged(ref field, value);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        ClientConnection.ErrorOccurred -= OnErrorOccurred;
        FileTransferConnection.ErrorOccurred -= OnErrorOccurred;
        _disposables.Dispose();
        FileTransferConnection.Dispose();
        ClientConnection.Dispose();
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

    public async ValueTask<bool> ConnectToServerAsync(CancellationToken token = default)
    {
        _synchronizationContext = SynchronizationContext.Current;
        await ClientConnection.ConnectAsync(token);
        if (ClientConnection.IsConnected)
            await FileTransferConnection.ConnectAsync(token);
        IsConnected = ClientConnection.IsConnected && FileTransferConnection.IsConnected;
        if (!IsConnected) return ServerOs != PlatformID.Other && IsConnected;
        ServerOs = await GetServerOsAsync(token);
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
        await ClientConnection.ConnectAsync(token);
        TunnelPort = ForwardPort(host, port);
        return TunnelPort.Value;
    }

    /// <summary>Forwards another free local port of an open connection, see <see cref="OpenTunnelAsync" />.</summary>
    internal int ForwardPort(string host, int port)
    {
        var tunnel = new ForwardedPortLocal(IPAddress.Loopback.ToString(), 0, host, (uint)port).DisposeWith(_disposables);
        ClientConnection.AddForwardedPort(tunnel);
        tunnel.Start();
        return (int)tunnel.BoundPort;
    }

    /// <summary>Only logs in. A server can accept a login without offering a shell or SFTP.</summary>
    internal async ValueTask<bool> TestLoginAsync(CancellationToken token = default)
    {
        await ClientConnection.ConnectAsync(token);
        return ClientConnection.IsConnected;
    }

    /// <summary>Whether the user of the connection has root rights, can get them without a password, or needs a password.</summary>
    internal async ValueTask<RemoteRights> GetRightsAsync(CancellationToken token = default)
    {
        if ((await RunAsync("id -u", ReadOnlyMemory<byte>.Empty, token)).Output.Trim() is "0") return RemoteRights.Root;
        // -k ignores an earlier login of sudo, which could end before the next command.
        return (await RunAsync("sudo -k -n true", ReadOnlyMemory<byte>.Empty, token)).ExitCode is 0 ? RemoteRights.Sudo : RemoteRights.SudoWithPassword;
    }

    /// <summary>
    ///     Checks the password of <c>sudo</c> with a command that does nothing. Only this one attempt is made, because servers can lock
    ///     an account after several wrong passwords.
    /// </summary>
    internal ValueTask<CommandOutput> CheckSudoPasswordAsync(ReadOnlyMemory<byte> password, CancellationToken token = default) =>
        RunAsync("sudo -k -S -p \"\" true", password, token);

    /// <summary>Runs <see cref="SshdConfigScript" />, which is a constant. The password and all data go through the standard input.</summary>
    /// <param name="rights">How the script gets root rights. Without a value it runs with the rights of the user.</param>
    /// <param name="input">The password line of <c>sudo</c>, if there is one, followed by the input of the script.</param>
    /// <param name="token">A token to cancel the operation.</param>
    internal ValueTask<CommandOutput> RunSshdConfigScriptAsync(RemoteRights? rights, ReadOnlyMemory<byte> input, CancellationToken token = default) =>
        RunAsync(rights is RemoteRights.Sudo or RemoteRights.SudoWithPassword ? SudoSshdConfigCommand : SshdConfigCommand, input, token);

    /// <param name="command">A constant. Never insert a value into it, use <paramref name="input" />.</param>
    /// <param name="input">The standard input.</param>
    /// <param name="token">A token to cancel the operation.</param>
    private async ValueTask<CommandOutput> RunAsync(string command, ReadOnlyMemory<byte> input, CancellationToken token)
    {
        if (!IsConnected) throw new InvalidOperationException("There is no connection to a server.");
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(CommandTimeout);
        using var remote = ClientConnection.CreateCommand(command);
        var execution = remote.ExecuteAsync(timeout.Token);
        try
        {
            await using var stream = remote.CreateInputStream();
            await stream.WriteAsync(input, timeout.Token);
        }
        catch (Exception e) when (e is SshException or IOException or ObjectDisposedException or InvalidOperationException)
        {
            // The command ended before it read everything. Its exit code tells the reason.
        }

        try
        {
            await execution;
        }
        catch (OperationCanceledException e) when (!token.IsCancellationRequested)
        {
            throw new TimeoutException("The server did not finish the command in time.", e);
        }

        return new CommandOutput(remote.ExitStatus ?? -1, remote.Result, remote.Error);
    }

    /// <summary>
    ///     Logs in without SFTP and returns what the server writes before it ends the session, like <c>ssh -T</c>. For servers
    ///     such as GitHub that offer no shell.
    /// </summary>
    /// <returns>The text without control characters, or an empty text if the server does not end the session in time.</returns>
    public async ValueTask<string> GetLoginMessageAsync(CancellationToken token = default)
    {
        await ClientConnection.ConnectAsync(token);
        using var output = new MemoryStream();
        var stopped = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var shell = ClientConnection.CreateShellNoTerminal(Stream.Null, output, output, -1);
        shell.Stopped += (_, _) => stopped.TrySetResult();
        shell.ErrorOccurred += (_, _) => stopped.TrySetResult();
        try
        {
            // Start waits for the answer of the server.
            await Task.Run(shell.Start, token);
            await stopped.Task.WaitAsync(LoginMessageTimeout, token);
        }
        catch (Exception e) when (e is TimeoutException or SshException)
        {
            // The login worked. The message can be missing or the server keeps the session open, for example with a normal shell.
        }

        // Dispose of SSH.NET fails while the session is still open.
        if (!stopped.Task.IsCompleted && shell.IsStarted) shell.Stop();

        var message = Encoding.UTF8.GetString(output.ToArray());
        return string.Concat(message.Where(c => !char.IsControl(c) || c is '\n').Take(MaximumLoginMessageLength)).Trim();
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

    public ValueTask<bool> DisconnectFromServerAsync(CancellationToken token = default)
    {
        try
        {
            FileTransferConnection.Disconnect();
            ClientConnection.Disconnect();
            IsConnected = ClientConnection.IsConnected;
            return ValueTask.FromResult(true);
        }
        catch (Exception)
        {
            return ValueTask.FromResult(false);
        }
    }

    public async ValueTask<KnownHostsFile> GetKnownHostsFromServerAsync(CancellationToken token = default) =>
        KnownHostsFile.Parse((await ReadRemoteFileAsync(SshConfigFiles.Known_Hosts, token)).Text);

    /// <summary>Removes the marked keys from the <c>known_hosts</c> file of the server.</summary>
    public async ValueTask WriteKnownHostsToServerAsync(KnownHostsFile knownHostsFile, CancellationToken token = default)
    {
        if (!knownHostsFile.ChangesMade) return;
        var current = await ReadRemoteFileAsync(SshConfigFiles.Known_Hosts, token);
        await WriteRemoteFileAsync(SshConfigFiles.Known_Hosts, current with { Text = knownHostsFile.ApplyTo(current.Text) }, token);
    }

    /// <summary>Reads the <c>authorized_keys</c> file of the server and updates <see cref="AuthorizedKeyBlobs" />.</summary>
    public async ValueTask<AuthorizedKeysFile> GetAuthorizedKeysFromServerAsync(CancellationToken token = default)
    {
        await _authorizedKeysLock.WaitAsync(token);
        try
        {
            var file = AuthorizedKeysFile.Parse((await ReadRemoteFileAsync(SshConfigFiles.Authorized_Keys, token)).Text);
            AuthorizedKeyBlobs = GetBlobs(file);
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
            var current = await ReadRemoteFileAsync(SshConfigFiles.Authorized_Keys, token);
            var changed = current with { Text = authorizedKeysFile.ApplyTo(current.Text) };
            await WriteRemoteFileAsync(SshConfigFiles.Authorized_Keys, changed, token);
            AuthorizedKeyBlobs = GetBlobs(AuthorizedKeysFile.Parse(changed.Text));
        }
        finally
        {
            _authorizedKeysLock.Release();
        }
    }

    private static FrozenSet<string> GetBlobs(AuthorizedKeysFile file) => file.AuthorizedKeys.Select(key => key.Blob).ToFrozenSet();

    /// <summary>
    ///     Returns the SFTP path of the given file inside the remote user's SSH directory.
    ///     The path is relative to the SFTP working directory, which is the user's home directory
    ///     on both OpenSSH for Unix and OpenSSH for Windows.
    /// </summary>
    private static string GetRemotePath(SshConfigFiles file) =>
        $"{RemoteSshDirectory}/{Enum.GetName(file)!.ToLowerInvariant()}";

    /// <summary>
    ///     Reads the given remote file via SFTP. A missing file yields an empty text.
    /// </summary>
    private async ValueTask<TextContent> ReadRemoteFileAsync(SshConfigFiles file, CancellationToken token)
    {
        if (!IsConnected) throw new InvalidOperationException("There is no connection to a server.");
        var path = GetRemotePath(file);
        if (!await FileTransferConnection.ExistsAsync(path, token)) return TextContent.Read([]);
        using var content = new MemoryStream();
        await FileTransferConnection.DownloadFileAsync(path, content, token);
        return TextContent.Read(content.ToArray());
    }

    /// <summary>
    ///     Replaces the contents of the given remote file via SFTP and keeps its access rights. Missing files and the
    ///     SSH directory are created with owner-only permissions on Unix hosts.
    /// </summary>
    private async ValueTask WriteRemoteFileAsync(SshConfigFiles file, TextContent content, CancellationToken token)
    {
        var path = GetRemotePath(file);
        var isUnix = ServerOs is PlatformID.Unix or PlatformID.MacOSX;

        if (!await FileTransferConnection.ExistsAsync(RemoteSshDirectory, token))
        {
            await FileTransferConnection.CreateDirectoryAsync(RemoteSshDirectory, token);
            if (isUnix) FileTransferConnection.ChangePermissions(RemoteSshDirectory, RemoteSshDirectoryMode);
        }

        // The resolved path, so a symbolic link stays and only its target is replaced.
        var existing = await FileTransferConnection.ExistsAsync(path, token)
            ? await FileTransferConnection.GetAsync(path, token)
            : null;
        var bytes = content.Encoding.GetBytes(content.Text);

        // On Windows a new file would lose the access rights of the old one. A write-protected file must stay unchanged.
        if (existing is not null && isUnix && existing.OwnerCanWrite && await TryReplaceRemoteFileAsync(existing, bytes, token)) return;

        await OverwriteRemoteFileAsync(path, bytes, token);
        if (existing is null && isUnix) FileTransferConnection.ChangePermissions(path, RemoteSshFileMode);
    }

    /// <summary>
    ///     Writes a temporary file and renames it. An interrupted transfer leaves the old file unchanged, which matters because
    ///     an empty <c>authorized_keys</c> locks the user out.
    /// </summary>
    /// <returns>
    ///     <see langword="false" /> if the server does not allow to create or rename files here. The old file is unchanged then.
    /// </returns>
    private async ValueTask<bool> TryReplaceRemoteFileAsync(ISftpFile existing, byte[] bytes, CancellationToken token)
    {
        var temporary = $"{existing.FullName}.{Guid.NewGuid():N}.tmp";
        var renamed = false;
        try
        {
            await using (var remoteFile =
                         await FileTransferConnection.OpenAsync(temporary, FileMode.CreateNew, FileAccess.Write, token))
            {
                await remoteFile.WriteAsync(bytes, token);
            }

            // The new file belongs to the login user. Another owner can only be kept by writing into the old file.
            if ((await FileTransferConnection.GetAttributesAsync(temporary, token)).UserId != existing.UserId) return false;
            FileTransferConnection.ChangePermissions(temporary, GetMode(existing));
            FileTransferConnection.RenameFile(temporary, existing.FullName, true);
            renamed = true;
            return true;
        }
        catch (Exception e) when (e is SftpPermissionDeniedException or NotSupportedException)
        {
            return false;
        }
        finally
        {
            if (!renamed) TryDeleteRemoteFile(temporary);
        }
    }

    /// <summary>
    ///     Writes into the existing file, or creates it, and shortens it only at the end, so it is never empty when the transfer is interrupted.
    /// </summary>
    private async ValueTask OverwriteRemoteFileAsync(string path, byte[] bytes, CancellationToken token)
    {
        await using var remoteFile =
            await FileTransferConnection.OpenAsync(path, FileMode.OpenOrCreate, FileAccess.Write, token);
        await remoteFile.WriteAsync(bytes, token);
        await remoteFile.FlushAsync(token);
        remoteFile.SetLength(bytes.Length);
    }

    private void TryDeleteRemoteFile(string path)
    {
        try
        {
            if (FileTransferConnection.IsConnected && FileTransferConnection.Exists(path)) FileTransferConnection.DeleteFile(path);
        }
        catch (Exception e) when (e is SshException or IOException or ObjectDisposedException)
        {
            // The error of the transfer itself is the one that the user has to see.
        }
    }

    /// <summary>The access rights in the notation of <see cref="SftpClient.ChangePermissions" />.</summary>
    private static short GetMode(ISftpFile file)
    {
        return (short)(100 * Digit(file.OwnerCanRead, file.OwnerCanWrite, file.OwnerCanExecute) +
                       10 * Digit(file.GroupCanRead, file.GroupCanWrite, file.GroupCanExecute) +
                       Digit(file.OthersCanRead, file.OthersCanWrite, file.OthersCanExecute));

        static int Digit(bool read, bool write, bool execute) => (read ? 4 : 0) + (write ? 2 : 0) + (execute ? 1 : 0);
    }

    private async ValueTask<PlatformID> GetServerOsAsync(CancellationToken token = default)
    {
        using var unixCommand = ClientConnection.CreateCommand("uname -s");
        await unixCommand.ExecuteAsync(token);

        if (unixCommand.ExitStatus == 0)
            return PlatformID.Unix;

        using var windowsCommand = ClientConnection.CreateCommand("cmd /c ver");
        await windowsCommand.ExecuteAsync(token);

        if (windowsCommand.ExitStatus == 0 &&
            windowsCommand.Result.Contains("Windows", StringComparison.OrdinalIgnoreCase))
            return PlatformID.Win32NT;

        return PlatformID.Other;
    }
}
