using System.Security.Cryptography;
using System.Text;

namespace OpenSSH_GUI.Core.Lib.Keys;

/// <summary>Helpers for public keys in the text form of <c>known_hosts</c> and <c>authorized_keys</c>.</summary>
public static class PublicKeyText
{
    /// <summary>The algorithm that OpenSSH removed in version 10.0.</summary>
    public const string DsaAlgorithm = "ssh-dss";

    private const string CertificateSuffix = "-cert-v01";

    /// <summary>The start of the algorithm names of keys on a security key (FIDO2).</summary>
    internal const string SecurityKeyPrefix = "sk-";

    /// <summary>Whether <paramref name="value" /> is the algorithm name of a public key.</summary>
    public static bool IsAlgorithm(string value) =>
        value.StartsWith("ssh-", StringComparison.Ordinal)
        || value.StartsWith("ecdsa-sha2-", StringComparison.Ordinal)
        || value.StartsWith(SecurityKeyPrefix, StringComparison.Ordinal);

    /// <summary>Whether the content of a <c>.pub</c> file is a certificate and not a public key.</summary>
    public static bool IsCertificate(ReadOnlySpan<byte> content)
    {
        var end = content.IndexOfAny((byte)' ', (byte)'\t');
        return end > 0 && Encoding.ASCII.GetString(content[..end]) is var algorithm && IsAlgorithm(algorithm) && IsCertificateAlgorithm(algorithm);
    }

    /// <summary>Whether the algorithm name belongs to a certificate.</summary>
    public static bool IsCertificateAlgorithm(string algorithm) => algorithm.Contains(CertificateSuffix, StringComparison.Ordinal);

    /// <summary>Gets a short name for an algorithm, with a note for security keys and certificates.</summary>
    public static string GetDisplayName(string algorithm)
    {
        var name = algorithm switch
        {
            _ when algorithm.Contains("ed25519", StringComparison.Ordinal) => "ED25519",
            _ when algorithm.Contains("ecdsa", StringComparison.Ordinal) => "ECDSA",
            _ when algorithm.Contains("rsa", StringComparison.Ordinal) => "RSA",
            _ when algorithm.StartsWith(DsaAlgorithm, StringComparison.Ordinal) => "DSA",
            _ => algorithm
        };
        if (algorithm.StartsWith(SecurityKeyPrefix, StringComparison.Ordinal)) name += " (FIDO2)";
        return IsCertificateAlgorithm(algorithm) ? $"{name} (CERT)" : name;
    }

    /// <summary>Gets the SHA-256 fingerprint of a key blob without the prefix, in the format of the key list.</summary>
    public static string GetFingerprint(ReadOnlySpan<byte> blob) => Convert.ToBase64String(SHA256.HashData(blob)).TrimEnd('=');

    /// <summary>Gets the fingerprint of a Base64 encoded key blob, or the text itself if it is not valid Base64.</summary>
    public static string GetFingerprint(string base64Blob)
    {
        var buffer = new byte[base64Blob.Length];
        return Convert.TryFromBase64String(base64Blob, buffer, out var length) ? GetFingerprint(buffer.AsSpan(0, length)) : base64Blob;
    }
}
