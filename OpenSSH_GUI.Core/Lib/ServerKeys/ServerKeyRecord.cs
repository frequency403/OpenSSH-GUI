using System.Text.Json.Serialization;
using OpenSSH_GUI.Core.Lib.HostKeys;

namespace OpenSSH_GUI.Core.Lib.ServerKeys;

/// <summary>
///     The keys that an account on a server had: those of its <c>authorized_keys</c> file when it was read or saved the last time,
///     or those that a Git host accepted in a login test. This can have changed since then.
/// </summary>
/// <param name="Host">The host name or address that the user connected to, in lower case.</param>
/// <param name="Port">The port of the server.</param>
/// <param name="User">The account on the server.</param>
/// <param name="SeenAt">When the file was read or saved, or when the Git host accepted a key the last time.</param>
/// <param name="Keys">All keys of the file, also those without a key file on this computer. For a Git host only the tested keys.</param>
/// <param name="IsGitHost">Whether this is a Git host. It has no <c>authorized_keys</c> file, and its keys can belong to several accounts.</param>
public sealed record ServerKeyRecord(string Host, int Port, string User, DateTimeOffset SeenAt, IReadOnlyList<ServerKey> Keys, bool IsGitHost = false)
{
    /// <summary>The account and the server for display, for example <c>root@nas</c> or <c>root@[nas]:2222</c>.</summary>
    [JsonIgnore]
    public string Name => $"{User}@{HostKeyInfo.GetKnownHostsName(Host, Port)}";

    /// <summary>Whether the account had the key.</summary>
    /// <param name="fingerprint">The SHA-256 fingerprint without the prefix, as in the key list.</param>
    public bool Contains(string fingerprint) => GetSeenAt(fingerprint) is not null;

    /// <summary>Returns when the account had the key, or <see langword="null" /> if it did not have it.</summary>
    /// <param name="fingerprint">The SHA-256 fingerprint without the prefix, as in the key list.</param>
    public DateTimeOffset? GetSeenAt(string fingerprint) =>
        fingerprint.Length > 0 && Keys.FirstOrDefault(key => key.Fingerprint == fingerprint) is { } found ? found.SeenAt ?? SeenAt : null;

    /// <summary>Whether both records describe the same account on the same server.</summary>
    public bool IsSameAccount(ServerKeyRecord other) => (Host, Port, User, IsGitHost) == (other.Host, other.Port, other.User, other.IsGitHost);
}

/// <summary>A public key on a server.</summary>
/// <param name="Fingerprint">The SHA-256 fingerprint without the prefix.</param>
/// <param name="KeyType">The key type for display.</param>
/// <param name="Comment">The comment, which can be empty.</param>
/// <param name="SeenAt">When a Git host accepted the key. Otherwise the time of the record applies.</param>
public sealed record ServerKey(string Fingerprint, string KeyType, string Comment, DateTimeOffset? SeenAt = null);
