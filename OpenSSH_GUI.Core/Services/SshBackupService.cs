using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Logging;
using OpenSSH_GUI.Core.Enums;
using OpenSSH_GUI.Core.Extensions;
using OpenSSH_GUI.Core.Interfaces;
using OpenSSH_GUI.Core.Lib.Backup;
using OpenSSH_GUI.Core.Lib.Keys;
using OpenSSH_GUI.Core.Lib.Misc;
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

    /// <summary>The directory in the backup for files that <c>config</c> includes. Directories of keys are numbers.</summary>
    private const string IncludeDirectory = "include/";

    /// <summary>
    ///     Names in <c>~/.ssh</c> that <c>sshd</c> uses, or that are saved in another way. A manipulated backup must not bring
    ///     them in as a harmless file: <c>sshd</c> runs <c>rc</c> at every login.
    /// </summary>
    private static readonly string[] ReservedNames =
        ["config", "known_hosts", "known_hosts2", "authorized_keys", "authorized_keys2", "environment", "rc"];

    /// <summary>Whether files can exist that this process does not see. Tests set it without a sandbox.</summary>
    public bool IsSandboxed { get; init; } = FlatpakSandbox.IsActive;

    /// <inheritdoc />
    public string CreatePassword() => string.Join(
        '-', Enumerable.Range(0, PasswordGroups).Select(_ => RandomNumberGenerator.GetString(PasswordCharacters, PasswordGroupLength)));

    /// <inheritdoc />
    public async Task<SshBackupArchive?> CreateAsync(IEnumerable<SshKeyFile> keys, string password, CancellationToken cancellationToken = default)
    {
        var files = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var path in ConfigurationFiles.Select(file => file.GetPathOfFile()).Where(path => new FileInfo(path) is { Exists: true, Length: > 0 }))
            files.Add(Path.GetFileName(path), path);
        var missingIncludes = AddIncludedFiles(files);
        foreach (var keyFiles in keys.Select(GetFiles))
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
        return new SshBackupArchive(stream.ToArray(), missingIncludes);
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
        CreateDirectory(Path.GetDirectoryName(file.TargetPath)!);
        // Latin-1 maps every byte to one character, so the copy is identical.
        await keyFileWriterService.WriteToFile(file.TargetPath, Encoding.Latin1.GetString(file.Content), File.Exists(file.TargetPath), Encoding.Latin1);
        logger.LogInformation("Restored {file} from a backup", file.TargetPath);
    }

    /// <summary>The files of a key, with the certificate that <c>ssh</c> uses for it.</summary>
    private static FileInfo[] GetFiles(SshKeyFile key)
    {
        if (key is not { Format: SshKeyFormat.OpenSSH, AbsoluteFilePath: { } path }) return key.KeyFiles;
        var certificate = new FileInfo(Path.WithCertificateExtension(path));
        // The same name can be the public key of another key.
        return certificate is { Exists: true, Length: <= MaximumFileSize } && PublicKeyText.IsCertificate(File.ReadAllBytes(certificate.FullName))
            ? [..key.KeyFiles, certificate]
            : key.KeyFiles;
    }

    /// <returns>The patterns with files that are not in the backup.</returns>
    private string[] AddIncludedFiles(Dictionary<string, string> files)
    {
        var configPath = SshConfigFiles.Config.GetPathOfFile();
        if (!File.Exists(configPath)) return [];
        var missing = new List<string>();
        foreach (var (pattern, fullPattern, paths) in SshConfigIncludes.Find(configPath))
        {
            // ssh ignores missing files, but in a sandbox the file can exist.
            var isComplete = fullPattern is not null && (paths.Count > 0 || !IsSandboxed || GetIncludeName(fullPattern) is not null);
            foreach (var path in paths.Where(path => !files.ContainsValue(path) && new FileInfo(path).Length > 0))
                if (GetIncludeName(path) is not { } name) isComplete = false;
                // Private keys are saved with the keys.
                else if (PrivateKeyHeader.Read(path) is null) isComplete &= files.TryAdd(IncludeDirectory + name, path);
            if (!isComplete) missing.Add(pattern);
        }

        return [..missing.Distinct()];
    }

    /// <returns>The path below <c>~/.ssh</c> with slashes, or <see langword="null" /> if the file is elsewhere or its name is reserved.</returns>
    private static string? GetIncludeName(string path)
    {
        var name = Path.GetRelativePath(SshConfigFilesExtension.GetBaseSshPath(), path).Replace(Path.DirectorySeparatorChar, '/');
        return Path.IsPathRooted(name) || name is "." or ".." || name.StartsWith("../", StringComparison.Ordinal) || ReservedNames.Contains(name, StringComparer.OrdinalIgnoreCase)
            ? null
            : name;
    }

    /// <summary>Creates missing directories one by one, because the mode only applies to the last one of a path.</summary>
    private static void CreateDirectory(string path)
    {
        if (Directory.Exists(path)) return;
        if (Path.GetDirectoryName(path) is { } parent) CreateDirectory(parent);
        if (OperatingSystem.IsWindows()) Directory.CreateDirectory(path);
        else Directory.CreateDirectory(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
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
                yield return format is SshKeyFormat.OpenSSH
                    ? new SshBackupKey(GetFileName(name), content, contents.GetValueOrDefault(Path.WithOpenSshPublicKeyExtension(name)), GetCertificate(name))
                    : new SshBackupKey(GetFileName(name), content, null);

        byte[]? GetCertificate(string name) =>
            contents.GetValueOrDefault(Path.WithCertificateExtension(name)) is { } certificate && PublicKeyText.IsCertificate(certificate) ? certificate : null;
    }

    private static IEnumerable<SshBackupFile> GetConfigurationFiles(Dictionary<string, byte[]> contents)
    {
        foreach (var path in ConfigurationFiles.Select(file => file.GetPathOfFile()))
            if (contents.TryGetValue(Path.GetFileName(path), out var content) && PrivateKeyHeader.Read(new MemoryStream(content)) is null)
                yield return new SshBackupFile(Path.GetFileName(path), path, content);
        foreach (var (name, content) in contents)
            if (GetIncludePath(name) is { } path && PrivateKeyHeader.Read(new MemoryStream(content)) is null)
                yield return new SshBackupFile(name[IncludeDirectory.Length..], path, content);
    }

    /// <returns>The target below <c>~/.ssh</c>, or <see langword="null" /> if the entry is no included file or its path is not allowed.</returns>
    private static string? GetIncludePath(string entryName)
    {
        if (!entryName.StartsWith(IncludeDirectory, StringComparison.Ordinal)) return null;
        var name = entryName[IncludeDirectory.Length..];
        var segments = name.Split('/');
        if (segments.Any(segment => segment is "" or "." or ".." || segment.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)) return null;
        // Windows removes dots and spaces at the end, so "rc." would become "rc".
        var path = Path.GetFullPath(Path.Combine([SshConfigFilesExtension.GetBaseSshPath(), ..segments]));
        return GetIncludeName(path) == name ? path : null;
    }

    /// <summary>Directories of keys are never restored, so a manipulated file cannot write outside of the target directory.</summary>
    private static string GetFileName(string entryName) => entryName[(entryName.LastIndexOfAny(['/', '\\']) + 1)..];
}
