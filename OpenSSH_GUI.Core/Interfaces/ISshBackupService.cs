using OpenSSH_GUI.Core.Lib.Backup;
using OpenSSH_GUI.Core.Lib.Keys;

namespace OpenSSH_GUI.Core.Interfaces;

/// <summary>Saves the keys and the configuration files of the user in an encrypted file and reads it again.</summary>
public interface ISshBackupService
{
    /// <summary>
    ///     Creates a password that is too long to be guessed. The key derivation of encrypted ZIP files is weak, so the
    ///     user does not choose the password.
    /// </summary>
    string CreatePassword();

    /// <summary>
    ///     Creates the backup in memory. Locked keys are copied as they are and keep their passphrase. Files that
    ///     <c>config</c> includes are only saved if they are below <c>~/.ssh</c>.
    /// </summary>
    /// <returns>The backup, or <see langword="null" /> if there is nothing to save.</returns>
    /// <exception cref="IOException">A file could not be read. There is no incomplete backup.</exception>
    /// <exception cref="UnauthorizedAccessException">A file could not be read. There is no incomplete backup.</exception>
    Task<SshBackupArchive?> CreateAsync(IEnumerable<SshKeyFile> keys, string password, CancellationToken cancellationToken = default);

    /// <summary>Whether the file is a ZIP file in which every entry is encrypted with AES.</summary>
    bool IsBackup(string path);

    /// <summary>Decrypts and checks the complete backup without writing a file.</summary>
    /// <param name="path">The path of the backup.</param>
    /// <param name="password">The password in UTF-8.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The content. The caller disposes it.</returns>
    /// <exception cref="InvalidDataException">The password is wrong or the file is damaged. ZIP files do not tell these apart.</exception>
    Task<SshBackup> ReadAsync(string path, ReadOnlyMemory<byte> password, CancellationToken cancellationToken = default);

    /// <summary>Whether the file is missing or empty, so that restoring it loses nothing.</summary>
    bool CanRestore(SshBackupFile file);

    /// <summary>Writes a configuration file and creates its directory, but never replaces one that has content.</summary>
    /// <exception cref="IOException">The file has content.</exception>
    Task RestoreAsync(SshBackupFile file);
}
