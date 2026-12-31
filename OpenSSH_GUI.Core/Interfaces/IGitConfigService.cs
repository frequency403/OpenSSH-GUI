using System.ComponentModel;
using OpenSSH_GUI.Core.Lib.Git;
using OpenSSH_GUI.Core.Lib.Keys;

namespace OpenSSH_GUI.Core.Interfaces;

/// <summary>Reads and changes the global Git configuration with the installed <c>git</c>.</summary>
public interface IGitConfigService
{
    /// <summary>Whether the Git of the system can be used. A Flatpak cannot start it.</summary>
    bool IsAvailable { get; }

    /// <summary>
    ///     Gets the commands that let Git sign every commit with the key, one per line, for the shell of the user. Does not
    ///     start Git.
    /// </summary>
    string GetSigningCommands(SshKeyFile key);

    /// <summary>Gets the settings that must change so that Git signs every commit with the key. Changes nothing.</summary>
    /// <exception cref="Win32Exception">Git is not installed.</exception>
    Task<IReadOnlyList<GitSetting>> GetSigningChangesAsync(SshKeyFile key, CancellationToken cancellationToken = default);

    /// <summary>Writes the settings.</summary>
    /// <exception cref="Win32Exception">Git is not installed.</exception>
    Task ApplyAsync(IEnumerable<GitSetting> settings, CancellationToken cancellationToken = default);
}
