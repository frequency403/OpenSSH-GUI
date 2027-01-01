using System.Net;
using OpenSSH_GUI.Core.Lib.Agent;
using OpenSSH_GUI.Core.Lib.Keys;
using Renci.SshNet;

namespace OpenSSH_GUI.Core.Lib.Misc;

/// <summary>
///     Represents the base class for connection credentials.
/// </summary>
public closed class ConnectionCredentials
{
    private const int DefaultPort = 22;

    /// <summary>
    ///     Represents the base class for connection credentials.
    /// </summary>
    protected ConnectionCredentials(string hostname, string username)
    {
        (Hostname, Port) = ParseAddress(hostname);
        Username = username;
    }

    /// <summary>
    ///     Splits <c>host</c>, <c>host:port</c> or <c>[host]:port</c>. An IPv6 address needs the brackets only with a port.
    /// </summary>
    private static (string Host, int Port) ParseAddress(string address)
    {
        address = address.Trim();
        var separator = address.LastIndexOf(':');
        var hasPort = separator > 0 && (address[separator - 1] == ']' || address.IndexOf(':') == separator);
        if (!hasPort) return (address.Trim('[', ']'), DefaultPort);
        return int.TryParse(address.AsSpan(separator + 1), out var port) && port is > 0 and <= ushort.MaxValue
            ? (address[..separator].Trim('[', ']'), port)
            : throw new ArgumentException($"{address[(separator + 1)..]} is not a valid port.", nameof(address));
    }

    /// <summary>
    ///     Represents the hostname of a server.
    ///     This property is used in classes related to connection credentials and server settings.
    /// </summary>
    public string Hostname { get; }

    /// <summary>
    ///     Represents the port number used for establishing an SSH connection.
    /// </summary>
    public int Port { get; private set; }

    /// <summary>
    ///     Represents the username property of a connection credentials.
    /// </summary>
    public string Username { get; }

    /// <summary>
    ///     The servers between this computer and the server, in the order in which they are passed. Their own
    ///     <see cref="JumpHosts" /> are not used.
    /// </summary>
    public IReadOnlyList<ConnectionCredentials> JumpHosts { get; set; } = [];

    /// <summary>The keys that the login uses. Empty for a login with a password.</summary>
    public virtual IReadOnlyList<SshKeyFile> Keys => [];

    /// <summary>Whether the login also uses the keys that only the SSH agent holds, for example those of a smart card.</summary>
    public bool UsesAgent { get; init; }

    /// <summary>The keys that the login uses through the SSH agent, because the application has no private key for them.</summary>
    public IReadOnlyList<SshAgentIdentity> AgentKeys { get; internal set; } = [];

    /// <summary>Returns the same credentials for another port of the server.</summary>
    internal ConnectionCredentials WithPort(int port)
    {
        var result = (ConnectionCredentials)MemberwiseClone();
        result.Port = port;
        return result;
    }

    /// <summary>
    ///     Retrieves the connection information based on the provided credentials.
    /// </summary>
    /// <param name="tunnelPort">The local port that a jump host forwards to the server. Without it the connection is direct.</param>
    /// <returns>
    ///     The <see cref="ConnectionInfo" /> object representing the SSH connection information.
    /// </returns>
    public ConnectionInfo GetConnectionInfo(int? tunnelPort = null) => tunnelPort is { } port
        ? new ConnectionInfo(IPAddress.Loopback.ToString(), port, Username, CreateAuthenticationMethod())
        : new ConnectionInfo(Hostname, Port, Username, CreateAuthenticationMethod());

    /// <summary>Creates the method that proves the identity of the user to the server.</summary>
    protected abstract AuthenticationMethod CreateAuthenticationMethod();

    /// <summary>Creates the method for public key authentication. Keys that are still locked are left out.</summary>
    protected AuthenticationMethod CreateKeyMethod(IEnumerable<SshKeyFile> keys)
    {
        // SSH.NET asks the server about each key before it signs, so a device is only used for a key that the server knows.
        IPrivateKeySource[] unlocked =
        [
            ..keys.Select(key => key.PrivateKeyFile).OfType<PrivateKeyFile>(),
            ..AgentKeys.Select(key => key.Source).OfType<IPrivateKeySource>()
        ];
        return unlocked.Length > 0
            ? new PrivateKeyAuthenticationMethod(Username, unlocked)
            : throw new InvalidOperationException("There is no unlocked key for this connection.");
    }
}

/// <summary>The login with one or more keys. The server accepts any of them.</summary>
public sealed class KeyConnectionCredentials(string hostname, string username, params IEnumerable<SshKeyFile> keys)
    : ConnectionCredentials(hostname, username)
{
    /// <inheritdoc />
    public override IReadOnlyList<SshKeyFile> Keys { get; } = [..keys];

    /// <inheritdoc />
    protected override AuthenticationMethod CreateAuthenticationMethod() => CreateKeyMethod(Keys);
}

/// <summary>The login with a password.</summary>
public sealed class PasswordConnectionCredentials(string hostname, string username, string password)
    : ConnectionCredentials(hostname, username)
{
    /// <inheritdoc />
    protected override AuthenticationMethod CreateAuthenticationMethod() => new PasswordAuthenticationMethod(Username, password);
}
