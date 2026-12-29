using OpenSSH_GUI.Core.Extensions;

namespace OpenSSH_GUI.Core.Lib.KnownHosts;

/// <summary>
///     The hosts of a <c>known_hosts</c> file. Only complete host entries are listed. Comments, entries with a marker such as
///     <c>@revoked</c> and lines that cannot be read are not listed, and they are kept when the file is changed.
/// </summary>
public sealed class KnownHostsFile
{
    private KnownHostsFile(IReadOnlyList<KnownHost> knownHosts) => KnownHosts = knownHosts;

    /// <summary>The listed hosts in the order of the file.</summary>
    public IReadOnlyList<KnownHost> KnownHosts { get; }

    /// <summary>Whether at least one key is marked for deletion.</summary>
    public bool ChangesMade => KnownHosts.Any(host => host.ChangesMade);

    /// <summary>Reads the content of a <c>known_hosts</c> file.</summary>
    public static KnownHostsFile Parse(string content) => new(
    [
        ..content.SplitLines().Select(Entry.Parse).OfType<Entry>()
            .SelectMany(entry => entry.Hosts.Select(host => (Host: host, entry.Algorithm, entry.Blob)))
            .GroupBy(item => item.Host, StringComparer.Ordinal)
            .Select(group => new KnownHost(
                group.Key, group.DistinctBy(item => item.Blob).Select(item => new KnownHostKey(item.Algorithm, item.Blob))))
    ]);

    /// <summary>
    ///     Removes the marked keys from <paramref name="content" />, which is the current content of the file. All other lines
    ///     stay unchanged, including those that were added since this instance was read.
    /// </summary>
    public string ApplyTo(string content)
    {
        var marked = KnownHosts
            .SelectMany(host => host.Keys.Where(key => key.MarkedForDeletion).Select(key => (host.Host, key.Blob)))
            .ToHashSet();
        return string.Concat(content.SplitLines().Select(line => RemoveMarked(line, marked)));
    }

    private static string RemoveMarked(string line, HashSet<(string Host, string Blob)> marked)
    {
        if (Entry.Parse(line) is not { } entry) return line;
        var remaining = entry.Hosts.Where(host => !marked.Contains((host, entry.Blob))).ToArray();
        if (remaining.Length == entry.Hosts.Length) return line;
        if (remaining.Length == 0) return string.Empty;
        var start = line.IndexOf(entry.HostField, StringComparison.Ordinal);
        return string.Concat(line.AsSpan(0, start), string.Join(',', remaining), line.AsSpan(start + entry.HostField.Length));
    }

    private sealed record Entry(string HostField, string[] Hosts, string Algorithm, string Blob)
    {
        public static Entry? Parse(string line)
        {
            var fields = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            return fields.Length < 3 || fields[0][0] is '#' or '@'
                ? null
                : new Entry(fields[0], fields[0].Split(',', StringSplitOptions.RemoveEmptyEntries), fields[1], fields[2]);
        }
    }
}
