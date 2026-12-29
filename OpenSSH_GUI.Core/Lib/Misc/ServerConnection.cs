using System.Reactive.Disposables;
using System.Reactive.Disposables.Fluent;
using System.Reactive.Linq;
using System.Text;
using OpenSSH_GUI.Core.Enums;
using OpenSSH_GUI.Core.Extensions;
using OpenSSH_GUI.Core.Lib.AuthorizedKeys;
using OpenSSH_GUI.Core.Lib.HostKeys;
using OpenSSH_GUI.Core.Lib.KnownHosts;
using ReactiveUI;
using ReactiveUI.SourceGenerators;
using Renci.SshNet;
using Renci.SshNet.Common;

namespace OpenSSH_GUI.Core.Lib.Misc;

public sealed partial class ServerConnection : ReactiveObject, IDisposable
{
    private const string RemoteSshDirectory = ".ssh";

    // SftpClient.ChangePermissions expects the octal digits written as a decimal number (e.g. 700 => rwx------).
    private const short RemoteSshDirectoryMode = 700;

    private const short RemoteSshFileMode = 600;

    private readonly CompositeDisposable _disposables = new();

    [ObservableAsProperty(ReadOnly = true)]
    private string _connectionString = string.Empty;

    [Reactive(SetModifier = AccessModifier.Private)]
    private DateTime _connectionTime = DateTime.Now;

    [Reactive(SetModifier = AccessModifier.Private)]
    private bool _isConnected;

    [ObservableAsProperty(ReadOnly = true)]
    private string _lineSeparator = string.Empty;

    [Reactive(SetModifier = AccessModifier.Private)]
    private PlatformID _serverOs = PlatformID.Other;

    private ServerConnection(ConnectionCredentials? credentials = null,
        Func<HostKeyInfo, bool>? hostKeyValidator = null)
    {
        ConnectionCredentials = credentials ?? ConnectionCredentials.Empty;
        var connectionInfo = ConnectionCredentials.GetConnectionInfo();
        ClientConnection = new SshClient(connectionInfo)
        {
            KeepAliveInterval = TimeSpan.FromSeconds(10)
        };
        FileTransferConnection = new SftpClient(connectionInfo);

        // Without a validator every host key would be accepted - reject unless explicitly verified.
        hostKeyValidator ??= _ => false;
        EventHandler<HostKeyEventArgs> onHostKeyReceived = (_, args) =>
            args.CanTrust = hostKeyValidator(
                new HostKeyInfo(ConnectionCredentials.Hostname, ConnectionCredentials.Port, args.HostKey));
        ClientConnection.HostKeyReceived += onHostKeyReceived;
        FileTransferConnection.HostKeyReceived += onHostKeyReceived;

        _connectionStringHelper = this.WhenAnyValue(obj => obj.IsConnected)
            .Select(c => c ? $"{ConnectionCredentials.Username}@{ConnectionCredentials.Hostname}" : string.Empty)
            .ToProperty(this, obj => obj.ConnectionString)
            .DisposeWith(_disposables);

        _lineSeparatorHelper = this.WhenAnyValue(obj => obj.ServerOs)
            .Select(e => e.GetLineSeparator())
            .ToProperty(this, obj => obj.LineSeparator)
            .DisposeWith(_disposables);
    }

    public static ServerConnection Empty { get; } = new();

    private ConnectionCredentials ConnectionCredentials
    {
        get;
        init => this.RaiseAndSetIfChanged(ref field, value);
    }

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
        _disposables.Dispose();
        FileTransferConnection.Dispose();
        ClientConnection.Dispose();
    }

    /// <summary>
    ///     Creates a connection for the given credentials.
    /// </summary>
    /// <param name="credentials">The credentials used to authenticate.</param>
    /// <param name="hostKeyValidator">
    ///     Decides whether the host key presented by the server is trusted. The connection is aborted
    ///     during the key exchange when it returns <c>false</c>.
    /// </param>
    public static ServerConnection WithCredentials(ConnectionCredentials credentials,
        Func<HostKeyInfo, bool> hostKeyValidator) => new(credentials, hostKeyValidator);

    public async ValueTask<bool> ConnectToServerAsync(CancellationToken token = default)
    {
        await ClientConnection.ConnectAsync(token);
        if (ClientConnection.IsConnected)
            await FileTransferConnection.ConnectAsync(token);
        IsConnected = ClientConnection.IsConnected && FileTransferConnection.IsConnected;
        if (!IsConnected) return ServerOs != PlatformID.Other && IsConnected;
        ServerOs = await GetServerOsAsync(token);
        ConnectionTime = DateTime.Now;
        return ServerOs != PlatformID.Other && IsConnected;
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
        KnownHostsFile.Parse(await ReadRemoteFileAsync(SshConfigFiles.Known_Hosts, token));

    /// <summary>Removes the marked keys from the <c>known_hosts</c> file of the server.</summary>
    public async ValueTask WriteKnownHostsToServerAsync(KnownHostsFile knownHostsFile, CancellationToken token = default)
    {
        if (!knownHostsFile.ChangesMade) return;
        var current = await ReadRemoteFileAsync(SshConfigFiles.Known_Hosts, token);
        await WriteRemoteFileAsync(SshConfigFiles.Known_Hosts, knownHostsFile.ApplyTo(current), token);
    }

    public async ValueTask<AuthorizedKeysFile> GetAuthorizedKeysFromServerAsync(CancellationToken token = default) =>
        AuthorizedKeysFile.Parse(await ReadRemoteFileAsync(SshConfigFiles.Authorized_Keys, token));

    /// <summary>Applies the changes to the <c>authorized_keys</c> file of the server.</summary>
    public async ValueTask WriteAuthorizedKeysChangesToServerAsync(AuthorizedKeysFile authorizedKeysFile,
        CancellationToken token = default)
    {
        if (!authorizedKeysFile.ChangesMade) return;
        var current = await ReadRemoteFileAsync(SshConfigFiles.Authorized_Keys, token);
        await WriteRemoteFileAsync(SshConfigFiles.Authorized_Keys, authorizedKeysFile.ApplyTo(current), token);
    }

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
    private async ValueTask<string> ReadRemoteFileAsync(SshConfigFiles file, CancellationToken token)
    {
        if (!IsConnected) throw new InvalidOperationException("There is no connection to a server.");
        var path = GetRemotePath(file);
        if (!await FileTransferConnection.ExistsAsync(path, token)) return string.Empty;
        using var content = new MemoryStream();
        await FileTransferConnection.DownloadFileAsync(path, content, token);
        return Encoding.UTF8.GetString(content.ToArray());
    }

    /// <summary>
    ///     Replaces the contents of the given remote file via SFTP. Missing files and the
    ///     SSH directory are created with owner-only permissions on Unix hosts.
    /// </summary>
    private async ValueTask WriteRemoteFileAsync(SshConfigFiles file, string content, CancellationToken token)
    {
        var path = GetRemotePath(file);
        var isUnix = ServerOs is PlatformID.Unix or PlatformID.MacOSX;

        if (!await FileTransferConnection.ExistsAsync(RemoteSshDirectory, token))
        {
            await FileTransferConnection.CreateDirectoryAsync(RemoteSshDirectory, token);
            if (isUnix) FileTransferConnection.ChangePermissions(RemoteSshDirectory, RemoteSshDirectoryMode);
        }

        var isNewFile = !await FileTransferConnection.ExistsAsync(path, token);

        await using (var remoteFile =
                     await FileTransferConnection.OpenAsync(path, FileMode.Create, FileAccess.Write, token))
        {
            var bytes = new UTF8Encoding(false).GetBytes(content);
            await remoteFile.WriteAsync(bytes, token);
        }

        if (isNewFile && isUnix) FileTransferConnection.ChangePermissions(path, RemoteSshFileMode);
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
