using Microsoft.Extensions.Configuration;
using OpenSSH_GUI.SshConfig.Models;

namespace OpenSSH_GUI.Extensions;

public static class ConfigurationExtensions
{
    extension(IConfiguration configuration)
    {
        /// <summary>The servers of the ssh_config file, with the values that ssh uses when they are missing.</summary>
        internal IEnumerable<SshHostSettings> GetSshHosts() =>
            (configuration.GetSection("SshConfig").Get<SshConfiguration>()?.Hosts ?? []).Select(ResolveDefaults).OfType<SshHostSettings>();
    }

    /// <returns><see langword="null" /> for entries such as <c>Host *</c> that do not name a server.</returns>
    private static SshHostSettings? ResolveDefaults(SshHostSettings settings)
    {
        var alias = settings.Patterns.FirstOrDefault(pattern => pattern.IndexOfAny(['*', '?', '!']) < 0);
        if (alias is null) return null;
        return settings with
        {
            HostName = settings.HostName?.Replace("%h", alias) ?? alias,
            User = settings.User ?? Environment.UserName
        };
    }
}
