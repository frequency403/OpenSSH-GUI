namespace OpenSSH_GUI.SshConfig.Editing;

/// <summary>
///     Describes a <c>Host</c> block that is added to an SSH configuration.
/// </summary>
/// <param name="Alias">The name used on the command line, e.g. <c>ssh alias</c>.</param>
/// <param name="HostName">The host name or address to connect to.</param>
/// <param name="User">The user name to log in with.</param>
/// <param name="Port">The port to connect to.</param>
/// <param name="IdentityFile">The private key file used for authentication.</param>
/// <param name="IdentitiesOnly">Whether SSH offers only this key and no other key of the agent.</param>
public sealed record SshHostEntry(
    string Alias,
    string? HostName = null,
    string? User = null,
    int? Port = null,
    string? IdentityFile = null,
    bool IdentitiesOnly = false);
