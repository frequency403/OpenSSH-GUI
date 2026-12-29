using Microsoft.Extensions.Logging;
using OpenSSH_GUI.Core.Interfaces;
using OpenSSH_GUI.Core.Lib.Misc;

namespace OpenSSH_GUI.Core.Services;

/// <inheritdoc />
public sealed class TextConfigFileService(ILogger<TextConfigFileService> logger) : ITextConfigFileService
{
    private const UnixFileMode OwnerOnlyFileMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;

    /// <inheritdoc />
    public async Task<string> ReadAsync(string path, CancellationToken cancellationToken = default) =>
        (await ReadContentAsync(path, cancellationToken)).Text;

    private static async Task<TextContent> ReadContentAsync(string path, CancellationToken cancellationToken) =>
        TextContent.Read(File.Exists(path) ? await File.ReadAllBytesAsync(path, cancellationToken) : []);

    /// <inheritdoc />
    public async Task WriteAsync(string path, string content, string expectedContent, CancellationToken cancellationToken = default)
    {
        var current = await ReadContentAsync(path, cancellationToken);
        if (current.Text != expectedContent)
            throw new IOException($"{path} was changed by another program.");

        // Replacing the link itself would detach configurations that are managed in a dotfiles repository.
        var file = new FileInfo(path);
        var target = (file.LinkTarget is null ? null : file.ResolveLinkTarget(true)?.FullName) ?? file.FullName;
        var exists = File.Exists(target);
        var temporary = $"{target}.{Guid.NewGuid():N}.tmp";
        var options = new FileStreamOptions
        {
            Access = FileAccess.Write,
            Mode = FileMode.CreateNew,
            Share = FileShare.None
        };
        if (!OperatingSystem.IsWindows()) options.UnixCreateMode = OwnerOnlyFileMode;

        try
        {
            await using (var writer = new StreamWriter(temporary, current.Encoding, options))
            {
                await writer.WriteAsync(content.AsMemory(), cancellationToken);
            }

            if (exists)
            {
                if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(temporary, File.GetUnixFileMode(target));
                File.Replace(temporary, target, $"{target}.bak");
            }
            else
            {
                File.Move(temporary, target);
            }

            logger.LogInformation("Saved configuration file {path}", target);
        }
        catch (Exception e)
        {
            logger.LogError(e, "Failed to save configuration file {path}", target);
            throw;
        }
        finally
        {
            File.Delete(temporary);
        }
    }
}
