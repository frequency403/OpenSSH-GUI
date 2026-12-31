using System.Security.Cryptography;

namespace OpenSSH_GUI.Core.Lib.Backup;

/// <summary>A private key of a backup.</summary>
/// <param name="FileName">The file name of the private key without a directory.</param>
/// <param name="PrivateKey">The bytes of the private key file.</param>
/// <param name="PublicKey">The bytes of the <c>.pub</c> file, or <see langword="null" /> if the key had none.</param>
public sealed record SshBackupKey(string FileName, byte[] PrivateKey, byte[]? PublicKey);

/// <summary>A configuration file of a backup, such as <c>known_hosts</c>.</summary>
/// <param name="FileName">The file name without a directory.</param>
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
