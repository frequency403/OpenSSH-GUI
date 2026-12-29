using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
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

    /// <summary>The key type, with a note for security keys and certificates.</summary>
    public string DisplayType
    {
        get
        {
            var type = Algorithm switch
            {
                _ when Algorithm.Contains("ed25519", StringComparison.Ordinal) => "ED25519",
                _ when Algorithm.Contains("ecdsa", StringComparison.Ordinal) => "ECDSA",
                _ when Algorithm.Contains("rsa", StringComparison.Ordinal) => "RSA",
                _ => Algorithm
            };
            if (Algorithm.StartsWith("sk-", StringComparison.Ordinal)) type += " (FIDO2)";
            return Algorithm.Contains(CertificateSuffix, StringComparison.Ordinal) ? $"{type} (CERT)" : type;
        }
    }

    /// <summary>The key as the agent library knows it, needed to remove the key again.</summary>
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
            Fingerprint = Convert.ToBase64String(SHA256.HashData(keyBlob)).TrimEnd('='),
            Source = source
        };
    }
}
