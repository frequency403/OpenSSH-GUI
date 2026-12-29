using System.Buffers;
using System.Text;
using Microsoft.Extensions.Logging;
using OpenSSH_GUI.Core.Extensions;
using OpenSSH_GUI.Core.Interfaces;
using Renci.SshNet;
using SshNet.Keygen;
using SshNet.Keygen.Extensions;
using SshNet.Keygen.SshKeyEncryption;

namespace OpenSSH_GUI.Core.Services;

/// <summary>
///     Provides functionality to write content or SSH key files to the filesystem.
/// </summary>
public class KeyFileWriterService(ILogger<KeyFileWriterService> logger) : IKeyFileWriterService
{
    private const UnixFileMode OwnerOnlyFileMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;

    /// <inheritdoc />
    public async ValueTask WriteToFile(string filePath, string content,
        bool overwrite = false, Encoding? encoding = null)
    {
        if (encoding is null)
        {
            encoding ??= Encoding.UTF8;
            logger.LogDebug("Using default encoding: {encoding}", encoding.EncodingName);
        }
        else
        {
            logger.LogDebug("Using encoding: {encoding}", encoding.EncodingName);
        }

        var fileInfo = new FileInfo(filePath);
        if (fileInfo.Exists && !overwrite)
        {
            logger.LogWarning("File {filePath} already exists. Skipping write operation.", filePath);
            throw new IOException("File already exists");
        }

        // Replacing the link itself would detach keys that are managed in another directory.
        var target = (fileInfo.LinkTarget is null ? null : fileInfo.ResolveLinkTarget(true)?.FullName) ?? fileInfo.FullName;
        var temporary = $"{target}.{Guid.NewGuid():N}.tmp";
        var options = new FileStreamOptions
        {
            BufferSize = 0,
            Access = FileAccess.Write,
            Mode = FileMode.CreateNew,
            Share = FileShare.None
        };
        if (!OperatingSystem.IsWindows()) options.UnixCreateMode = OwnerOnlyFileMode;

        try
        {
            await using (var fileStream = new FileStream(temporary, options))
            {
                WriteContent(fileStream, content, encoding);
                fileStream.Flush(true);
            }

            // The old key stays complete until the new one is on the disk. Move fails when the file exists in the meantime.
            if (File.Exists(target) && overwrite) File.Replace(temporary, target, null);
            else File.Move(temporary, target);
            logger.LogDebug("Successfully wrote file {filePath}", filePath);
        }
        catch (Exception e)
        {
            logger.LogError(e, "Error while writing file {filePath}", filePath);
            throw;
        }
        finally
        {
            File.Delete(temporary);
        }
    }

    private static void WriteContent(FileStream fileStream, string content, Encoding encoding)
    {
        byte[]? rented = null;
        var maxByteCount = encoding.GetMaxByteCount(content.Length);
        var buffer = maxByteCount <= 256
            ? stackalloc byte[256]
            : rented = ArrayPool<byte>.Shared.Rent(maxByteCount);
        try
        {
            var writtenBytes = encoding.GetBytes(content, buffer);
            fileStream.Write(buffer[..writtenBytes]);
        }
        finally
        {
            buffer.Clear();
            if (rented is not null) ArrayPool<byte>.Shared.Return(rented);
        }
    }

    /// <inheritdoc />
    public async ValueTask<IEnumerable<string>> WriteToFileInSpecificFormat(
        SshKeyFormat format,
        ISshKeyEncryption encryption,
        IPrivateKeySource privateKeySource, string filePath, bool overwrite = false)
    {
        var privateKeyFileContent = format is SshKeyFormat.OpenSSH
            ? privateKeySource.ToOpenSshFormat(encryption)
            : privateKeySource.ToPuttyFormat(encryption, format);
        var writtenFiles = new List<string>();
        switch (format)
        {
            case SshKeyFormat.PuTTYv2:
            case SshKeyFormat.PuTTYv3:
                break;
            case SshKeyFormat.OpenSSH:
            default:
            {
                var pubKeyFormat = format.ChangeExtension(filePath);
                try
                {
                    await WriteToFile(pubKeyFormat, privateKeySource.ToOpenSshPublicFormat(), overwrite);
                }
                catch (Exception e)
                {
                    logger.LogError(e, "Failed to write public key file {filePath}", pubKeyFormat);
                    throw;
                }

                writtenFiles.Add(pubKeyFormat);
                break;
            }
        }

        var privateFilePath = format.ChangeExtension(filePath, false);
        try
        {
            await WriteToFile(privateFilePath, privateKeyFileContent, overwrite);
        }
        catch (Exception e)
        {
            logger.LogError(e, "Failed to write private key file {filePath}", privateFilePath);
            throw;
        }
        writtenFiles.Add(privateFilePath);
        return writtenFiles;
    }


    /// <inheritdoc />
    public ValueTask<IEnumerable<string>> WriteToFileInSpecificFormat(
        SshKeyGenerateInfo generateInfo,
        GeneratedPrivateKey createdKey, string filePath, bool overwrite = false) => WriteToFileInSpecificFormat(
        generateInfo.KeyFormat, generateInfo.Encryption, createdKey, filePath,
        overwrite);
}