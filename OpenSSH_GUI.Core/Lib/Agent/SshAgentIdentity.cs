using System.Buffers.Binary;
using System.Text;
using OpenSSH_GUI.Core.Lib.Keys;
using Renci.SshNet.Security;
using SshNet.Agent;

namespace OpenSSH_GUI.Core.Lib.Agent;

/// <summary>A key held by the SSH agent.</summary>
public sealed record SshAgentIdentity
{
    private const string CertificateSuffix = "-cert-v01";

    /// <summary>The algorithm name of the key, for example <c>ssh-ed25519</c>.</summary>
    public required string Algorithm { get; init; }

    /// <summary>The comment the agent lists the key under.</summary>
    public required string Comment { get; init; }

    /// <summary>The SHA-256 fingerprint without the prefix, in the format of the key list.</summary>
    public required string Fingerprint { get; init; }

    /// <summary>The Base64 encoded public key, as in <c>authorized_keys</c>.</summary>
    public string Blob { get; init; } = string.Empty;

    /// <summary>The key type, with a note for security keys and certificates.</summary>
    public string DisplayType => PublicKeyText.GetDisplayName(Algorithm);

    /// <summary>Whether the private key is on a security key (FIDO2), which has to be touched.</summary>
    public bool IsSecurityKey => Algorithm.StartsWith(PublicKeyText.SecurityKeyPrefix, StringComparison.Ordinal);

    /// <summary>The key as the agent library knows it, needed to log in with the key and to remove it again.</summary>
    internal SshAgentPrivateKey? Source { get; init; }

    internal static SshAgentIdentity Create(SshAgentPrivateKey source)
    {
        var blob = source.HostKeyAlgorithms.First().Data;
        var nameLength = BinaryPrimitives.ReadInt32BigEndian(blob);
        var algorithm = Encoding.ASCII.GetString(blob, sizeof(int), nameLength);
        // Like ssh-add, a certificate is shown with the fingerprint of the key it certifies.
        var isCertificate = algorithm.Contains(CertificateSuffix, StringComparison.Ordinal);
        var keyBlob = isCertificate && source.Key is { } key ? new KeyHostAlgorithm(key.ToString(), key).Data : blob;
        return new SshAgentIdentity
        {
            Algorithm = algorithm,
            Comment = source.Comment,
            Fingerprint = PublicKeyText.GetFingerprint(keyBlob),
            Blob = Convert.ToBase64String(keyBlob),
            Source = source
        };
    }
}
