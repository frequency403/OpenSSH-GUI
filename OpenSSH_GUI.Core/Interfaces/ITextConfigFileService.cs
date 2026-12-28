namespace OpenSSH_GUI.Core.Interfaces;

/// <summary>
///     Reads and writes text configuration files that the user edits.
/// </summary>
public interface ITextConfigFileService
{
    /// <summary>
    ///     Reads the file, or returns an empty string if it does not exist.
    /// </summary>
    /// <param name="path">The path of the file.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    Task<string> ReadAsync(string path, CancellationToken cancellationToken = default);

    /// <summary>
    ///     Replaces the file atomically. The previous content is kept next to it with the extension <c>.bak</c>.
    /// </summary>
    /// <param name="path">The path of the file. A symbolic link stays intact and its target is replaced.</param>
    /// <param name="content">The new content.</param>
    /// <param name="expectedContent">The content that was read before editing.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <exception cref="IOException">The file no longer matches <paramref name="expectedContent" />.</exception>
    Task WriteAsync(string path, string content, string expectedContent, CancellationToken cancellationToken = default);
}
