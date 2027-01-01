using System.Diagnostics.CodeAnalysis;
using System.Text.Json.Serialization;
using Material.Icons;
using OpenSSH_GUI.Core.Lib.Keys;
using OpenSSH_GUI.Core.Lib.ServerKeys;
using OpenSSH_GUI.SshConfig.Editing;

namespace OpenSSH_GUI.Core.Lib.Git;

/// <summary>A website that hosts Git repositories and recognizes its users by their SSH key.</summary>
/// <param name="Name">The name shown to the user.</param>
/// <param name="HostName">The SSH server.</param>
/// <param name="KeyPage">The page where a signed-in user adds a public key.</param>
/// <param name="Provider">The name of the <see cref="GitProvider" />.</param>
/// <param name="User">The user name of the SSH login, which is the same for all accounts.</param>
/// <param name="Port">The port of the SSH server.</param>
public sealed record GitHost(string Name, string HostName, Uri KeyPage, string Provider = "", string User = "git", int Port = GitHost.DefaultPort)
{
    public const int DefaultPort = 22;

    /// <summary>The SSH server with its port, in a form that is also clear for an IPv6 address.</summary>
    [JsonIgnore]
    public string Address => $"[{HostName}]:{Port}";

    /// <summary>The login as in the address of a repository, with the port if it is not the default one.</summary>
    [JsonIgnore]
    public string Login => Port == DefaultPort ? $"{User}@{HostName}" : $"{User}@{HostName}:{Port}";

    [JsonIgnore]
    public MaterialIconKind Icon => GitProvider.Find(Provider).Icon;

    /// <summary>Whether all values can be used. The user can edit the settings file by hand.</summary>
    [JsonIgnore]
    public bool IsValid => !string.IsNullOrWhiteSpace(Name) && IsValidHostName(HostName) && IsValidUser(User)
                           && Port is > 0 and <= ushort.MaxValue && KeyPage is not null && IsWebAddress(KeyPage);

    /// <summary>Whether the record describes the keys at this host.</summary>
    public bool IsAccount(ServerKeyRecord record) => HostName.Equals(record.Host, StringComparison.OrdinalIgnoreCase) && (Port, User) == (record.Port, record.User);

    public static bool IsValidHostName(string? hostName) =>
        Uri.CheckHostName(hostName) is not UriHostNameType.Unknown && SshConfigTextEditor.IsToken(hostName!);

    public static bool IsValidUser(string? user) => user is not null && SshConfigTextEditor.IsToken(user);

    /// <summary>Reads a web address. Without a scheme it is <c>https</c>, and other schemes than <c>http</c> are rejected.</summary>
    public static bool TryParseWebAddress(string? text, [NotNullWhen(true)] out Uri? address)
    {
        text = text?.Trim() ?? string.Empty;
        return Uri.TryCreate(text.Contains("://", StringComparison.Ordinal) ? text : $"https://{text}", UriKind.Absolute, out address)
               && IsWebAddress(address);
    }

    private static bool IsWebAddress(Uri address) =>
        address.IsAbsoluteUri && (address.Scheme == Uri.UriSchemeHttps || address.Scheme == Uri.UriSchemeHttp) && address.Host.Length > 0;
}

/// <summary>A key that is set up for a Git host.</summary>
public sealed record GitHostKey(GitHost Host, SshKeyFile Key);
