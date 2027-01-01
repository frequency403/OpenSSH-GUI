using System.Text.RegularExpressions;
using OpenSSH_GUI.Core.Lib.Keys;

namespace OpenSSH_GUI.Core.Lib.AuthorizedKeys;

/// <summary>A key in the <c>authorized_keys</c> file.</summary>
public sealed partial class AuthorizedKey
{
    private AuthorizedKey(string line, string options, string algorithm, string blob, string comment)
    {
        Line = line;
        Options = options;
        Algorithm = algorithm;
        Blob = blob;
        Comment = comment;
        KeyType = PublicKeyText.GetDisplayName(algorithm);
        Fingerprint = PublicKeyText.GetFingerprint(blob);
    }

    /// <summary>The complete entry, including options such as <c>command="..."</c>.</summary>
    public string Line { get; }

    /// <summary>The options in front of the key, for example <c>from="10.0.0.0/8",no-pty</c>. Empty without options.</summary>
    public string Options { get; }

    /// <summary>Whether the entry accepts certificates that the key has signed, and not the key itself.</summary>
    public bool IsCertificateAuthority => QuotedText.Replace(Options, string.Empty).Split(',').Contains("cert-authority", StringComparer.OrdinalIgnoreCase);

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
        var options = string.Empty;
        if (!PublicKeyText.IsAlgorithm(algorithm)) (options, algorithm) = (algorithm, ReadField(ref rest));
        var blob = ReadField(ref rest);
        return PublicKeyText.IsAlgorithm(algorithm) && blob.Length > 0
            ? new AuthorizedKey(line, options, algorithm, blob, rest)
            : null;
    }

    /// <summary>Returns an entry for the same key with other options.</summary>
    internal AuthorizedKey WithOptions(string options)
    {
        var key = Options.Length == 0 ? Line : Line[Options.Length..].TrimStart();
        return new AuthorizedKey(options.Length == 0 ? key : $"{options} {key}", options, Algorithm, Blob, Comment);
    }

    /// <inheritdoc />
    public override string ToString() => Line;

    [GeneratedRegex("""
                    "(\\"|[^"])*"
                    """)]
    private static partial Regex QuotedText { get; }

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
