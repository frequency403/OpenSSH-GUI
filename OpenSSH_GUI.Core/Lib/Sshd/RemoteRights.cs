namespace OpenSSH_GUI.Core.Lib.Sshd;

/// <summary>How a command on the server gets root rights.</summary>
internal enum RemoteRights
{
    Root,
    Sudo,
    SudoWithPassword
}
