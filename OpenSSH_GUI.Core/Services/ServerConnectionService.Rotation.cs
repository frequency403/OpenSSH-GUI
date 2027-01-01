using Microsoft.Extensions.Logging;
using OpenSSH_GUI.Core.Lib.HostKeys;
using OpenSSH_GUI.Core.Lib.Keys;
using OpenSSH_GUI.Core.Lib.Misc;
using Renci.SshNet.Common;

namespace OpenSSH_GUI.Core.Services;

/// <summary>
///     Replaces a key on a server in two steps. Each step uses a connection of its own, <see cref="ServerConnection" /> stays as it
///     is. The old key is only removed by a connection that logged in with the new one, so nobody can be locked out.
/// </summary>
public sealed partial class ServerConnectionService
{
    /// <summary>
    ///     Adds the new key to <c>authorized_keys</c>, with the options of the old one, and logs in with it to test it. The old
    ///     key stays.
    /// </summary>
    /// <param name="login">The login for this step. It can use the old key.</param>
    /// <param name="oldKey">The key to replace.</param>
    /// <param name="newKey">The unlocked key that replaces it.</param>
    /// <param name="token">A token to cancel the operation. It does not interrupt the change of the file.</param>
    /// <exception cref="HostKeyVerificationException">The host key is not trusted.</exception>
    public async ValueTask<KeyReplacement> AddReplacementKeyAsync(ConnectionCredentials login, SshKeyFile oldKey, SshKeyFile newKey, CancellationToken token = default)
    {
        ThrowIfSameKey(oldKey, newKey);
        using var server = await ConnectSeparatelyAsync(login, token);
        var authorizedKeys = await server.GetAuthorizedKeysFromServerAsync(token);
        if (!authorizedKeys.AddReplacement(oldKey.AuthorizedKey, newKey.AuthorizedKey))
            return new KeyReplacement(false, server.ServerOs, await TestLoginAsync(server.ConnectionCredentials, oldKey, server.JumpHost, token));
        token.ThrowIfCancellationRequested();
        await server.WriteAuthorizedKeysChangesToServerAsync(authorizedKeys, CancellationToken.None);
        return new KeyReplacement(true, server.ServerOs, await TestLoginAsync(server.ConnectionCredentials, newKey, server.JumpHost, token));
    }

    /// <summary>
    ///     Logs in with the new key and removes the old one from <c>authorized_keys</c>. While this connection is still open, it logs
    ///     in once more, and a failure restores the old key.
    /// </summary>
    /// <param name="login">The account on the server. Only the new key is used for the login.</param>
    /// <param name="oldKey">The key to remove.</param>
    /// <param name="newKey">The unlocked key that replaces it.</param>
    /// <param name="token">A token to cancel the operation. After the first change it has no effect.</param>
    /// <exception cref="SshAuthenticationException">The server does not accept the new key. Nothing was changed.</exception>
    /// <exception cref="HostKeyVerificationException">The host key is not trusted. Nothing was changed.</exception>
    public async ValueTask<KeyRemoval> RemoveReplacedKeyAsync(ConnectionCredentials login, SshKeyFile oldKey, SshKeyFile newKey, CancellationToken token = default)
    {
        ThrowIfSameKey(oldKey, newKey);
        var onlyNewKey = new KeyConnectionCredentials($"[{login.Hostname}]:{login.Port}", login.Username, newKey)
        {
            JumpHosts = login.JumpHosts
        };
        using var server = await ConnectSeparatelyAsync(onlyNewKey, token);
        var authorizedKeys = await server.GetAuthorizedKeysFromServerAsync(token);
        var removed = authorizedKeys.MarkForDeletion(oldKey.AuthorizedKey);
        if (removed.Count == 0) return await CheckOldKeyAsync();
        token.ThrowIfCancellationRequested();

        var isSafe = false;
        try
        {
            await server.WriteAuthorizedKeysChangesToServerAsync(authorizedKeys, CancellationToken.None);
            isSafe = await TestLoginAsync(onlyNewKey, newKey, server.JumpHost, CancellationToken.None);
            return isSafe ? await CheckOldKeyAsync() : KeyRemoval.Restored;
        }
        finally
        {
            if (!isSafe)
            {
                _logger.LogWarning("The replaced key is restored, because the login could not be confirmed after its removal");
                // The connection that wrote the file is still logged in.
                var current = await server.GetAuthorizedKeysFromServerAsync(CancellationToken.None);
                current.Restore(removed.Where(entry => current.AuthorizedKeys.All(existing => existing.Line != entry.Line)));
                await server.WriteAuthorizedKeysChangesToServerAsync(current, CancellationToken.None);
            }
        }

        async Task<KeyRemoval> CheckOldKeyAsync() =>
            await TestLoginAsync(onlyNewKey, oldKey, server.JumpHost, CancellationToken.None) ? KeyRemoval.StillAccepted : KeyRemoval.Removed;
    }

    private static void ThrowIfSameKey(SshKeyFile oldKey, SshKeyFile newKey)
    {
        if (oldKey.AuthorizedKey.Blob == newKey.AuthorizedKey.Blob) throw new ArgumentException("Both files contain the same key.", nameof(newKey));
    }

    private async ValueTask<ServerConnection> ConnectSeparatelyAsync(ConnectionCredentials login, CancellationToken token)
    {
        var (connection, usable) = await ConnectWithPromptAsync(login, (connection, timeout) => connection.ConnectToServerAsync(timeout), token);
        if (!usable)
        {
            connection.Dispose();
            throw new SshConnectionException("The server offers neither a shell of Unix or Windows nor SFTP.");
        }

        connection.AuthorizedKeysSeen = keys => RememberAuthorizedKeysAsync(login, keys);
        return connection;
    }
}
