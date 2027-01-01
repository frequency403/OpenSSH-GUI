using OpenSSH_GUI.Core.Lib.Health;

namespace OpenSSH_GUI.Core.Interfaces;

/// <summary>Searches the keys and the SSH files of the user for problems. The check itself changes nothing.</summary>
public interface IHealthCheckService
{
    /// <summary>Checks the keys of the key list and the files in <c>~/.ssh</c> again.</summary>
    Task<IReadOnlyList<HealthFinding>> CheckAsync(CancellationToken cancellationToken = default);

    /// <summary>Removes the DSA keys from <c>authorized_keys</c> or <c>known_hosts</c>. All other lines stay unchanged.</summary>
    /// <exception cref="IOException">The file could not be written, or another program changed it in the meantime.</exception>
    Task RemoveOutdatedEntriesAsync(HealthFinding.OutdatedEntries finding, CancellationToken cancellationToken = default);
}
