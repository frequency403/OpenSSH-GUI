using OpenSSH_GUI.Core.Lib.Sshd;
using OpenSSH_GUI.SshConfig.Editing;

namespace OpenSSH_GUI.Core.Interfaces;

/// <summary>Reads and changes the configuration of <c>sshd</c> on this computer and on the connected server.</summary>
public interface ISshdConfigService
{
    /// <summary>Whether the configuration of this computer can be edited. A Flatpak has no access to it.</summary>
    bool IsLocalAvailable { get; }

    /// <summary>Reads the main file and the files that it includes. Elevated rights are only requested if a file cannot be read without them.</summary>
    /// <param name="onServer">Whether to read the files of the connected server instead of this computer.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <exception cref="SshdConfigException">The files could not be read.</exception>
    /// <exception cref="OperationCanceledException">The prompt for elevated rights was dismissed.</exception>
    Task<SshdConfigSession> OpenAsync(bool onServer, CancellationToken cancellationToken = default);

    /// <summary>
    ///     Replaces the changed files, lets <c>sshd</c> check them and reloads the service. On a server a second login follows. If
    ///     anything fails, the previous files are restored.
    /// </summary>
    /// <param name="session">The configuration as it was read.</param>
    /// <param name="files">The files with the changes.</param>
    /// <param name="cancellationToken">A token to cancel the operation. It has no effect after the files were replaced.</param>
    /// <returns>The settings that <c>sshd</c> uses now.</returns>
    /// <exception cref="SshdConfigException">Nothing was changed, or the change was reverted.</exception>
    /// <exception cref="OperationCanceledException">The prompt for elevated rights was dismissed.</exception>
    Task<SshdSettings> SaveAsync(SshdConfigSession session, IReadOnlyList<SshdConfigFile> files, CancellationToken cancellationToken = default);
}
