using OpenSSH_GUI.Core.Lib.Keys;
using Renci.SshNet;

namespace OpenSSH_GUI.Core.Lib.Misc;

/// <summary>
///     Represents the base class for connection credentials.
/// </summary>
public abstract class ConnectionCredentials
{
    private const string Placeholder = "123";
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

    internal static ConnectionCredentials Empty { get; } =
        new PasswordConnectionCredentials(Placeholder, Placeholder, Placeholder);

    /// <summary>
    ///     Represents the hostname of a server.
    ///     This property is used in classes related to connection credentials and server settings.
    /// </summary>
    public string Hostname { get; }

    /// <summary>
    ///     Represents the port number used for establishing an SSH connection.
    /// </summary>
    public int Port { get; }

    /// <summary>
    ///     Represents the username property of a connection credentials.
    /// </summary>
    public string Username { get; }

    /// <summary>The keys that the login uses. Empty for a login with a password.</summary>
    public virtual IReadOnlyList<SshKeyFile> Keys => [];

    /// <summary>
    ///     Retrieves the connection information based on the provided credentials.
    /// </summary>
    /// <returns>
    ///     The <see cref="ConnectionInfo" /> object representing the SSH connection information.
    /// </returns>
    public virtual ConnectionInfo GetConnectionInfo() => AddAuthenticationMethods(new NoneAuthenticationMethod(Username));

    protected ConnectionInfo AddAuthenticationMethods(params AuthenticationMethod[] methods) => new(Hostname, Port, Username, methods);

    /// <summary>Creates the method for public key authentication. Keys that are still locked are left out.</summary>
    protected AuthenticationMethod CreateKeyMethod(IEnumerable<SshKeyFile> keys)
    {
        IPrivateKeySource[] unlocked = [..keys.Select(key => key.PrivateKeyFile).OfType<PrivateKeyFile>()];
        return unlocked.Length > 0
            ? new PrivateKeyAuthenticationMethod(Username, unlocked)
            : throw new InvalidOperationException("There is no unlocked key for this connection.");
    }
}

/// <summary>
///     Represents the credentials for a key-based connection to a server.
/// </summary>
public class KeyConnectionCredentials(string hostname, string username, SshKeyFile? key)
    : ConnectionCredentials(hostname, username)
{
    /// <inheritdoc />
    public override IReadOnlyList<SshKeyFile> Keys { get; } = key is null ? [] : [key];

    /// <summary>
    ///     Retrieves the connection information based on the provided credentials.
    /// </summary>
    /// <returns>
    ///     The <see cref="ConnectionInfo" /> object representing the SSH connection information.
    /// </returns>
    public override ConnectionInfo GetConnectionInfo() => AddAuthenticationMethods(CreateKeyMethod(Keys));
}

public class MultiKeyConnectionCredentials(string hostname, string username, IEnumerable<SshKeyFile>? keys)
    : ConnectionCredentials(hostname, username)
{
    /// <inheritdoc />
    public override IReadOnlyList<SshKeyFile> Keys { get; } = [..keys ?? []];

    /// <summary>
    ///     Retrieves the connection information for establishing an SSH connection.
    /// </summary>
    /// <returns>
    ///     The <see cref="ConnectionInfo" /> object representing the SSH connection information.
    /// </returns>
    public override ConnectionInfo GetConnectionInfo() => AddAuthenticationMethods(CreateKeyMethod(Keys));
}

public class PasswordConnectionCredentials(
    string hostname,
    string username,
    string password)
    : ConnectionCredentials(hostname, username)
{
    /// <summary>
    ///     Retrieves the connection information based on the provided credentials.
    /// </summary>
    /// <returns>The <see cref="ConnectionInfo" /> object representing the SSH connection information.</returns>
    public override ConnectionInfo GetConnectionInfo() => AddAuthenticationMethods(new PasswordAuthenticationMethod(Username, password));
}