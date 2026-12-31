namespace OpenSSH_GUI.SshConfig.Editing;

/// <summary>A file of the server configuration.</summary>
/// <param name="Path">The absolute path on the computer that the file belongs to.</param>
/// <param name="Text">The content.</param>
public sealed record SshdConfigFile(string Path, string Text);
