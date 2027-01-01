using System.Collections.ObjectModel;
using OpenSSH_GUI.Core.Services;
using ReactiveUI;
using ReactiveUI.SourceGenerators;

namespace OpenSSH_GUI.Core.Lib.KnownHosts;

/// <summary>A host in the <c>known_hosts</c> file with all its keys.</summary>
public partial record KnownHost : ReactiveRecord
{
    /// <summary>Whether the keys of the host are shown.</summary>
    [Reactive] private bool _isExpanded;

    /// <summary>Whether <see cref="KeysDeletionSwitch" /> marked all keys.</summary>
    [Reactive] private bool _switchToggled;

    /// <param name="host">The host as it stands in the file: a name, <c>[name]:port</c>, a pattern or a hash.</param>
    /// <param name="keys">The keys of the host.</param>
    public KnownHost(string host, IEnumerable<KnownHostKey> keys)
    {
        Host = host;
        Keys = new ObservableCollection<KnownHostKey>(keys);
    }

    /// <summary>The host as it stands in the file.</summary>
    public string Host { get; }

    /// <summary>The keys of the host.</summary>
    public ObservableCollection<KnownHostKey> Keys { get; }

    /// <summary>Whether at least one key is marked for deletion.</summary>
    public bool ChangesMade => Keys.Any(key => key.MarkedForDeletion);

    /// <summary>The host. Screen readers read it for an entry of the list.</summary>
    public override string ToString() => Host;

    /// <summary>
    ///     Whether the host or one of its keys contains the text. A hashed host can only be found by its complete name, because the
    ///     file does not contain the name.
    /// </summary>
    public bool Matches(string text) =>
        Host.Contains(text, StringComparison.OrdinalIgnoreCase)
        || Keys.Any(key => $"{key.KeyType} {key.Fingerprint}".Contains(text, StringComparison.OrdinalIgnoreCase))
        || Host.Split(',').Any(host => KnownHostKeyStore.HashedHostMatches(text, host));

    /// <summary>Marks all keys for deletion, or removes the marks again.</summary>
    public void KeysDeletionSwitch()
    {
        SwitchToggled = !SwitchToggled;
        foreach (var key in Keys) key.MarkedForDeletion = SwitchToggled;
    }
}
