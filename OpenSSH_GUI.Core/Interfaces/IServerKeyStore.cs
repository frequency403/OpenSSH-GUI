using OpenSSH_GUI.Core.Lib.ServerKeys;

namespace OpenSSH_GUI.Core.Interfaces;

/// <summary>
///     Remembers which keys the servers have, so that the application knows it without a connection. The information stays on
///     this computer and contains no private keys. It is as old as <see cref="ServerKeyRecord.SeenAt" />: read
///     <c>authorized_keys</c> again before you change something on a server.
/// </summary>
public interface IServerKeyStore
{
    /// <summary>Returns all known accounts, sorted by name.</summary>
    ValueTask<IReadOnlyList<ServerKeyRecord>> GetAllAsync(CancellationToken token = default);

    /// <summary>Saves what was read from a server, and replaces the older record of the same account.</summary>
    ValueTask SaveAsync(ServerKeyRecord record, CancellationToken token = default);

    /// <summary>Saves the result of a login test at a Git host. What is known about its other keys stays.</summary>
    /// <param name="login">The account with the tested key.</param>
    /// <param name="accepted">Whether the Git host accepted the key. Otherwise the key is removed from the record.</param>
    /// <param name="token">A token to cancel the operation.</param>
    ValueTask SaveLoginTestAsync(ServerKeyRecord login, bool accepted, CancellationToken token = default);

    /// <summary>Forgets an account. Nothing changes on the server.</summary>
    ValueTask RemoveAsync(ServerKeyRecord record, CancellationToken token = default);
}
