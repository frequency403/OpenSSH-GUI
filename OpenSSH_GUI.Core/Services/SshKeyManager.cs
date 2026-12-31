using System.Collections.ObjectModel;
using System.Security.Cryptography;
using System.Text;
using JetBrains.Annotations;
using Microsoft.Extensions.Logging;
using OpenSSH_GUI.Core.Extensions;
using OpenSSH_GUI.Core.Interfaces;
using OpenSSH_GUI.Core.Lib.Backup;
using OpenSSH_GUI.Core.Lib.Keys;
using OpenSSH_GUI.Core.Lib.Misc;
using ReactiveUI;
using ReactiveUI.SourceGenerators;
using Renci.SshNet;
using SshNet.Keygen;
using SshNet.Keygen.Extensions;
using SshNet.Keygen.SshKeyEncryption;

namespace OpenSSH_GUI.Core.Services;

/// <summary>
///     Manager for SSH keys on the local machine.
///     Provides functionality for searching, generating, and changing formats of SSH keys.
/// </summary>
public sealed partial class SshKeyManager : ReactiveObject, IDisposable
{
    private readonly IKeyFileBackupService _backupService;
    private readonly IDirectoryCrawler _directoryCrawler;
    private readonly IFileOwnershipService _fileOwnershipService;
    private readonly ISshKeyFactory _keyFactory;
    private readonly IKeyFileWriterService _keyFileWriterService;
    private readonly ISshKeyGenerator _keyGenerator;
    private readonly ILogger<SshKeyManager> _logger;
    private readonly SemaphoreSlim _semaphoreSlim = new(1, 1);
    private readonly ObservableCollection<SshKeyFile> _sshKeysInternal = [];

    [Reactive] private bool _processing;

    /// <summary>The key files of the SSH configuration that the Flatpak cannot access, one per line, or <see langword="null" />.</summary>
    [Reactive(SetModifier = AccessModifier.Private)]
    private string? _unreachableKeyFiles;

    public SshKeyManager(
        ILogger<SshKeyManager> logger,
        IDirectoryCrawler directoryCrawler,
        ISshKeyFactory keyFactory,
        ISshKeyGenerator keyGenerator,
        IKeyFileWriterService keyFileWriterService,
        IKeyFileBackupService backupService,
        IFileOwnershipService fileOwnershipService)
    {
        _logger = logger;
        _directoryCrawler = directoryCrawler;
        _keyFactory = keyFactory;
        _keyGenerator = keyGenerator;
        _keyFileWriterService = keyFileWriterService;
        _backupService = backupService;
        _fileOwnershipService = fileOwnershipService;
        SshKeys = new ReadOnlyObservableCollection<SshKeyFile>(_sshKeysInternal);
    }

    /// <summary>
    ///     Gets the collection of detected SSH keys.
    /// </summary>
    public ReadOnlyObservableCollection<SshKeyFile> SshKeys { get; }

    /// <inheritdoc />
    public void Dispose()
    {
        _semaphoreSlim.Dispose();
        foreach (var sshKeyFile in SshKeys) sshKeyFile.Dispose();
    }

    /// <summary>
    ///     Performs the initial SSH key search on disk.
    ///     Must be called after the DI container is fully built.
    /// </summary>
    public async ValueTask InitialSearchAsync(CancellationToken token = default)
    {
        (await RerunSearchAsync(token)).ThrowIfFailure();
    }

    /// <summary>
    ///     Changes the password of an SSH key file, handling both OpenSSH and PuTTY formats transparently.
    ///     The already decrypted key is re-encrypted in-process and written back in its original format.
    ///     An empty <paramref name="newPassword" /> removes the encryption.
    /// </summary>
    /// <param name="key">The SSH key file whose password should be changed.</param>
    /// <param name="newPassword">The new password to set, encoded using <paramref name="encoding" />.</param>
    /// <param name="encoding">
    ///     The encoding used to interpret <paramref name="newPassword" />. Defaults to <see cref="Encoding.UTF8" /> if
    ///     <c>null</c>.
    /// </param>
    /// <param name="token">A cancellation token to observe while waiting for the operation to complete.</param>
    /// <exception cref="ArgumentNullException">Thrown if the private key file of <paramref name="key" /> is <c>null</c>.</exception>
    /// <exception cref="ArgumentException">Thrown if the resolved key file path is null or whitespace.</exception>
    /// <exception cref="Exception">
    ///     Thrown if writing or reloading the re-encrypted key file fails.
    ///     On failure, all modified files are restored from backup.
    /// </exception>
    public async ValueTask<KeyManagerOperationResult> ChangePasswordOfKeyAsync(SshKeyFile key,
        ReadOnlyMemory<byte> newPassword,
        Encoding? encoding = null, CancellationToken token = default)
    {
        if (await TryBeginOperationAsync(token) is { } notStarted) return notStarted;
        encoding ??= Encoding.UTF8;
        var errorsOccured = false;
        BackedUpFile[] backupFiles = [];
        var keyFilePath = string.Empty;
        try
        {
            keyFilePath = key.AbsoluteFilePath;
            var privateKeyFile = key.PrivateKeyFile;
            ArgumentNullException.ThrowIfNull(privateKeyFile);
            ArgumentException.ThrowIfNullOrWhiteSpace(keyFilePath);
            backupFiles = _backupService.BackupFiles(key.KeyFiles).ToArray();

            // Re-encrypt in-process: the decrypted key is already loaded, so no passphrase has to be
            // handed to an external process (command lines are readable by other local users).
            var format = key.Format ?? SshKeyFormat.OpenSSH;
            var privateKeyContent = await Task.Run(() =>
            {
                var newEncryption = CreateEncryption(newPassword.Span, encoding, format);
                return format is SshKeyFormat.OpenSSH
                    ? privateKeyFile.ToOpenSshFormat(newEncryption)
                    : privateKeyFile.ToPuttyFormat(newEncryption, format);
            }, token);

            // The public key does not change with the passphrase, only the private key file is rewritten.
            await _keyFileWriterService.WriteToFile(keyFilePath, privateKeyContent, true);
            Log(LogLevel.Debug, "Re-encrypted private key {key}", keyFilePath);

            await key.LoadAsync(SshKeyFileSource.FromDisk(keyFilePath), newPassword);
            Log(LogLevel.Debug, "Successfully changed password of key {key}", keyFilePath);
            return KeyManagerOperationResult.Success();
        }
        catch (Exception e)
        {
            errorsOccured = true;
            Log(LogLevel.Error, e, "Error changing password of key {key}", keyFilePath);
            _backupService.RestoreBackupFiles(backupFiles);
            return KeyManagerOperationResult.FromException(e);
        }
        finally
        {
            EndOperation(errorsOccured);
        }
    }

    private static ISshKeyEncryption CreateEncryption(ReadOnlySpan<byte> password, Encoding encoding,
        SshKeyFormat format)
    {
        return password.IsEmpty
            ? new SshKeyEncryptionNone()
            : new SshKeyEncryptionAes256(
                encoding.GetString(password),
                format is SshKeyFormat.PuTTYv3 ? new PuttyV3Encryption() : null);
    }

    /// <summary>
    ///     Deletes all files of the given SSH key. If one of them cannot be deleted, the others are restored from the backup.
    /// </summary>
    /// <param name="key">The SSH key file to delete, including all associated key files.</param>
    /// <param name="token">A cancellation token to observe while waiting for the semaphore.</param>
    /// <returns>
    ///     A <see cref="KeyManagerOperationResult" /> indicating success, or containing the error.
    /// </returns>
    public async ValueTask<KeyManagerOperationResult> TryDeleteKeyAsync(SshKeyFile key,
        CancellationToken token = default)
    {
        if (await TryBeginOperationAsync(token) is { } notStarted) return notStarted;
        var errorsOccurred = false;
        BackedUpFile[] backupFiles = [];
        try
        {
            backupFiles = _backupService.BackupFiles(key.KeyFiles).ToArray();
            foreach (var keyFile in key.KeyFiles) keyFile.Delete();
            Log(LogLevel.Debug, "Successfully deleted key {key}", key.AbsoluteFilePath);
            _sshKeysInternal.Remove(key);
            key.Dispose();
            return KeyManagerOperationResult.Success();
        }
        catch (Exception e)
        {
            errorsOccurred = true;
            Log(LogLevel.Error, e, "Error deleting key");
            _backupService.RestoreBackupFiles(backupFiles);
            return KeyManagerOperationResult.FromException(e);
        }
        finally
        {
            EndOperation(errorsOccurred);
        }
    }

    /// <summary>
    ///     Renames all files associated with the given <see cref="SshKeyFile" /> to a new base file name,
    ///     preserving each file's original extension. If any target file already exists and
    ///     <paramref name="overwrite" /> is <see langword="false" />, a conflict result is returned.
    ///     On failure, all files are restored from backup.
    /// </summary>
    /// <param name="key">
    ///     The <see cref="SshKeyFile" /> whose associated files are to be renamed.
    ///     After a successful rename, the key is reloaded from the new primary file.
    /// </param>
    /// <param name="newFileName">
    ///     The new file name. ".pub" and ".ppk" at the end are ignored, because each file retains its extension.
    /// </param>
    /// <param name="overwrite">A flag to indicate forceful overwrite of any existent files.</param>
    /// <param name="token">
    ///     A <see cref="CancellationToken" /> to observe while waiting for the semaphore
    ///     and during file move operations.
    /// </param>
    /// <remarks>
    ///     File moves are performed via <see cref="FileInfo.MoveTo(string, bool)" /> wrapped in
    ///     <see cref="Task.Run(Action, CancellationToken)" />,
    ///     since no native async move API exists in .NET. On same-volume moves, this is an atomic
    ///     metadata operation. Backups are created before any file is moved and deleted only on full success;
    ///     on any failure the backup is restored.
    /// </remarks>
    public async ValueTask<KeyManagerOperationResult> RenameKeyAsync(SshKeyFile key, string newFileName,
        bool overwrite = false, CancellationToken token = default)
    {
        if (await TryBeginOperationAsync(token) is { } notStarted) return notStarted;
        var errorsOccurred = false;
        BackedUpFile[] backupFiles = [];
        var movedFiles = new List<string>();
        try
        {
            if (key is not { AbsoluteFilePath: { } currentPath, Format: { } format })
                throw new InvalidOperationException("Key file not initialized");
            if (newFileName != Path.GetFileName(newFileName) || newFileName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
                throw new ArgumentException($"{newFileName} is not a valid file name.", nameof(newFileName));

            var newPath = format.ChangeExtension(Path.Combine(Path.GetDirectoryName(currentPath)!, newFileName), false);
            if (newPath == currentPath) return KeyManagerOperationResult.Success();

            // A different capitalization is the same file on Windows and macOS, so it is not a conflict.
            var ownFiles = format.GetKeyFilePaths(currentPath);
            var existingFiles = format.GetKeyFilePaths(newPath)
                .Except(ownFiles, Path.FileSystemComparer)
                .Where(File.Exists)
                .ToArray();
            if (!overwrite && existingFiles.Length > 0)
            {
                Log(LogLevel.Debug, "Destination files already exist");
                return KeyManagerOperationResult.Conflict(new Exception("Destination files already exist"));
            }

            backupFiles = _backupService
                .BackupFiles([..key.KeyFiles, ..existingFiles.Select(file => new FileInfo(file))])
                .ToArray();

            // Without this, the public key of the overwritten key would stay when this key has none.
            foreach (var existingFile in existingFiles) File.Delete(existingFile);
            foreach (var (source, target) in ownFiles.Zip(format.GetKeyFilePaths(newPath)).Where(pair => File.Exists(pair.First)))
            {
                await Task.Run(() => File.Move(source, target, true), token);
                movedFiles.Add(target);
                Log(LogLevel.Debug, "Successfully renamed file {file} to {newFileName}", source, target);
            }

            await key.LoadAsync(SshKeyFileSource.FromDisk(newPath));
            Log(LogLevel.Debug, "Successfully loaded key file {keyFile}", newPath);
            return KeyManagerOperationResult.Success();
        }
        catch (Exception e)
        {
            errorsOccurred = true;
            Log(LogLevel.Error, e, "Failed to change filename of {className}", nameof(SshKeyFile));
            // The backup contains the moved files and the files that they replaced.
            foreach (var movedFile in movedFiles) File.Delete(movedFile);
            _backupService.RestoreBackupFiles(backupFiles);
            return KeyManagerOperationResult.FromException(e);
        }
        finally
        {
            EndOperation(errorsOccurred);
        }
    }

    /// <summary>
    ///     Removes the access of other accounts to the private key file. Its content does not change, so there is no backup.
    /// </summary>
    /// <param name="key">The key. It can be locked.</param>
    /// <param name="takeOwnership">
    ///     Transfers the file to the current account first. The operating system then asks for elevated rights.
    /// </param>
    /// <param name="token">A cancellation token.</param>
    /// <returns>
    ///     The result. It contains an <see cref="UnauthorizedAccessException" /> if the file belongs to another account, and an
    ///     <see cref="OperationCanceledException" /> if the prompt for elevated rights was dismissed.
    /// </returns>
    public async ValueTask<KeyManagerOperationResult> RestrictPermissionsAsync(SshKeyFile key, bool takeOwnership = false,
        CancellationToken token = default)
    {
        if (await TryBeginOperationAsync(token) is { } notStarted) return notStarted;
        try
        {
            if (key.AbsoluteFilePath is not { Length: > 0 } path) throw new InvalidOperationException("Key file not initialized");
            if (takeOwnership) await _fileOwnershipService.TakeOwnershipAsync(path, token);
            await Task.Run(() => KeyFilePermissions.RestrictToOwner(path), token);
            Log(LogLevel.Information, "Restricted the permissions of {key}", path);
            return KeyManagerOperationResult.Success();
        }
        catch (Exception e)
        {
            Log(LogLevel.Error, e, "Error restricting the permissions of {key}", key.AbsoluteFilePath);
            return KeyManagerOperationResult.FromException(e);
        }
        finally
        {
            key.UpdatePermissions();
            EndOperation(false);
        }
    }

    /// <summary>
    ///     Changes the format of an existing SSH key.
    /// </summary>
    /// <param name="key">The SSH key file to change.</param>
    /// <param name="newFormat">The target SSH key format.</param>
    /// <param name="token">A cancellation token.</param>
    /// <returns>A task representing the asynchronous operation.</returns>
    public async ValueTask<KeyManagerOperationResult> ChangeFormatOfKeyAsync(
        SshKeyFile key,
        SshKeyFormat newFormat,
        CancellationToken token = default)
    {
        // The checks below are only valid as long as no other operation changes the files.
        if (await TryBeginOperationAsync(token) is { } notStarted) return notStarted;
        var filePath = string.Empty;
        string[] ownFiles = [];
        BackedUpFile[] backupFiles = [];
        var filesChanged = false;
        var errorsOccured = false;
        try
        {
            if (!key.IsInitialized || key.PrivateKeyFile is not { } privateKeyFile || key.AbsoluteFilePath is not { Length: > 0 } keyFilePath)
                return KeyManagerOperationResult.Failure(new InvalidOperationException("Key file not initialized"));

            // The key may replace its own files, but never the files of another key with the same name.
            ownFiles = key.Format?.GetKeyFilePaths(Path.GetFullPath(keyFilePath)) ?? [];
            var foreignFile = newFormat.GetKeyFilePaths(Path.GetFullPath(keyFilePath))
                .Except(ownFiles, Path.FileSystemComparer)
                .FirstOrDefault(File.Exists);
            if (foreignFile is not null)
                return KeyManagerOperationResult.Failure(
                    new IOException($"The key was not converted, because {foreignFile} already exists. Rename or move that file first."));

            filePath = newFormat.ChangeExtension(Path.GetFullPath(keyFilePath), false);
            backupFiles = _backupService.BackupFiles(key.KeyFiles).ToArray();
            filesChanged = true;
            var encryption = key.Password.ToSshKeyEncryption();
            string[] writtenFiles =
            [
                ..await Task.Run(async () =>
                    await _keyFileWriterService.WriteToFileInSpecificFormat(newFormat, encryption, privateKeyFile, filePath, true), token)
            ];

            await key.LoadAsync(SshKeyFileSource.FromDisk(filePath));
            Log(
                LogLevel.Debug, "Successfully changed format of key {key} to {format}",
                key.AbsoluteFilePath, newFormat);

            foreach (var backupFile in backupFiles)
            {
                if (!writtenFiles.Contains(backupFile.InitialFile.FullName, Path.FileSystemComparer))
                {
                    backupFile.InitialFile.Delete();
                    Log(LogLevel.Debug, "Deleted source key file {file}", backupFile.InitialFile.FullName);
                }
            }

            return KeyManagerOperationResult.Success();
        }
        catch (Exception e)
        {
            var exc = e;
            errorsOccured = true;
            Log(LogLevel.Error, e, "Error changing format of key – attempting rollback");
            // None of these files existed before. The writer can fail after the first file.
            foreach (var writtenFile in (filesChanged ? newFormat.GetKeyFilePaths(filePath) : [])
                         .Except(ownFiles, Path.FileSystemComparer)
                         .Where(File.Exists))
                try
                {
                    File.Delete(writtenFile);
                }
                catch (Exception ex)
                {
                    exc = exc switch
                    {
                        AggregateException agg => new AggregateException(agg.InnerExceptions.Append(ex)),
                        not null => new AggregateException(exc, ex),
                        _ => ex
                    };
                    Log(LogLevel.Warning, ex, "Could not delete created file '{path}'", writtenFile);
                }

            try
            {
                _backupService.RestoreBackupFiles(backupFiles);
            }
            catch (Exception exception)
            {
                exc = exc switch
                {
                    AggregateException agg => new AggregateException(agg.InnerExceptions.Append(exception)),
                    not null => new AggregateException(exc, exception),
                    _ => exception
                };
                Log(LogLevel.Warning, exception, "Could not restore backup files");
            }

            return KeyManagerOperationResult.FromException(exc);
        }
        finally
        {
            EndOperation(errorsOccured);
        }
    }

    /// <summary>
    ///     Generates a new SSH key and adds it to the managed collection.
    /// </summary>
    /// <param name="fullFilePath">The full path where the new key should be stored.</param>
    /// <param name="generateParamsInfo">Parameters for key generation.</param>
    /// <param name="overwrite">Whether to overwrite an existing file at the target path.</param>
    /// <returns>A <see cref="KeyManagerOperationResult" /> indicating the outcome of the operation.</returns>
    public async ValueTask<KeyManagerOperationResult> GenerateNewKey(string fullFilePath,
        SshKeyGenerateInfo generateParamsInfo, bool overwrite = false)
    {
        // The written files can differ from fullFilePath, because the key format determines the extension.
        if (!overwrite && generateParamsInfo.KeyFormat.GetKeyFilePaths(fullFilePath).Any(File.Exists))
            return KeyManagerOperationResult.Failure(new InvalidOperationException("File already exists"));
        if (!await _semaphoreSlim.WaitAsync(100))
            return KeyManagerOperationResult.FromException(
                new InvalidOperationException("Another key operation is in progress"));
        try
        {
            Processing = true;
            var filePath = generateParamsInfo.KeyFormat.ChangeExtension(fullFilePath, false);
            var keyFile = await _keyGenerator.Generate(filePath, generateParamsInfo, overwrite);
            _sshKeysInternal.Add(keyFile);
            return KeyManagerOperationResult.Success();
        }
        catch (Exception e)
        {
            Log(LogLevel.Error, e, "Error generating key");
            return KeyManagerOperationResult.FromException(e);
        }
        finally
        {
            _semaphoreSlim.Release();
            Processing = false;
        }
    }

    /// <summary>
    ///     Copies a private key, and the public key next to it, into a directory and adds it to the managed collection.
    ///     The content and the format stay the same, so a locked key needs no passphrase. The source files are not changed.
    /// </summary>
    /// <param name="sourcePath">The private key file.</param>
    /// <param name="directory">The existing directory for the copy.</param>
    /// <param name="newFileName">The name of the copy, or <see langword="null" /> for the name of the source.</param>
    /// <param name="token">A cancellation token.</param>
    /// <returns>
    ///     The key in the collection, also if it was already there. A conflict means that another file has the name or that
    ///     the search would ignore it. An <see cref="InvalidDataException" /> means that the file is not a private key.
    /// </returns>
    public ValueTask<KeyManagerOperationResult<SshKeyFile>> ImportKeyAsync(string sourcePath, string directory,
        string? newFileName = null, CancellationToken token = default)
    {
        return ImportAsync(ReadAsync, directory, newFileName ?? Path.GetFileName(sourcePath), token);

        async Task<KeyContent> ReadAsync()
        {
            sourcePath = Path.GetFullPath(sourcePath);
            if (FindKey(sourcePath) is { } listedKey) return new KeyContent([], null, ListedKey: listedKey);
            if (!File.Exists(sourcePath) || PrivateKeyHeader.Read(sourcePath) is not { } format)
                throw new InvalidDataException($"{sourcePath} is not a private key.");
            var publicKeyPath = Path.WithOpenSshPublicKeyExtension(sourcePath);
            return new KeyContent(
                await File.ReadAllBytesAsync(sourcePath, token),
                format is SshKeyFormat.OpenSSH && File.Exists(publicKeyPath) ? await File.ReadAllBytesAsync(publicKeyPath, token) : null);
        }
    }

    /// <summary>Writes a key of a backup into a directory and adds it to the managed collection, like <see cref="ImportKeyAsync(string, string, string?, CancellationToken)" />.</summary>
    /// <param name="key">The key of the backup.</param>
    /// <param name="directory">The existing directory for the key.</param>
    /// <param name="newFileName">The name of the file, or <see langword="null" /> for the name in the backup.</param>
    /// <param name="token">A cancellation token.</param>
    /// <returns>The key in the collection, also if it was already there. A conflict means that the name is not available.</returns>
    public ValueTask<KeyManagerOperationResult<SshKeyFile>> ImportKeyAsync(SshBackupKey key, string directory,
        string? newFileName = null, CancellationToken token = default) =>
        // The import clears the content, but the backup is still needed to try another name.
        ImportAsync(() => Task.FromResult(new KeyContent([..key.PrivateKey], key.PublicKey, key.Certificate)), directory, newFileName ?? key.FileName, token);

    private async ValueTask<KeyManagerOperationResult<SshKeyFile>> ImportAsync(Func<Task<KeyContent>> readAsync, string directory,
        string newFileName, CancellationToken token)
    {
        if (await TryBeginOperationAsync(token) is { } notStarted) return notStarted.WithValue<SshKeyFile>(null!);
        var writtenFiles = new List<string>();
        byte[] content = [];
        SshKeyFile? key = null;
        try
        {
            (content, var publicKey, var certificate, var listedKey) = await readAsync();
            if (listedKey is not null) return KeyManagerOperationResult.Success(listedKey);
            if (PrivateKeyHeader.Read(new MemoryStream(content)) is not { } format)
                throw new InvalidDataException($"{newFileName} is not a private key.");
            if (newFileName != Path.GetFileName(newFileName) || newFileName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
                throw new ArgumentException($"{newFileName} is not a valid file name.", nameof(newFileName));

            var targetPath = format.ChangeExtension(Path.Combine(Path.GetFullPath(directory), newFileName), false);
            if (FindKey(targetPath) is { } existingKey && File.Exists(targetPath))
            {
                var existingContent = await File.ReadAllBytesAsync(targetPath, token);
                if (content.SequenceEqual(existingContent)) return KeyManagerOperationResult.Success(existingKey);
            }

            if (DirectoryCrawler.IsIgnoredName(Path.GetFileName(targetPath)) || format.GetKeyFilePaths(targetPath).Any(Path.Exists))
                return KeyManagerOperationResult.Conflict(new IOException($"The name {newFileName} is not available.")).WithValue<SshKeyFile>(null!);

            // Latin-1 maps every byte to one character, so the copy is identical.
            if (format is SshKeyFormat.OpenSSH && publicKey is not null) await CopyAsync(publicKey, format.ChangeExtension(targetPath));
            // An existing certificate can be newer than the one in the backup.
            var certificatePath = Path.WithCertificateExtension(targetPath);
            if (format is SshKeyFormat.OpenSSH && certificate is not null && !Path.Exists(certificatePath)) await CopyAsync(certificate, certificatePath);
            await CopyAsync(content, targetPath);

            key = _keyFactory.Create();
            await key.LoadAsync(SshKeyFileSource.FromDisk(targetPath));
            _sshKeysInternal.Add(key);
            Log(LogLevel.Debug, "Imported a key as {target}", targetPath);
            return KeyManagerOperationResult.Success(key);
        }
        catch (Exception e)
        {
            Log(LogLevel.Error, e, "Error importing the key {name}", newFileName);
            key?.Dispose();
            // None of these files existed before.
            foreach (var writtenFile in writtenFiles) File.Delete(writtenFile);
            return KeyManagerOperationResult.FromException(e).WithValue<SshKeyFile>(null!);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(content);
            // There is no backup to keep, because the import changes no existing file.
            EndOperation(false);
        }

        async Task CopyAsync(byte[] bytes, string path)
        {
            await _keyFileWriterService.WriteToFile(path, Encoding.Latin1.GetString(bytes), encoding: Encoding.Latin1);
            writtenFiles.Add(path);
        }
    }

    /// <param name="PrivateKey">The bytes of the private key file.</param>
    /// <param name="PublicKey">The bytes of the public key file, if there is one.</param>
    /// <param name="Certificate">The bytes of the certificate, if there is one.</param>
    /// <param name="ListedKey">The key in the collection if it does not have to be imported.</param>
    private sealed record KeyContent(byte[] PrivateKey, byte[]? PublicKey, byte[]? Certificate = null, SshKeyFile? ListedKey = null);

    private SshKeyFile? FindKey(string path) => _sshKeysInternal.FirstOrDefault(key => Path.FileSystemComparer.Equals(key.AbsoluteFilePath, path));

    /// <summary>
    ///     Triggers a re-search for SSH keys on disk and rebuilds the managed collection.
    /// </summary>
    /// <param name="token">A cancellation token.</param>
    /// <returns>A <see cref="KeyManagerOperationResult" /> indicating the outcome of the operation.</returns>
    public async ValueTask<KeyManagerOperationResult> RerunSearchAsync(CancellationToken token = default)
    {
        if (_directoryCrawler.IsSearching || !await _semaphoreSlim.WaitAsync(100, token))
            return KeyManagerOperationResult.FromException(
                new InvalidOperationException("Another key operation is in progress"));
        try
        {
            Processing = true;
            var oldKeys = _sshKeysInternal.ToArray();
            _sshKeysInternal.Clear();
            foreach (var oldKey in oldKeys) oldKey.Dispose();
            await foreach (var sshKey in _directoryCrawler.GetPossibleKeyFilesOnDiskAsyncEnumerable(token))
                await AddKeyAsync(sshKey);
            UnreachableKeyFiles = _directoryCrawler.UnreachableKeyFiles is { Count: > 0 } files ? string.Join(Environment.NewLine, files) : null;
        }
        catch (Exception e)
        {
            Log(LogLevel.Error, e, "Unhandled error during key re-search");
            return KeyManagerOperationResult.FromException(e);
        }
        finally
        {
            _semaphoreSlim.Release();
            Processing = false;
        }

        return KeyManagerOperationResult.Success();
    }

    private async Task AddKeyAsync(SshKeyFileSource keyFileSource)
    {
        if (FindKey(keyFileSource.AbsolutePath) is not null) return;
        var key = _keyFactory.Create();
        try
        {
            await key.LoadAsync(keyFileSource);
            _sshKeysInternal.Add(key);
        }
        catch (Exception e)
        {
            key.Dispose();
            Log(LogLevel.Error, e, "Error loading keyfile {filePath}", keyFileSource.AbsolutePath);
        }
    }

    /// <summary>
    ///     Waits for the running operation and starts the next one. Log and backups belong to the operation, so they must
    ///     only be touched between this method and <see cref="EndOperation" />.
    /// </summary>
    /// <returns><see langword="null" /> if the operation started, otherwise the result for the caller.</returns>
    private async ValueTask<KeyManagerOperationResult?> TryBeginOperationAsync(CancellationToken token)
    {
        try
        {
            if (!await _semaphoreSlim.WaitAsync(TimeSpan.FromSeconds(5), token))
                throw new InvalidOperationException("Another key operation is in progress");
        }
        catch (Exception e)
        {
            _logger.LogError(e, "The key operation was not started");
            return KeyManagerOperationResult.FromException(e);
        }

        try
        {
            Processing = true;
            _backupService.BeginOperationLog();
            return null;
        }
        catch (Exception e)
        {
            _logger.LogError(e, "The key operation was not started");
            EndOperation(true);
            return KeyManagerOperationResult.FromException(e);
        }
    }

    /// <summary>Removes the backups of a successful operation before the next operation can start.</summary>
    private void EndOperation(bool errorsOccurred)
    {
        try
        {
            _backupService.EndOperationLog(errorsOccurred);
        }
        finally
        {
            Processing = false;
            _semaphoreSlim.Release();
        }
    }

#pragma warning disable CA2254
    private void Log(LogLevel level, [StructuredMessageTemplate] string? message, params object?[] args)
    {
        _logger.Log(level, message, args);
        _backupService.WriteToOperationLog(level, message, args);
    }

    private void Log(LogLevel level, Exception? exception, [StructuredMessageTemplate] string? message,
        params object?[] args)
    {
        _logger.Log(level, exception, message, args);
        _backupService.WriteToOperationLog(level, exception, message, args);
    }
#pragma warning restore CA2254
}