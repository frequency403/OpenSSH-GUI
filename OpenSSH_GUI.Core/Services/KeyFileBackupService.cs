using JetBrains.Annotations;
using Microsoft.Extensions.Logging;
using OpenSSH_GUI.Core.Extensions;
using OpenSSH_GUI.Core.Interfaces;
using OpenSSH_GUI.Core.Lib.Misc;
using Serilog;
using Serilog.Extensions.Logging;

namespace OpenSSH_GUI.Core.Services;

/// <summary>
///     Default implementation of <see cref="IKeyFileBackupService" />.
///     Manages per-operation backup directories and a scoped Serilog file logger
///     that captures diagnostic output for potentially destructive SSH key file operations.
///     The application logger is intentionally not held by this service — callers are
///     responsible for their own application-level logging channel.
/// </summary>
public sealed class KeyFileBackupService : IKeyFileBackupService, IDisposable
{
    private const string BackupFileExtension = "bak";

    private const UnixFileMode OwnerOnlyDirectoryMode =
        UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;

    /// <summary>Contains one directory for each operation, also for those of other running instances.</summary>
    private static string BaseDirectory =>
        Path.Combine(SshConfigFilesExtension.GetBaseSshPath(), AppDomain.CurrentDomain.FriendlyName);

    private string? _operationDirectory;

    private SerilogLoggerFactory? _loggerFactory;

    private ILogger<KeyFileBackupService>? _operationLogger;

    /// <inheritdoc />
    public void Dispose() { _loggerFactory?.Dispose(); }

    /// <inheritdoc />
    public IReadOnlyList<BackedUpFile> BackupFiles(params FileInfo[] files)
    {
        if (_operationDirectory is not { } directory)
            throw new InvalidOperationException("Files can only be backed up during an operation.");
        var backups = new List<BackedUpFile>();
        foreach (var file in files.Where(file => File.Exists(file.FullName)))
        {
            var destination = Path.Combine(directory, string.Join(".", file.Name, BackupFileExtension));
            WriteToOperationLog(LogLevel.Debug, "Backing up file {file} to {destination}", file.FullName, destination);
            var backup = new BackedUpFile
            {
                InitialFile = file,
                BackupFile = new FileInfo(destination)
            };
            backup.Backup();
            WriteToOperationLog(LogLevel.Debug, "Successfully backed up file {file}", file.FullName);
            backups.Add(backup);
        }

        return backups;
    }

    /// <inheritdoc />
    public void RestoreBackupFiles(params BackedUpFile[] files)
    {
        foreach (var file in files)
        {
            WriteToOperationLog(
                LogLevel.Debug, "Restoring backup file {file} to {destination}",
                file.BackupFile.FullName, file.InitialFile.FullName);
            file.Restore();
            WriteToOperationLog(LogLevel.Debug, "Successfully restored backup file {file}", file.BackupFile.FullName);
        }
    }

    /// <inheritdoc />
    public void BeginOperationLog()
    {
        if (_operationLogger is not null) return;

        var directory = Path.Combine(BaseDirectory, Guid.NewGuid().ToString("N"));
        // The directory holds copies of private keys - restrict it to the owner.
        if (OperatingSystem.IsWindows())
        {
            Directory.CreateDirectory(directory);
        }
        else
        {
            Directory.CreateDirectory(BaseDirectory, OwnerOnlyDirectoryMode);
            File.SetUnixFileMode(BaseDirectory, OwnerOnlyDirectoryMode);
            Directory.CreateDirectory(directory, OwnerOnlyDirectoryMode);
        }

        _operationDirectory = directory;

        var operationLogFile = Path.Combine(directory, Path.ChangeExtension("operation_log", "log"));
        _loggerFactory = new SerilogLoggerFactory(
            new LoggerConfiguration()
                .WriteTo.File(operationLogFile)
                .MinimumLevel.Verbose()
                .CreateLogger(), true);
        _operationLogger = _loggerFactory.CreateLogger<KeyFileBackupService>();
    }

    /// <inheritdoc />
    public void EndOperationLog(bool errorsOccurred = false)
    {
        if (_operationLogger is null) return;
        _operationLogger = null;
        _loggerFactory?.Dispose();
        _loggerFactory = null;
        var directory = _operationDirectory;
        _operationDirectory = null;
        if (errorsOccurred || directory is null) return;
        try
        {
            Directory.Delete(directory, true);
            // Directories of failed operations stay, because they can contain the only copy of a key.
            if (!Directory.EnumerateFileSystemEntries(BaseDirectory).Any()) Directory.Delete(BaseDirectory);
        }
        catch (Exception e)
        {
            // Intentionally swallowed — backup directory cleanup is best-effort.
            // The caller's application logger should have already captured context.
            _ = e;
        }
    }

#pragma warning disable CA2254
    /// <inheritdoc />
    public void WriteToOperationLog(LogLevel level, [StructuredMessageTemplate] string? message,
        params object?[] args)
    {
        _operationLogger?.Log(level, message, args);
    }

    /// <inheritdoc />
    public void WriteToOperationLog(LogLevel level, Exception? exception,
        [StructuredMessageTemplate] string? message, params object?[] args)
    {
        _operationLogger?.Log(level, exception, message, args);
    }
#pragma warning restore CA2254
}