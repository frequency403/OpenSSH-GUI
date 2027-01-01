using Material.Icons;
using OpenSSH_GUI.Core.Lib.Git;
using OpenSSH_GUI.Core.Lib.ServerKeys;
using OpenSSH_GUI.Extensions;
using OpenSSH_GUI.Resources;
using ReactiveUI;
using ReactiveUI.SourceGenerators;

namespace OpenSSH_GUI.ViewModels;

/// <summary>How far the replacement of a key is on a server.</summary>
public enum KeyRotationState
{
    /// <summary>Nothing was tried since the window was opened or the new key was chosen.</summary>
    Pending,
    Running,

    /// <summary>The login with the new key works, the server still has the old one.</summary>
    Verified,

    /// <summary>The server does not have the old key any more.</summary>
    Replaced,

    /// <summary>The last step failed.</summary>
    Failed
}

/// <summary>A server or Git host that has the key which is being replaced.</summary>
public sealed partial class KeyRotationServer : ReactiveObject
{
    /// <summary>Whether the next step includes this server.</summary>
    [Reactive] private bool _isSelected = true;

    [Reactive(SetModifier = AccessModifier.Private)]
    private KeyRotationState _state;

    /// <summary>Explains the state.</summary>
    [Reactive(SetModifier = AccessModifier.Private)]
    private string _text;

    /// <param name="record">What the application knows about the account.</param>
    /// <param name="alias">The name of the server in the SSH config, if it has one.</param>
    /// <param name="gitHost">The entry of the settings, if the server is a Git host that is still listed there.</param>
    public KeyRotationServer(ServerKeyRecord record, string? alias, GitHost? gitHost)
    {
        Record = record;
        GitHost = gitHost;
        Title = gitHost?.Name ?? alias ?? record.Host;
        _text = SeenText;
    }

    public ServerKeyRecord Record { get; }
    public GitHost? GitHost { get; }
    public string Title { get; }
    public string Address => Record.Name;
    public MaterialIconKind Icon => GitHost?.Icon ?? (Record.IsGitHost ? MaterialIconKind.Git : MaterialIconKind.ServerOutline);

    private string SeenText => string.Format(StringsAndTexts.KeyRotationWindowSeen, Record.SeenAt.DescribeAge());

    /// <param name="hasNewKey">Whether the server had the new key at the last connection.</param>
    public void Reset(bool hasNewKey) => Set(KeyRotationState.Pending, hasNewKey ? StringsAndTexts.KeyRotationWindowNotTested : SeenText);

    public void Set(KeyRotationState state, string text)
    {
        Text = text;
        State = state;
    }

    /// <summary>The name for screen readers.</summary>
    public override string ToString() => $"{Title}, {Address}, {Text}";
}
