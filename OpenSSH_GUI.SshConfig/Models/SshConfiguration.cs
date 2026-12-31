using OpenSSH_GUI.SshConfig.Parsers;

namespace OpenSSH_GUI.SshConfig.Models;

/// <summary>
///     Represents the complete SSH configuration as a bindable object.
/// </summary>
public sealed class SshConfiguration
{
    private const int DefaultPort = 22;

    /// <summary>
    ///     Gets or sets the global SSH settings.
    /// </summary>
    public SshHostSettings Global { get; set; } = new();

    /// <summary>
    ///     Gets or sets the list of host-specific SSH settings.
    /// </summary>
    public List<SshHostSettings> Hosts { get; set; } = [];

    /// <summary>
    ///     Gets or sets all blocks (Host and Match) in document order.
    /// </summary>
    public List<SshHostSettings> Blocks { get; set; } = [];

    /// <summary>
    ///     Collects the settings of a host like <c>ssh</c>: from the global part and from every matching <c>Host</c> block, the
    ///     first value wins, and all <c>IdentityFile</c> lines count. <c>Match</c> blocks are not evaluated.
    /// </summary>
    /// <param name="host">The name as it is given to <c>ssh</c>, so an alias or a host name.</param>
    /// <returns>The settings with a <see cref="SshHostSettings.HostName" />.</returns>
    public SshHostSettings Resolve(string host)
    {
        SshHostSettings[] sources = [Global, ..Hosts.Where(block => SshWildcardMatcher.Matches(host, block.Patterns))];
        return new SshHostSettings(
            [host],
            sources.Select(source => source.HostName).FirstOrDefault(name => name is not null)?.Replace("%h", host) ?? host,
            sources.Select(source => source.User).FirstOrDefault(user => user is not null),
            sources.Select(source => source.Port).FirstOrDefault(port => port is not null),
            [..sources.SelectMany(source => source.IdentityFiles ?? [])],
            sources.Select(source => source.ProxyJump).FirstOrDefault(jump => jump is not null));
    }

    /// <summary>
    ///     Returns the servers that <c>ProxyJump</c> puts before the host, in the order in which they are passed. As with
    ///     <c>ssh</c>, only the first one can have a <c>ProxyJump</c> of its own.
    /// </summary>
    /// <param name="host">The result of <see cref="Resolve" />.</param>
    /// <exception cref="FormatException">A <c>ProxyJump</c> cannot be read, or it leads back to the same server.</exception>
    public IReadOnlyList<SshHostSettings> GetJumpHosts(SshHostSettings host)
    {
        var route = new List<SshHostSettings>();
        for (var first = host; ReadProxyJump(first.ProxyJump) is { Length: > 0 } jumps; first = route[0])
        {
            // The ProxyJump of "Host *" also applies to the jump host itself. ssh ends with "jumphost loop" then.
            if (route.Prepend(host).Any(known => IsSameServer(known, jumps[0])))
                throw new FormatException(
                    $"The ProxyJump in the SSH config leads back to {jumps[0].HostName}. Add \"ProxyJump none\" to this host.");
            route.InsertRange(0, jumps);
        }

        return route;
    }

    private SshHostSettings[] ReadProxyJump(string? value) =>
        string.IsNullOrWhiteSpace(value) || value.Equals("none", StringComparison.OrdinalIgnoreCase)
            ? []
            : [..value.Split(',').Select(ReadJumpHost)];

    /// <summary>Reads <c>[user@]host[:port]</c> or the same as an <c>ssh://</c> address.</summary>
    private SshHostSettings ReadJumpHost(string value)
    {
        const string scheme = "ssh://";
        var address = value.Trim();
        if (address.StartsWith(scheme, StringComparison.OrdinalIgnoreCase)) address = address[scheme.Length..].TrimEnd('/');

        var at = address.LastIndexOf('@');
        var user = at < 0 ? null : address[..at];
        address = address[(at + 1)..];

        // An IPv6 address needs brackets when a port follows.
        int? port = null;
        var colon = address.LastIndexOf(':');
        if (colon > 0 && (address[colon - 1] == ']' || address.IndexOf(':') == colon))
        {
            port = ushort.TryParse(address.AsSpan(colon + 1), out var number) && number > 0
                ? number
                : throw new FormatException($"The ProxyJump \"{value}\" has an invalid port.");
            address = address[..colon];
        }

        address = address.Trim('[', ']');
        if (address.Length == 0 || user?.Length == 0) throw new FormatException($"The ProxyJump \"{value}\" is invalid.");

        var settings = Resolve(address);
        return settings with
        {
            User = user ?? settings.User,
            Port = port ?? settings.Port
        };
    }

    private static bool IsSameServer(SshHostSettings one, SshHostSettings other) =>
        string.Equals(one.HostName, other.HostName, StringComparison.OrdinalIgnoreCase) &&
        (one.Port ?? DefaultPort) == (other.Port ?? DefaultPort) &&
        string.Equals(one.User, other.User, StringComparison.Ordinal);
}