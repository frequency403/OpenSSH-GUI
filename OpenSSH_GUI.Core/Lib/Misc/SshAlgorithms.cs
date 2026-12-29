using Renci.SshNet;

namespace OpenSSH_GUI.Core.Lib.Misc;

/// <summary>Limits and orders the algorithms that SSH.NET offers, so that they match the OpenSSH client.</summary>
internal static class SshAlgorithms
{
    private const string RsaKeyType = "ssh-rsa";

    /// <summary>The signatures of an <c>ssh-rsa</c> key. The key type has the same name as the old signature with SHA-1.</summary>
    private static readonly string[] RsaSignatures = ["rsa-sha2-512", "rsa-sha2-256"];

    /// <summary>
    ///     Removes the algorithms that the OpenSSH client no longer offers: key exchange and host key signatures with SHA-1
    ///     and the CBC ciphers.
    /// </summary>
    public static void RemoveOutdated(ConnectionInfo connection)
    {
        RemoveWhere(connection.KeyExchangeAlgorithms, name => name.EndsWith("-sha1", StringComparison.Ordinal));
        RemoveWhere(connection.Encryptions, name => name.EndsWith("-cbc", StringComparison.Ordinal));
        RemoveWhere(connection.HostKeyAlgorithms, name => name.StartsWith(RsaKeyType, StringComparison.Ordinal));
    }

    /// <summary>
    ///     Asks the server for a host key of a known type first. Otherwise a server with several host keys could present one that
    ///     is not in <c>known_hosts</c>, and the comparison with the known key would never happen.
    /// </summary>
    public static void PreferKnownKeyTypes(ConnectionInfo connection, IEnumerable<string> keyTypes)
    {
        var position = 0;
        foreach (var name in keyTypes.SelectMany(type => type == RsaKeyType ? RsaSignatures : [type]).Distinct())
            if (connection.HostKeyAlgorithms.ContainsKey(name))
                connection.HostKeyAlgorithms.SetPosition(name, position++);
    }

    private static void RemoveWhere<T>(IOrderedDictionary<string, T> algorithms, Func<string, bool> isOutdated)
    {
        foreach (var name in algorithms.Keys.Where(isOutdated).ToArray()) algorithms.Remove(name);
    }
}
