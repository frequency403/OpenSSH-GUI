using System.Security.Cryptography;

namespace OpenSSH_GUI.Core.Lib.Backup;

/// <summary>A new backup.</summary>
/// <param name="Content">The encrypted ZIP file.</param>
/// <param name="MissingIncludes">The patterns of the <c>Include</c> lines in the SSH config whose files are not in the backup, or not all of them.</param>
public sealed record SshBackupArchive(byte[] Content, IReadOnlyList<string> MissingIncludes);

/// <summary>A private key of a backup.</summary>
/// <param name="FileName">The file name of the private key without a directory.</param>
/// <param name="PrivateKey">The bytes of the private key file.</param>
/// <param name="PublicKey">The bytes of the <c>.pub</c> file, or <see langword="null" /> if the key had none.</param>
/// <param name="Certificate">The bytes of the <c>-cert.pub</c> file, or <see langword="null" /> if the key had none.</param>
public sealed record SshBackupKey(string FileName, byte[] PrivateKey, byte[]? PublicKey, byte[]? Certificate = null);

/// <summary>A configuration file of a backup, such as <c>known_hosts</c>.</summary>
/// <param name="FileName">The path below <c>~/.ssh</c> with slashes. Only files that <c>config</c> includes can have a directory.</param>
/// <param name="TargetPath">The path of the file on this computer.</param>
/// <param name="Content">The bytes of the file.</param>
public sealed record SshBackupFile(string FileName, string TargetPath, byte[] Content);

/// <summary>The decrypted content of a backup. It stays in memory, and <see cref="Dispose" /> clears it.</summary>
public sealed record SshBackup(IReadOnlyList<SshBackupKey> Keys, IReadOnlyList<SshBackupFile> Files) : IDisposable
{
    public void Dispose()
    {
        foreach (var key in Keys) CryptographicOperations.ZeroMemory(key.PrivateKey);
        foreach (var file in Files) CryptographicOperations.ZeroMemory(file.Content);
    }
}
