using OpenSSH_GUI.Core.Lib.Keys;
using ReactiveUI;
using ReactiveUI.SourceGenerators;

namespace OpenSSH_GUI.Core.Lib.KnownHosts;

/// <summary>A host key in the <c>known_hosts</c> file.</summary>
public partial record KnownHostKey : ReactiveRecord
{
    /// <summary>Gets or sets a value indicating whether the key is removed when the file is saved.</summary>
    [Reactive] private bool _markedForDeletion;

    /// <param name="algorithm">The algorithm name, for example <c>ssh-ed25519</c>.</param>
    /// <param name="blob">The Base64 encoded key.</param>
    public KnownHostKey(string algorithm, string blob)
    {
        Algorithm = algorithm;
        Blob = blob;
        KeyType = PublicKeyText.GetDisplayName(algorithm);
        Fingerprint = PublicKeyText.GetFingerprint(blob);
    }

    /// <summary>The algorithm name, for example <c>ssh-ed25519</c>.</summary>
    public string Algorithm { get; }

    /// <summary>The Base64 encoded key as it stands in the file.</summary>
    public string Blob { get; }

    /// <summary>The key type for display.</summary>
    public string KeyType { get; }

    /// <summary>The SHA-256 fingerprint without the prefix.</summary>
    public string Fingerprint { get; }
}
