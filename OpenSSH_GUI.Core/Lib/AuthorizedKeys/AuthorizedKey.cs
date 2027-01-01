using OpenSSH_GUI.Core.Lib.Keys;

namespace OpenSSH_GUI.Core.Lib.AuthorizedKeys;

/// <summary>A key in the <c>authorized_keys</c> file.</summary>
public sealed class AuthorizedKey
{
    private AuthorizedKey(string line, string algorithm, string blob, string comment)
    {
        Line = line;
        Algorithm = algorithm;
        Blob = blob;
        Comment = comment;
        KeyType = PublicKeyText.GetDisplayName(algorithm);
        Fingerprint = PublicKeyText.GetFingerprint(blob);
    }

    /// <summary>The complete entry, including options such as <c>command="..."</c>.</summary>
    public string Line { get; }

    /// <summary>The algorithm name, for example <c>ssh-ed25519</c>.</summary>
    public string Algorithm { get; }

    /// <summary>The Base64 encoded key as it stands in the file.</summary>
    public string Blob { get; }

    /// <summary>The key type for display.</summary>
    public string KeyType { get; }

    /// <summary>The SHA-256 fingerprint without the prefix.</summary>
    public string Fingerprint { get; }

    /// <summary>The comment, which can be empty or contain spaces.</summary>
    public string Comment { get; }

    /// <summary>Whether the key is removed when the file is saved.</summary>
    public bool MarkedForDeletion { get; set; }

    /// <summary>Reads one line. Returns <see langword="null" /> for blank lines, comments and lines without a key.</summary>
    public static AuthorizedKey? TryParse(string line)
    {
        line = line.Trim();
        if (line.Length == 0 || line[0] == '#') return null;

        var rest = line;
        var algorithm = ReadField(ref rest);
        // The options are optional and come first. They can contain spaces in quotes.
        if (!PublicKeyText.IsAlgorithm(algorithm)) algorithm = ReadField(ref rest);
        var blob = ReadField(ref rest);
        return PublicKeyText.IsAlgorithm(algorithm) && blob.Length > 0
            ? new AuthorizedKey(line, algorithm, blob, rest)
            : null;
    }

    /// <inheritdoc />
    public override string ToString() => Line;

    private static string ReadField(ref string text)
    {
        var quoted = false;
        var end = 0;
        for (; end < text.Length && (quoted || !char.IsWhiteSpace(text[end])); end++)
            if (text[end] == '"' && (end == 0 || text[end - 1] != '\\'))
                quoted = !quoted;
        var field = text[..end];
        text = text[end..].TrimStart();
        return field;
    }
}
