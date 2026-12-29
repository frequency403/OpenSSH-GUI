namespace OpenSSH_GUI.Core.Lib.Agent;

/// <summary>Thrown when no SSH agent answers, because it is not running or not reachable.</summary>
public sealed class SshAgentUnavailableException(string message, Exception? innerException = null)
    : Exception(message, innerException);
