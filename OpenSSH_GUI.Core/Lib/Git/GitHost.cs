using OpenSSH_GUI.Core.Lib.Keys;

namespace OpenSSH_GUI.Core.Lib.Git;

/// <summary>A website that hosts Git repositories and recognizes its users by their SSH key.</summary>
/// <param name="Name">The name shown to the user.</param>
/// <param name="HostName">The SSH server.</param>
/// <param name="KeyPage">The page where a signed-in user adds a public key.</param>
/// <param name="User">The user name of the SSH login, which is the same for all accounts.</param>
public sealed record GitHost(string Name, string HostName, Uri KeyPage, string User = "git")
{
    public static GitHost GitHub { get; } = new("GitHub", "github.com", new Uri("https://github.com/settings/ssh/new"));
    public static GitHost GitLab { get; } = new("GitLab", "gitlab.com", new Uri("https://gitlab.com/-/user_settings/ssh_keys"));
}

/// <summary>A key that is set up for a Git host.</summary>
public sealed record GitHostKey(GitHost Host, SshKeyFile Key);
