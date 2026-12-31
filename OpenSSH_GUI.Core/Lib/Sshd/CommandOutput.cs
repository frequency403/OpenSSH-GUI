namespace OpenSSH_GUI.Core.Lib.Sshd;

/// <summary>The result of a command that ended.</summary>
internal sealed record CommandOutput(int ExitCode, string Output, string Error);
