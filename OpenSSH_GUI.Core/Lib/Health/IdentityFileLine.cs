namespace OpenSSH_GUI.Core.Lib.Health;

/// <summary>An <c>IdentityFile</c> line of the SSH config or of a file that it includes.</summary>
/// <param name="Path">The full path of the key.</param>
/// <param name="Value">The path as it is written in the file.</param>
/// <param name="ConfigFile">The file with the line.</param>
/// <param name="Line">The number of the line, starting at 1.</param>
public sealed record IdentityFileLine(string Path, string Value, string ConfigFile, int Line);
