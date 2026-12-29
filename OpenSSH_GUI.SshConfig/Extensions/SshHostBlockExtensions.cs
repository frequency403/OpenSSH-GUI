using OpenSSH_GUI.SshConfig.Models;

namespace OpenSSH_GUI.SshConfig.Extensions;

/// <summary>
///     Reads <see cref="SshHostSettings" /> from the blocks and entries of a parsed configuration.
/// </summary>
public static class SshHostBlockExtensions
{
    /// <summary>
    ///     Converts an <see cref="SshBlock" /> to a type-safe <see cref="SshHostSettings" /> record.
    /// </summary>
    /// <param name="block">The block to convert.</param>
    /// <returns>A type-safe <see cref="SshHostSettings" /> representation of the block.</returns>
    public static SshHostSettings GetSettings(this SshBlock block) => GetSettingsFromEntries(
        block.GetEntries(),
        block is SshHostBlock hostBlock ? hostBlock.Patterns.ToArray() : null);

    /// <summary>
    ///     Extracts <see cref="SshHostSettings" /> from a collection of <see cref="SshConfigEntry" />.
    /// </summary>
    /// <param name="entries">The entries to extract settings from.</param>
    /// <param name="patterns">Optional patterns (e.g. from a Host block header).</param>
    /// <returns>A type-safe <see cref="SshHostSettings" /> representation.</returns>
    public static SshHostSettings GetSettingsFromEntries(IEnumerable<SshConfigEntry> entries, string[]? patterns = null)
    {
        string? hostName = null;
        string? user = null;
        int? port = null;
        string? proxyJump = null;
        var identityFiles = new List<string>();
        var localForwards = new List<string>();
        var otherEntries = new List<SshConfigEntry>();

        foreach (var entry in entries)
            switch (entry.Key.ToLowerInvariant())
            {
                case "hostname":
                    hostName ??= entry.Value;
                    break;
                case "user":
                    user ??= entry.Value;
                    break;
                case "port":
                    if (port == null && int.TryParse(entry.Value, out var p))
                        port = p;
                    else
                        otherEntries.Add(entry);
                    break;
                case "identityfile":
                    if (entry.Value != null)
                        identityFiles.Add(entry.Value);
                    break;
                case "proxyjump":
                    proxyJump ??= entry.Value;
                    break;
                case "localforward":
                    if (entry.Value != null)
                        localForwards.Add(string.Join(' ', entry.Values));
                    break;
                default:
                    otherEntries.Add(entry);
                    break;
            }

        return new SshHostSettings(
            patterns ?? [],
            hostName,
            user,
            port,
            identityFiles.ToArray(),
            proxyJump,
            localForwards.ToArray(),
            otherEntries.ToArray()
        );
    }
}
