using OpenSSH_GUI.Core.Enums;
using OpenSSH_GUI.Core.Extensions;
using Renci.SshNet;
using Renci.SshNet.Common;
using Renci.SshNet.Sftp;

namespace OpenSSH_GUI.Core.Lib.Misc;

/// <summary>
///     Reads and writes the files in <c>~/.ssh</c> of the server. All remote file access goes over SFTP, so that no command line is
///     built from paths or contents.
/// </summary>
internal sealed class RemoteSshDirectory(SftpClient client)
{
    private const string DirectoryName = ".ssh";

    // SftpClient.ChangePermissions expects the octal digits written as a decimal number (e.g. 700 => rwx------).
    private const short DirectoryMode = 700;

    private const short FileAccessMode = 600;

    /// <summary>
    ///     Returns the SFTP path of the given file inside the remote user's SSH directory.
    ///     The path is relative to the SFTP working directory, which is the user's home directory
    ///     on both OpenSSH for Unix and OpenSSH for Windows.
    /// </summary>
    private static string GetRemotePath(SshConfigFiles file) =>
        $"{DirectoryName}/{Enum.GetName(file)!.ToLowerInvariant()}";

    /// <summary>
    ///     Reads the given remote file via SFTP. A missing file yields an empty text.
    /// </summary>
    public async ValueTask<TextContent> ReadAsync(SshConfigFiles file, CancellationToken token)
    {
        var path = GetRemotePath(file);
        if (!await client.ExistsAsync(path, token)) return TextContent.Read([]);
        using var content = new MemoryStream();
        await client.DownloadFileAsync(path, content, token);
        return TextContent.Read(content.ToArray());
    }

    /// <summary>
    ///     Replaces the contents of the given remote file via SFTP and keeps its access rights. Missing files and the
    ///     SSH directory are created with owner-only permissions on Unix hosts.
    /// </summary>
    public async ValueTask WriteAsync(SshConfigFiles file, TextContent content, bool isUnix, CancellationToken token)
    {
        var path = GetRemotePath(file);

        if (!await client.ExistsAsync(DirectoryName, token))
        {
            await client.CreateDirectoryAsync(DirectoryName, token);
            if (isUnix) client.ChangePermissions(DirectoryName, DirectoryMode);
        }

        // The resolved path, so a symbolic link stays and only its target is replaced.
        var existing = await client.ExistsAsync(path, token)
            ? await client.GetAsync(path, token)
            : null;
        var bytes = content.Encoding.GetBytes(content.Text);

        // On Windows a new file would lose the access rights of the old one. A write-protected file must stay unchanged.
        if (existing is not null && isUnix && existing.OwnerCanWrite && await TryReplaceAsync(existing, bytes, token)) return;

        await OverwriteAsync(path, bytes, token);
        if (existing is null && isUnix) client.ChangePermissions(path, FileAccessMode);
    }

    /// <summary>
    ///     Writes a temporary file and renames it. An interrupted transfer leaves the old file unchanged, which matters because
    ///     an empty <c>authorized_keys</c> locks the user out.
    /// </summary>
    /// <returns>
    ///     <see langword="false" /> if the server does not allow to create or rename files here. The old file is unchanged then.
    /// </returns>
    private async ValueTask<bool> TryReplaceAsync(ISftpFile existing, byte[] bytes, CancellationToken token)
    {
        var temporary = $"{existing.FullName}.{Guid.NewGuid():N}.tmp";
        var renamed = false;
        try
        {
            await using (var remoteFile =
                         await client.OpenAsync(temporary, FileMode.CreateNew, FileAccess.Write, token))
            {
                await remoteFile.WriteAsync(bytes, token);
            }

            // The new file belongs to the login user. Another owner can only be kept by writing into the old file.
            if ((await client.GetAttributesAsync(temporary, token)).UserId != existing.UserId) return false;
            client.ChangePermissions(temporary, GetMode(existing));
            client.RenameFile(temporary, existing.FullName, true);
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
    private async ValueTask OverwriteAsync(string path, byte[] bytes, CancellationToken token)
    {
        await using var remoteFile =
            await client.OpenAsync(path, FileMode.OpenOrCreate, FileAccess.Write, token);
        await remoteFile.WriteAsync(bytes, token);
        await remoteFile.FlushAsync(token);
        remoteFile.SetLength(bytes.Length);
    }

    private void TryDeleteRemoteFile(string path)
    {
        try
        {
            if (client.IsConnected && client.Exists(path)) client.DeleteFile(path);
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
}
