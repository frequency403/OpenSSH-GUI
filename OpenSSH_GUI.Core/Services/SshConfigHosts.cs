using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using OpenSSH_GUI.Core.Extensions;
using OpenSSH_GUI.Core.Lib.Keys;
using OpenSSH_GUI.Core.Lib.Misc;
using OpenSSH_GUI.Core.Lib.ServerKeys;
using OpenSSH_GUI.SshConfig.Models;

namespace OpenSSH_GUI.Core.Services;

/// <summary>The servers of the SSH config and the logins that it describes.</summary>
public sealed class SshConfigHosts(ILogger<SshConfigHosts> logger, IConfiguration configuration, SshKeyManager keyManager)
{
    private const int DefaultPort = 22;

    /// <summary>
    ///     Returns the settings for every name of a <c>Host</c> line. Entries such as <c>Host *</c> do not name a server. The name is
    ///     the only pattern of the result.
    /// </summary>
    public IReadOnlyList<SshHostSettings> GetAll()
    {
        var hosts = Read();
        return [..hosts.Hosts.SelectMany(GetAliases).Distinct().Select(alias => Resolve(hosts, alias))];
    }

    /// <summary>Like <see cref="GetAll" />, but with only the first name of each <c>Host</c> line.</summary>
    public IReadOnlyList<SshHostSettings> GetFirstNames()
    {
        var hosts = Read();
        return [..hosts.Hosts.Select(host => GetAliases(host).FirstOrDefault()).OfType<string>().Distinct().Select(alias => Resolve(hosts, alias))];
    }

    /// <summary>Returns the settings for a name, also if the SSH config does not contain it.</summary>
    public SshHostSettings Resolve(string host) => Resolve(Read(), host);

    /// <summary>Returns the settings for an account that the application has seen. Its name in the SSH config is the only pattern.</summary>
    public SshHostSettings Resolve(ServerKeyRecord account) => GetAll().FirstOrDefault(host => IsAccount(host, account)) ?? Resolve(account.Host);

    /// <summary>Whether the settings lead to the account.</summary>
    public static bool IsAccount(SshHostSettings host, ServerKeyRecord account) =>
        string.Equals(host.HostName, account.Host, StringComparison.OrdinalIgnoreCase) && (host.Port ?? DefaultPort, host.User) == (account.Port, account.User);

    /// <summary>The login with the keys of the settings or, like <c>ssh</c>, with all keys when the host has no key of its own.</summary>
    /// <param name="address">The address of the server.</param>
    /// <param name="username">The account on the server.</param>
    /// <param name="settings">The settings of the server.</param>
    /// <param name="additionalKeys">Keys that the login uses as well, also if the settings name other ones.</param>
    public KeyConnectionCredentials GetKeyCredentials(string address, string username, SshHostSettings settings, params IReadOnlyList<SshKeyFile> additionalKeys)
    {
        var resolvedPaths = (settings.IdentityFiles ?? []).Select(file => file.ResolvePath()).ToHashSet(StringComparer.Ordinal);
        var usesAllKeys = resolvedPaths.Count == 0;
        var ownKeys = keyManager.SshKeys.Where(key => key.KeyFileInfo?.KeyFileSource.AbsolutePath is { } path && resolvedPaths.Contains(path));
        // A server ends the login after a few wrong keys, so the ones that are more likely come first.
        return new KeyConnectionCredentials(address, username, (usesAllKeys ? additionalKeys.Concat(keyManager.SshKeys) : ownKeys.Concat(additionalKeys)).Distinct())
        {
            UsesAgent = usesAllKeys
        };
    }

    /// <summary>The logins at the servers that <c>ProxyJump</c> puts before the host. They always use keys.</summary>
    /// <param name="settings">The settings of the host.</param>
    /// <param name="additionalKeys">See <see cref="GetKeyCredentials" />.</param>
    /// <exception cref="FormatException">A <c>ProxyJump</c> cannot be read, or it leads back to the same server.</exception>
    public IReadOnlyList<ConnectionCredentials> GetJumpHosts(SshHostSettings settings, params IReadOnlyList<SshKeyFile> additionalKeys) =>
    [
        ..Read().GetJumpHosts(settings).Select(jumpHost => GetKeyCredentials(
            $"[{jumpHost.HostName}]:{jumpHost.Port ?? DefaultPort}", jumpHost.User ?? Environment.UserName, jumpHost, additionalKeys))
    ];

    private static IEnumerable<string> GetAliases(SshHostSettings host) => host.Patterns.Where(pattern => pattern.IndexOfAny(['*', '?', '!']) < 0);

    private static SshHostSettings Resolve(SshConfiguration hosts, string host)
    {
        var settings = hosts.Resolve(host);
        return settings with
        {
            User = settings.User ?? Environment.UserName
        };
    }

    private SshConfiguration Read()
    {
        try
        {
            return configuration.GetSection("SshConfig").Get<SshConfiguration>() ?? new SshConfiguration();
        }
        catch (Exception e)
        {
            logger.LogDebug(e, "Config not readable");
            return new SshConfiguration();
        }
    }
}
