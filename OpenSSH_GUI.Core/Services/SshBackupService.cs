using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Logging;
using OpenSSH_GUI.Core.Enums;
using OpenSSH_GUI.Core.Extensions;
using OpenSSH_GUI.Core.Interfaces;
using OpenSSH_GUI.Core.Lib.Backup;
using OpenSSH_GUI.Core.Lib.Keys;
using SshNet.Keygen;

namespace OpenSSH_GUI.Core.Services;

/// <inheritdoc />
public sealed class SshBackupService(ILogger<SshBackupService> logger, IKeyFileWriterService keyFileWriterService) : ISshBackupService
{
    /// <summary>32 characters without those that look alike, so each one adds 5 bits.</summary>
    private const string PasswordCharacters = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";
    private const int PasswordGroups = 5;
    private const int PasswordGroupLength = 5;

    /// <summary>Far more than a key or a configuration file needs. A manipulated file must not fill the memory.</summary>
    private const int MaximumFileSize = 16 * 1024 * 1024;
    private const int MaximumFileCount = 10_000;

    private static readonly SshConfigFiles[] ConfigurationFiles = [SshConfigFiles.Config, SshConfigFiles.Known_Hosts, SshConfigFiles.Authorized_Keys];

    /// <inheritdoc />
    public string CreatePassword() => string.Join(
        '-', Enumerable.Range(0, PasswordGroups).Select(_ => RandomNumberGenerator.GetString(PasswordCharacters, PasswordGroupLength)));

    /// <inheritdoc />
    public async Task<byte[]?> CreateAsync(IEnumerable<SshKeyFile> keys, string password, CancellationToken cancellationToken = default)
    {
        var files = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var path in ConfigurationFiles.Select(file => file.GetPathOfFile()).Where(path => new FileInfo(path) is { Exists: true, Length: > 0 }))
            files.Add(Path.GetFileName(path), path);
        foreach (var keyFiles in keys.Select(key => key.KeyFiles))
        {
            // Lookup paths can contain keys with the same name. The key and its public key stay in the same directory.
            var directory = string.Empty;
            for (var i = 2; keyFiles.Any(file => files.ContainsKey(directory + file.Name)); i++) directory = $"{i}/";
            foreach (var file in keyFiles) files.Add(directory + file.Name, file.FullName);
        }

        if (files.Count == 0) return null;

        using var stream = new MemoryStream();
        await using (var archive = new ZipArchive(stream, ZipArchiveMode.Create, true))
        {
            foreach (var (name, path) in files)
            {
                var content = await File.ReadAllBytesAsync(path, cancellationToken);
                try
                {
                    var entry = archive.CreateEntry(name, password, ZipEncryptionMethod.Aes256);
                    await using var entryStream = await entry.OpenAsync(cancellationToken);
                    await entryStream.WriteAsync(content, cancellationToken);
                }
                finally
                {
                    CryptographicOperations.ZeroMemory(content);
                }
            }
        }

        logger.LogInformation("Created a backup of {count} files", files.Count);
        return stream.ToArray();
    }

    /// <inheritdoc />
    public bool IsBackup(string path)
    {
        try
        {
            using var archive = ZipFile.OpenRead(path);
            return GetFiles(archive) is { Length: > 0 } files && files.All(IsEncryptedWithAes);
        }
        catch (Exception e) when (e is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            logger.LogInformation(e, "The file is not a readable ZIP file");
            return false;
        }
    }

    /// <inheritdoc />
    public async Task<SshBackup> ReadAsync(string path, ReadOnlyMemory<byte> password, CancellationToken cancellationToken = default)
    {
        var characters = new char[Encoding.UTF8.GetMaxCharCount(password.Length)];
        var contents = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        try
        {
            var length = Encoding.UTF8.GetChars(password.Span, characters);
            await using var archive = await ZipFile.OpenReadAsync(path, cancellationToken);
            var files = GetFiles(archive);
            if (files.Length > MaximumFileCount) throw new InvalidDataException("The backup contains too many files.");
            foreach (var file in files)
            {
                if (!IsEncryptedWithAes(file)) throw new InvalidDataException("The backup contains a file that is not encrypted.");
                var content = await ReadAsync(file, characters.AsMemory(0, length), cancellationToken);
                if (!contents.TryAdd(file.FullName, content)) throw new InvalidDataException("The backup contains a file twice.");
            }

            return new SshBackup([..GetKeys(contents)], [..GetConfigurationFiles(contents)]);
        }
        catch
        {
            foreach (var content in contents.Values) CryptographicOperations.ZeroMemory(content);
            throw;
        }
        finally
        {
            characters.AsSpan().Clear();
        }
    }

    /// <inheritdoc />
    public bool CanRestore(SshBackupFile file) => new FileInfo(file.TargetPath) is { Exists: false } or { Length: 0 };

    /// <inheritdoc />
    public async Task RestoreAsync(SshBackupFile file)
    {
        // The application creates empty files at the start, so an empty file counts as missing.
        if (!CanRestore(file)) throw new IOException($"{file.TargetPath} has content.");
        // Latin-1 maps every byte to one character, so the copy is identical.
        await keyFileWriterService.WriteToFile(file.TargetPath, Encoding.Latin1.GetString(file.Content), File.Exists(file.TargetPath), Encoding.Latin1);
        logger.LogInformation("Restored {file} from a backup", file.TargetPath);
    }

    private static ZipArchiveEntry[] GetFiles(ZipArchive archive) => [..archive.Entries.Where(entry => !entry.FullName.EndsWith('/'))];

    private static bool IsEncryptedWithAes(ZipArchiveEntry entry) =>
        entry.EncryptionMethod is ZipEncryptionMethod.Aes128 or ZipEncryptionMethod.Aes192 or ZipEncryptionMethod.Aes256;

    /// <summary>Reads to the end, because only then the content is authenticated. The size in the header can be wrong.</summary>
    private static async Task<byte[]> ReadAsync(ZipArchiveEntry entry, ReadOnlyMemory<char> password, CancellationToken cancellationToken)
    {
        if (entry.Length > MaximumFileSize) throw new InvalidDataException("The backup contains a file that is too large.");
        var buffer = new byte[entry.Length + 1];
        try
        {
            await using var stream = await entry.OpenAsync(password.Span, cancellationToken);
            var length = await stream.ReadAtLeastAsync(buffer, buffer.Length, false, cancellationToken);
            if (length != entry.Length) throw new InvalidDataException("The backup contains a file with a wrong size.");
            return buffer[..length];
        }
        finally
        {
            CryptographicOperations.ZeroMemory(buffer);
        }
    }

    private static IEnumerable<SshBackupKey> GetKeys(Dictionary<string, byte[]> contents)
    {
        foreach (var (name, content) in contents)
            if (PrivateKeyHeader.Read(new MemoryStream(content)) is { } format)
                yield return new SshBackupKey(
                    GetFileName(name), content, format is SshKeyFormat.OpenSSH ? contents.GetValueOrDefault(Path.WithOpenSshPublicKeyExtension(name)) : null);
    }

    private static IEnumerable<SshBackupFile> GetConfigurationFiles(Dictionary<string, byte[]> contents)
    {
        foreach (var path in ConfigurationFiles.Select(file => file.GetPathOfFile()))
            if (contents.TryGetValue(Path.GetFileName(path), out var content) && PrivateKeyHeader.Read(new MemoryStream(content)) is null)
                yield return new SshBackupFile(Path.GetFileName(path), path, content);
    }

    /// <summary>Directories of a backup are never restored, so a manipulated file cannot write outside of the target directory.</summary>
    private static string GetFileName(string entryName) => entryName[(entryName.LastIndexOfAny(['/', '\\']) + 1)..];
}
