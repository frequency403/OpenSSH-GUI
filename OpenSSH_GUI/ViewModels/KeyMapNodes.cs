using Material.Icons;
using OpenSSH_GUI.Core.Lib.Git;
using OpenSSH_GUI.Core.Lib.Keys;
using OpenSSH_GUI.Core.Lib.ServerKeys;
using OpenSSH_GUI.Extensions;
using OpenSSH_GUI.Resources;
using ReactiveUI;
using ReactiveUI.SourceGenerators;

namespace OpenSSH_GUI.ViewModels;

/// <summary>A card on the map of keys and servers.</summary>
public abstract partial class KeyMapNode : ReactiveObject
{
    /// <summary>Whether another card is highlighted that has no connection to this one.</summary>
    [Reactive] private bool _isDimmed;
}

/// <summary>A key of this computer.</summary>
/// <param name="key">The key.</param>
/// <param name="servers">The servers that had the key.</param>
/// <param name="brush">The name of the brush for the key and its lines, or <see langword="null" /> without a server.</param>
public sealed class KeyMapKey(SshKeyFile key, IReadOnlyList<KeyMapServer> servers, string? brush) : KeyMapNode
{
    public string Name { get; } = key.FileName ?? string.Empty;
    public string Comment { get; } = key.Comment;
    public string KeyType { get; } = key.KeyType.ToString();
    public IReadOnlyList<KeyMapServer> Servers { get; } = servers;
    public string? Brush { get; } = brush;
    public bool IsUnseen => Servers.Count == 0;

    /// <summary>Whether it is long ago that the server had the key.</summary>
    public bool IsOutdatedOn(KeyMapServer server) => server.Record.GetSeenAt(key.Fingerprint)?.IsOutdated is true;

    /// <summary>The name for screen readers.</summary>
    public override string ToString() =>
        $"{Name}, {(IsUnseen ? StringsAndTexts.KeyMapWindowUnseen : string.Join(", ", Servers.Select(server => server.Title)))}";
}

/// <summary>An account on a server, or a Git host.</summary>
/// <param name="record">What the application knows about the account.</param>
/// <param name="alias">The name of the server in the SSH config, if it has one.</param>
/// <param name="gitHost">The entry of the settings, if the server is a Git host that is still listed there.</param>
/// <param name="otherKeys">The keys on the server that are not on this computer.</param>
public sealed class KeyMapServer(ServerKeyRecord record, string? alias, GitHost? gitHost, IReadOnlyList<ServerKey> otherKeys) : KeyMapNode
{
    public ServerKeyRecord Record { get; } = record;
    public string Title { get; } = gitHost?.Name ?? alias ?? record.Host;
    public MaterialIconKind Icon { get; } = gitHost?.Icon ?? (record.IsGitHost ? MaterialIconKind.Git : MaterialIconKind.ServerOutline);
    public string Address => Record.Name;
    public string SeenText { get; } = string.Format(StringsAndTexts.KeyMapWindowSeen, record.SeenAt.DescribeAge());
    public string SeenAt { get; } = record.SeenAt.LocalDateTime.ToString("g");
    public bool IsOutdated { get; } = record.SeenAt.IsOutdated;

    /// <summary>How many <see cref="OtherKeys" /> there are, or <see langword="null" /> without one.</summary>
    public string? OtherKeysCount { get; } = otherKeys.Count > 0 ? $"+{otherKeys.Count}" : null;

    public string OtherKeys { get; } = string.Join(
        Environment.NewLine,
        otherKeys.Select(key => $"{key.KeyType}  {(string.IsNullOrEmpty(key.Comment) ? key.Fingerprint : key.Comment)}")
            .Prepend(StringsAndTexts.KeyMapWindowOtherKeys));

    /// <summary>The name for screen readers.</summary>
    public override string ToString() => $"{Title}, {Address}, {SeenText}";
}
