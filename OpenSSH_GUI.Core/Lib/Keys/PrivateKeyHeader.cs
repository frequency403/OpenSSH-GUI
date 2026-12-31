using System.Text;
using SshNet.Keygen;

namespace OpenSSH_GUI.Core.Lib.Keys;

/// <summary>Recognizes a private key by the start of its content, because the file name says nothing reliable.</summary>
public static class PrivateKeyHeader
{
    private const string PuttyStart = "PuTTY-User-Key-File-";

    /// <summary>Reads the first bytes of the file.</summary>
    /// <returns>The format, or <see langword="null" /> if the file is not a private key. PEM files count as OpenSSH.</returns>
    /// <exception cref="IOException">The file cannot be read.</exception>
    /// <exception cref="UnauthorizedAccessException">The file cannot be read.</exception>
    public static SshKeyFormat? Read(string path)
    {
        using var stream = File.OpenRead(path);
        return Read(stream);
    }

    /// <summary>Reads the first bytes of the stream.</summary>
    /// <returns>The format, or <see langword="null" /> if the content is not a private key. PEM files count as OpenSSH.</returns>
    public static SshKeyFormat? Read(Stream stream)
    {
        Span<byte> buffer = stackalloc byte[64];
        var start = Encoding.ASCII.GetString(buffer[..stream.ReadAtLeast(buffer, buffer.Length, false)]).TrimStart();
        if (start.StartsWith(PuttyStart, StringComparison.Ordinal))
            return start.AsSpan(PuttyStart.Length).StartsWith("3") ? SshKeyFormat.PuTTYv3 : SshKeyFormat.PuTTYv2;
        return start.StartsWith("-----BEGIN ", StringComparison.Ordinal) && start.Contains("PRIVATE KEY-----", StringComparison.Ordinal)
            ? SshKeyFormat.OpenSSH
            : null;
    }
}
