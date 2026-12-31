using OpenSSH_GUI.Core.Enums;

namespace OpenSSH_GUI.Core.Lib.Keys;

/// <summary>An operation of the key manager was refused. The message is only for the log.</summary>
/// <param name="error">The reason.</param>
/// <param name="path">The file that the reason is about.</param>
public sealed class KeyOperationException(KeyOperationError error, string? path = null) : Exception($"{error}: {path}")
{
    public KeyOperationError Error { get; } = error;

    /// <summary>The name of the file without its directory.</summary>
    public string? FileName { get; } = Path.GetFileName(path);
}
