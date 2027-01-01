using Material.Icons;

namespace OpenSSH_GUI.Core.Lib.Git;

/// <summary>
///     The preset for a kind of Git website. A new provider only needs an entry in <see cref="All" />. Existing entries keep
///     their name, because the settings file refers to it.
/// </summary>
/// <param name="Name">The name of the product.</param>
/// <param name="Icon">The icon in the menu.</param>
/// <param name="KeyPagePath">The page for public keys, relative to the web address. Without it the user enters the address.</param>
/// <param name="WebAddress">The public website of the provider, if there is one.</param>
/// <param name="Port">The port that the SSH server uses by default.</param>
public sealed record GitProvider(string Name, MaterialIconKind Icon, string? KeyPagePath, Uri? WebAddress = null, int Port = GitHost.DefaultPort)
{
    /// <summary>Any other website. The user enters everything.</summary>
    public static GitProvider Other { get; } = new("Other", MaterialIconKind.Git, null);

    /// <summary>All presets in the order of the selection.</summary>
    public static IReadOnlyList<GitProvider> All { get; } =
    [
        new("GitHub", MaterialIconKind.Github, "settings/ssh/new", new Uri("https://github.com")),
        new("GitLab", MaterialIconKind.Gitlab, "-/user_settings/ssh_keys", new Uri("https://gitlab.com")),
        new("Gitea / Forgejo", MaterialIconKind.Git, "user/settings/keys"),
        new("Bitbucket Cloud", MaterialIconKind.Bitbucket, "account/settings/ssh-keys/", new Uri("https://bitbucket.org")),
        new("Bitbucket Data Center", MaterialIconKind.Bitbucket, "plugins/servlet/ssh/account/keys", Port: 7999),
        Other
    ];

    /// <summary>The name. Screen readers read it for an entry of the selection.</summary>
    public override string ToString() => Name;

    /// <summary>Returns the preset with this name, or <see cref="Other" />.</summary>
    public static GitProvider Find(string? name) => All.FirstOrDefault(provider => provider.Name == name) ?? Other;

    /// <summary>Suggests the settings for a website of this provider.</summary>
    /// <param name="address">The web address, or the page for public keys if there is no <see cref="KeyPagePath" />.</param>
    public GitHost CreateHost(Uri address)
    {
        var host = address.Host.Trim('[', ']');
        return new GitHost(
            address == WebAddress ? Name.Split(' ')[0] : host, host,
            KeyPagePath is null ? address : new Uri($"{address.GetLeftPart(UriPartial.Path).TrimEnd('/')}/{KeyPagePath}"),
            Name, Port: Port);
    }

    /// <summary>Returns the web address that belongs to a page for public keys, the reverse of <see cref="CreateHost" />.</summary>
    public string GetWebAddress(Uri keyPage) => KeyPagePath is not null && keyPage.AbsoluteUri.EndsWith($"/{KeyPagePath}", StringComparison.Ordinal)
        ? keyPage.AbsoluteUri[..^(KeyPagePath.Length + 1)]
        : keyPage.GetLeftPart(UriPartial.Authority);
}
