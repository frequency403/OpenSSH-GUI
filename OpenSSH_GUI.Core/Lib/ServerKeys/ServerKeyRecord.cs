using System.Text.Json.Serialization;
using OpenSSH_GUI.Core.Lib.HostKeys;

namespace OpenSSH_GUI.Core.Lib.ServerKeys;

/// <summary>
///     The keys that were in the <c>authorized_keys</c> file of an account on a server when it was read or saved the last time.
///     The file can have changed since then.
/// </summary>
/// <param name="Host">The host name or address that the user connected to, in lower case.</param>
/// <param name="Port">The port of the server.</param>
/// <param name="User">The account on the server.</param>
/// <param name="SeenAt">When the file was read or saved.</param>
/// <param name="Keys">All keys of the file, also those without a key file on this computer.</param>
public sealed record ServerKeyRecord(string Host, int Port, string User, DateTimeOffset SeenAt, IReadOnlyList<ServerKey> Keys)
{
    /// <summary>The account and the server for display, for example <c>root@nas</c> or <c>root@[nas]:2222</c>.</summary>
    [JsonIgnore]
    public string Name => $"{User}@{HostKeyInfo.GetKnownHostsName(Host, Port)}";

    /// <summary>Whether the file contained the key.</summary>
    /// <param name="fingerprint">The SHA-256 fingerprint without the prefix, as in the key list.</param>
    public bool Contains(string fingerprint) => fingerprint.Length > 0 && Keys.Any(key => key.Fingerprint == fingerprint);

    /// <summary>Whether both records describe the same account on the same server.</summary>
    public bool IsSameAccount(ServerKeyRecord other) => (Host, Port, User) == (other.Host, other.Port, other.User);
}

/// <summary>A public key on a server.</summary>
/// <param name="Fingerprint">The SHA-256 fingerprint without the prefix.</param>
/// <param name="KeyType">The key type for display.</param>
/// <param name="Comment">The comment, which can be empty.</param>
public sealed record ServerKey(string Fingerprint, string KeyType, string Comment);
