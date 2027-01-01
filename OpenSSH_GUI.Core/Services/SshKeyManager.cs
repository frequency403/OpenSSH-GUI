using System.Collections.ObjectModel;
using System.Security.Cryptography;
using System.Text;
using JetBrains.Annotations;
using Microsoft.Extensions.Logging;
using OpenSSH_GUI.Core.Enums;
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
    private readonly List<string> _unreadableKeyFiles = [];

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

    /// <summary>The private keys that the last search found but could not load, so they are not in <see cref="SshKeys" />.</summary>
    public IReadOnlyList<string> UnreadableKeyFiles => _unreadableKeyFiles;

    /// <inheritdoc />
    public void Dispose()
    {
        _semaphoreSlim.Dispose();
        foreach (var sshKeyFile in SshKeys) sshKeyFile.Dispose();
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
    public ValueTask<KeyManagerOperationResult> ChangePasswordOfKeyAsync(SshKeyFile key,
        ReadOnlyMemory<byte> newPassword,
        Encoding? encoding = null, CancellationToken token = default) => RunAsync(
        async changes =>
        {
            encoding ??= Encoding.UTF8;
            var (privateKeyFile, format, path) = GetUnlockedKey(key);
            changes.BackUp(key.KeyFiles);

            // Re-encrypt in-process: the decrypted key is already loaded, so no passphrase has to be
            // handed to an external process (command lines are readable by other local users).
            var privateKeyContent = await Task.Run(() =>
            {
                var newEncryption = CreateEncryption(newPassword.Span, encoding, format);
                return format is SshKeyFormat.OpenSSH
                    ? privateKeyFile.ToOpenSshFormat(newEncryption)
                    : privateKeyFile.ToPuttyFormat(newEncryption, format);
            }, token);

            // The public key does not change with the passphrase, only the private key file is rewritten.
            await _keyFileWriterService.WriteToFile(path, privateKeyContent, true);
            await key.LoadAsync(SshKeyFileSource.FromDisk(path), newPassword);
            Log(LogLevel.Debug, "Successfully changed password of key {key}", path);
            return new KeyManagerOperationResult.Success();
        }, "change the password", token);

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
    public ValueTask<KeyManagerOperationResult> TryDeleteKeyAsync(SshKeyFile key,
        CancellationToken token = default) => RunAsync(
        changes =>
        {
            changes.BackUp(key.KeyFiles);
            foreach (var keyFile in key.KeyFiles) keyFile.Delete();
            Log(LogLevel.Debug, "Successfully deleted key {key}", key.AbsoluteFilePath);
            _sshKeysInternal.Remove(key);
            key.Dispose();
            return Task.FromResult<KeyManagerOperationResult>(new KeyManagerOperationResult.Success());
        }, "delete the key", token);

    /// <summary>Deletes a public key whose private key does not exist.</summary>
    /// <param name="path">The path of the <c>.pub</c> file.</param>
    /// <param name="token">A cancellation token.</param>
    /// <returns>The result. It contains an error if there is a private key with this name in the meantime.</returns>
    public ValueTask<KeyManagerOperationResult> DeleteOrphanedPublicKeyAsync(string path, CancellationToken token = default) => RunAsync(
        changes =>
        {
            var privateKey = Path.WithoutKeyExtension(path);
            if (privateKey == path) throw new ArgumentException("The file is not a public key.", nameof(path));
            if (File.Exists(privateKey)) throw new KeyOperationException(KeyOperationError.FileExists, Path.GetFileName(privateKey));
            changes.BackUp([new FileInfo(path)]);
            File.Delete(path);
            Log(LogLevel.Debug, "Successfully deleted public key {key}", path);
            return Task.FromResult<KeyManagerOperationResult>(new KeyManagerOperationResult.Success());
        }, "delete the public key", token);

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
    public ValueTask<KeyManagerOperationResult> RenameKeyAsync(SshKeyFile key, string newFileName,
        bool overwrite = false, CancellationToken token = default) => RunAsync(
        async changes =>
        {
            if (key is not { AbsoluteFilePath: { } currentPath, Format: { } format }) throw new KeyOperationException(KeyOperationError.NotLoaded);
            ThrowIfInvalid(newFileName);

            var newPath = format.ChangeExtension(Path.Combine(Path.GetDirectoryName(currentPath)!, newFileName), false);
            if (newPath == currentPath) return new KeyManagerOperationResult.Success();

            // A different capitalization is the same file on Windows and macOS, so it is not a conflict.
            var ownFiles = format.GetKeyFilePaths(currentPath);
            var existingFiles = format.GetKeyFilePaths(newPath)
                .Except(ownFiles, Path.FileSystemComparer)
                .Where(File.Exists)
                .ToArray();
            if (!overwrite && existingFiles is [var existing, ..]) return new KeyManagerOperationResult.Conflict(existing);

            changes.BackUp([..key.KeyFiles, ..existingFiles.Select(file => new FileInfo(file))]);

            // Without this, the public key of the overwritten key would stay when this key has none.
            foreach (var existingFile in existingFiles) File.Delete(existingFile);
            foreach (var (source, target) in ownFiles.Zip(format.GetKeyFilePaths(newPath)).Where(pair => File.Exists(pair.First)))
            {
                await Task.Run(() => File.Move(source, target, true), token);
                changes.Created(target);
                Log(LogLevel.Debug, "Successfully renamed file {file} to {newFileName}", source, target);
            }

            await key.LoadAsync(SshKeyFileSource.FromDisk(newPath));
            return new KeyManagerOperationResult.Success();
        }, "rename the key", token);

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
    public ValueTask<KeyManagerOperationResult> RestrictPermissionsAsync(SshKeyFile key, bool takeOwnership = false,
        CancellationToken token = default) => RunAsync(
        async _ =>
        {
            try
            {
                if (key.AbsoluteFilePath is not { Length: > 0 } path) throw new KeyOperationException(KeyOperationError.NotLoaded);
                if (takeOwnership) await _fileOwnershipService.TakeOwnershipAsync(path, token);
                await Task.Run(() => KeyFilePermissions.RestrictToOwner(path), token);
                Log(LogLevel.Information, "Restricted the permissions of {key}", path);
                return new KeyManagerOperationResult.Success();
            }
            finally
            {
                key.UpdatePermissions();
            }
        }, "restrict the permissions", token);

    /// <summary>
    ///     Changes the format of an existing SSH key.
    /// </summary>
    /// <param name="key">The SSH key file to change.</param>
    /// <param name="newFormat">The target SSH key format.</param>
    /// <param name="token">A cancellation token.</param>
    /// <returns>A task representing the asynchronous operation.</returns>
    public ValueTask<KeyManagerOperationResult> ChangeFormatOfKeyAsync(
        SshKeyFile key,
        SshKeyFormat newFormat,
        CancellationToken token = default) => RunAsync(
        async changes =>
        {
            var (privateKeyFile, format, path) = GetUnlockedKey(key);
            path = Path.GetFullPath(path);

            // The key may replace its own files, but never the files of another key with the same name.
            string[] newFiles = [..newFormat.GetKeyFilePaths(path).Except(format.GetKeyFilePaths(path), Path.FileSystemComparer)];
            if (newFiles.FirstOrDefault(File.Exists) is { } foreignFile) throw new KeyOperationException(KeyOperationError.FileExists, foreignFile);

            changes.BackUp(key.KeyFiles);
            // The writer can fail after the first file.
            changes.Created(newFiles);
            var newPath = newFormat.ChangeExtension(path, false);
            var encryption = key.Password.ToSshKeyEncryption();
            var oldFiles = key.KeyFiles;
            string[] writtenFiles =
            [
                ..await Task.Run(async () =>
                    await _keyFileWriterService.WriteToFileInSpecificFormat(newFormat, encryption, privateKeyFile, newPath, true), token)
            ];

            await key.LoadAsync(SshKeyFileSource.FromDisk(newPath));
            foreach (var oldFile in oldFiles.Where(file => !writtenFiles.Contains(file.FullName, Path.FileSystemComparer))) oldFile.Delete();
            Log(LogLevel.Debug, "Successfully changed format of key {key} to {format}", newPath, newFormat);
            return new KeyManagerOperationResult.Success();
        }, "change the format", token);

    /// <summary>
    ///     Generates a new SSH key and adds it to the managed collection.
    /// </summary>
    /// <param name="fullFilePath">The full path where the new key should be stored.</param>
    /// <param name="generateParamsInfo">Parameters for key generation.</param>
    /// <returns>A <see cref="KeyManagerOperationResult" /> indicating the outcome of the operation.</returns>
    public ValueTask<KeyManagerOperationResult> GenerateNewKey(string fullFilePath, SshKeyGenerateInfo generateParamsInfo) => RunAsync(
        async _ =>
        {
            // The written files can differ from fullFilePath, because the key format determines the extension.
            var files = generateParamsInfo.KeyFormat.GetKeyFilePaths(fullFilePath);
            if (files.FirstOrDefault(File.Exists) is { } existing) throw new KeyOperationException(KeyOperationError.FileExists, existing);
            var key = await _keyGenerator.Generate(generateParamsInfo.KeyFormat.ChangeExtension(fullFilePath, false), generateParamsInfo);
            _sshKeysInternal.Add(key);
            return new KeyManagerOperationResult.KeyAdded(key);
        }, "generate the key", CancellationToken.None);

    /// <summary>
    ///     Creates a key on a security key and adds its file to the managed collection. It waits until the user touched the device.
    /// </summary>
    /// <param name="fullFilePath">The full path of the file for the key.</param>
    /// <param name="createAsync">Creates the private and the public key file. It never replaces a file.</param>
    public ValueTask<KeyManagerOperationResult> AddSecurityKeyAsync(string fullFilePath, Func<Task> createAsync) => RunAsync(
        async _ =>
        {
            if (SshKeyFormat.OpenSSH.GetKeyFilePaths(fullFilePath).FirstOrDefault(File.Exists) is { } existing)
                throw new KeyOperationException(KeyOperationError.FileExists, existing);
            await createAsync();
            var key = _keyFactory.Create();
            try
            {
                await key.LoadAsync(SshKeyFileSource.FromDisk(fullFilePath));
            }
            catch
            {
                key.Dispose();
                throw;
            }

            _sshKeysInternal.Add(key);
            return new KeyManagerOperationResult.KeyAdded(key);
        }, "create the security key", CancellationToken.None);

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
    ///     the search would ignore it. The error <see cref="KeyOperationError.NotAPrivateKey" /> means that the file is not a private key.
    /// </returns>
    public ValueTask<KeyManagerOperationResult> ImportKeyAsync(string sourcePath, string directory,
        string? newFileName = null, CancellationToken token = default)
    {
        return ImportAsync(ReadAsync, directory, newFileName ?? Path.GetFileName(sourcePath), token);

        async Task<ImportSource> ReadAsync()
        {
            sourcePath = Path.GetFullPath(sourcePath);
            if (FindKey(sourcePath) is { } listedKey) return listedKey;
            if (!File.Exists(sourcePath) || PrivateKeyHeader.Read(sourcePath) is not { } format)
                throw new KeyOperationException(KeyOperationError.NotAPrivateKey, sourcePath);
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
    public ValueTask<KeyManagerOperationResult> ImportKeyAsync(SshBackupKey key, string directory,
        string? newFileName = null, CancellationToken token = default) =>
        // The import clears the content, but the backup is still needed to try another name.
        ImportAsync(() => Task.FromResult<ImportSource>(new KeyContent([..key.PrivateKey], key.PublicKey, key.Certificate)), directory, newFileName ?? key.FileName, token);

    private ValueTask<KeyManagerOperationResult> ImportAsync(Func<Task<ImportSource>> readAsync, string directory, string newFileName, CancellationToken token) => RunAsync(
        async changes =>
        {
            var source = await readAsync();
            if (source is SshKeyFile listedKey) return new KeyManagerOperationResult.KeyAdded(listedKey);
            if (source is not KeyContent content) throw new KeyOperationException(KeyOperationError.NotAPrivateKey, newFileName);
            SshKeyFile? key = null;
            try
            {
                if (PrivateKeyHeader.Read(new MemoryStream(content.PrivateKey)) is not { } format)
                    throw new KeyOperationException(KeyOperationError.NotAPrivateKey, newFileName);
                ThrowIfInvalid(newFileName);

                var targetPath = format.ChangeExtension(Path.Combine(Path.GetFullPath(directory), newFileName), false);
                if (FindKey(targetPath) is { } existingKey && File.Exists(targetPath) &&
                    (await File.ReadAllBytesAsync(targetPath, token)).AsSpan().SequenceEqual(content.PrivateKey))
                    return new KeyManagerOperationResult.KeyAdded(existingKey);
                if (DirectoryCrawler.IsIgnoredName(Path.GetFileName(targetPath)) || format.GetKeyFilePaths(targetPath).Any(Path.Exists))
                    return new KeyManagerOperationResult.Conflict(targetPath);

                if (format is SshKeyFormat.OpenSSH && content.PublicKey is { } publicKey) await CopyAsync(publicKey, format.ChangeExtension(targetPath));
                // An existing certificate can be newer than the one in the backup.
                var certificatePath = Path.WithCertificateExtension(targetPath);
                if (format is SshKeyFormat.OpenSSH && content.Certificate is { } certificate && !Path.Exists(certificatePath)) await CopyAsync(certificate, certificatePath);
                await CopyAsync(content.PrivateKey, targetPath);

                key = _keyFactory.Create();
                await key.LoadAsync(SshKeyFileSource.FromDisk(targetPath));
                _sshKeysInternal.Add(key);
                Log(LogLevel.Debug, "Imported a key as {target}", targetPath);
                return new KeyManagerOperationResult.KeyAdded(key);
            }
            catch
            {
                key?.Dispose();
                throw;
            }
            finally
            {
                CryptographicOperations.ZeroMemory(content.PrivateKey);
            }

            async Task CopyAsync(byte[] bytes, string path)
            {
                // Latin-1 maps every byte to one character, so the copy is identical.
                await _keyFileWriterService.WriteToFile(path, Encoding.Latin1.GetString(bytes), encoding: Encoding.Latin1);
                changes.Created(path);
            }
        }, "import the key", token);

    /// <param name="PrivateKey">The bytes of the private key file.</param>
    /// <param name="PublicKey">The bytes of the public key file, if there is one.</param>
    /// <param name="Certificate">The bytes of the certificate, if there is one.</param>
    private sealed record KeyContent(byte[] PrivateKey, byte[]? PublicKey, byte[]? Certificate = null);

    /// <summary>The content of a new key, or the key of the collection that already belongs to the file.</summary>
    private union ImportSource(KeyContent, SshKeyFile);

    /// <exception cref="KeyOperationException">The key is locked or not loaded.</exception>
    private static (PrivateKeyFile PrivateKey, SshKeyFormat Format, string Path) GetUnlockedKey(SshKeyFile key) =>
        key is { PrivateKeyFile: { } privateKey, Format: { } format, AbsoluteFilePath: { Length: > 0 } path }
            ? (privateKey, format, path)
            : throw new KeyOperationException(KeyOperationError.NotLoaded);

    private static void ThrowIfInvalid(string fileName)
    {
        if (fileName != Path.GetFileName(fileName) || fileName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            throw new KeyOperationException(KeyOperationError.InvalidFileName, fileName);
    }

    private SshKeyFile? FindKey(string path) => _sshKeysInternal.FirstOrDefault(key => Path.FileSystemComparer.Equals(key.AbsoluteFilePath, path));

    /// <summary>
    ///     Triggers a re-search for SSH keys on disk and rebuilds the managed collection.
    /// </summary>
    /// <param name="token">A cancellation token.</param>
    /// <returns>A <see cref="KeyManagerOperationResult" /> indicating the outcome of the operation.</returns>
    public async ValueTask<KeyManagerOperationResult> RerunSearchAsync(CancellationToken token = default)
    {
        if (_directoryCrawler.IsSearching) return new KeyManagerOperationResult.Failure(new KeyOperationException(KeyOperationError.Busy));
        // The search changes no files, so it needs neither a log of its own nor backups.
        if (await TryLockAsync(TimeSpan.FromMilliseconds(100), token) is { } notStarted) return notStarted;
        try
        {
            var oldKeys = _sshKeysInternal.ToArray();
            _sshKeysInternal.Clear();
            _unreadableKeyFiles.Clear();
            foreach (var oldKey in oldKeys) oldKey.Dispose();
            await foreach (var sshKey in _directoryCrawler.GetPossibleKeyFilesOnDiskAsyncEnumerable(token))
                await AddKeyAsync(sshKey);
            UnreachableKeyFiles = _directoryCrawler.UnreachableKeyFiles is { Count: > 0 } files ? string.Join(Environment.NewLine, files) : null;
            return new KeyManagerOperationResult.Success();
        }
        catch (Exception e)
        {
            Log(LogLevel.Error, e, "Unhandled error during key re-search");
            return KeyManagerOperationResult.FromException(e);
        }
        finally
        {
            Unlock();
        }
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
            _unreadableKeyFiles.Add(keyFileSource.AbsolutePath);
            Log(LogLevel.Error, e, "Error loading keyfile {filePath}", keyFileSource.AbsolutePath);
        }
    }

    /// <summary>
    ///     Waits for the running operation and then runs the next one. After an error, all files are as they were before. Log and backups
    ///     belong to the operation, so all checks and changes of files have to be part of it.
    /// </summary>
    /// <param name="operation">Changes the files and registers each change before or directly after it.</param>
    /// <param name="purpose">What the operation does, for the log.</param>
    /// <param name="token">A token to cancel the operation.</param>
    private async ValueTask<KeyManagerOperationResult> RunAsync(Func<FileChanges, Task<KeyManagerOperationResult>> operation, string purpose, CancellationToken token)
    {
        if (await TryLockAsync(TimeSpan.FromSeconds(5), token) is { } notStarted) return notStarted;
        var changes = new FileChanges(_backupService);
        var keepBackups = false;
        try
        {
            _backupService.BeginOperationLog();
            return await operation(changes);
        }
        catch (Exception e)
        {
            Log(e is OperationCanceledException ? LogLevel.Information : LogLevel.Error, e, "Failed to {purpose}", purpose);
            keepBackups = changes.HasBackups;
            var errors = changes.Revert();
            foreach (var error in errors) Log(LogLevel.Warning, error, "A change of the files could not be reverted");
            return KeyManagerOperationResult.FromException(errors.Count == 0 ? e : new AggregateException([e, ..errors]));
        }
        finally
        {
            try
            {
                // Removes the backups of a successful operation before the next operation can start.
                _backupService.EndOperationLog(keepBackups);
            }
            finally
            {
                Unlock();
            }
        }
    }

    /// <returns><see langword="null" /> if the operation can start, otherwise the result for the caller.</returns>
    private async ValueTask<KeyManagerOperationResult?> TryLockAsync(TimeSpan timeout, CancellationToken token)
    {
        try
        {
            if (!await _semaphoreSlim.WaitAsync(timeout, token)) throw new KeyOperationException(KeyOperationError.Busy);
            Processing = true;
            return null;
        }
        catch (Exception e)
        {
            _logger.LogError(e, "The key operation was not started");
            return KeyManagerOperationResult.FromException(e);
        }
    }

    private void Unlock()
    {
        Processing = false;
        _semaphoreSlim.Release();
    }

    /// <summary>The changes of one operation, so that they can be reverted.</summary>
    private sealed class FileChanges(IKeyFileBackupService backupService)
    {
        private readonly List<BackedUpFile> _backups = [];
        private readonly List<string> _created = [];

        public bool HasBackups => _backups.Count > 0;

        /// <summary>Has to be called before files are changed or deleted.</summary>
        public void BackUp(FileInfo[] files) => _backups.AddRange(backupService.BackupFiles(files));

        /// <summary>Files that did not exist before the operation, or whose previous content is in the backup.</summary>
        public void Created(params IEnumerable<string> files) => _created.AddRange(files);

        /// <returns>The errors. One file that cannot be reverted does not keep the others from it.</returns>
        public IReadOnlyList<Exception> Revert()
        {
            var errors = new List<Exception>();
            foreach (var file in _created) Try(() => File.Delete(file));
            foreach (var backup in _backups) Try(() => backupService.RestoreBackupFiles(backup));
            return errors;

            void Try(Action action)
            {
                try
                {
                    action();
                }
                catch (Exception e)
                {
                    errors.Add(e);
                }
            }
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