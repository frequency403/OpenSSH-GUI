using System.Text;
using OpenSSH_GUI.SshConfig.Exceptions;
using OpenSSH_GUI.SshConfig.Options;
using OpenSSH_GUI.SshConfig.Parsers;

namespace OpenSSH_GUI.SshConfig.Editing;

/// <summary>
///     Edits SSH configuration text without parsing it into a document first, so <c>Include</c> lines,
///     comments and formatting stay untouched.
/// </summary>
public static class SshConfigTextEditor
{
    private const char CommentMarker = '#';

    /// <summary>
    ///     Checks the syntax of <paramref name="text" />.
    /// </summary>
    /// <param name="text">The configuration text.</param>
    /// <param name="includeBasePath">The directory used to resolve relative <c>Include</c> paths.</param>
    /// <exception cref="SshConfigParseException">The text or an included file contains a syntax error.</exception>
    public static void Validate(string text, string? includeBasePath = null) => _ = SshConfigParser.Parse(
        text, new SshConfigParserOptions
        {
            IncludeBasePath = includeBasePath
        });

    /// <summary>
    ///     Returns a value indicating whether <paramref name="alias" /> is declared literally on a <c>Host</c> line.
    /// </summary>
    /// <param name="text">The configuration text.</param>
    /// <param name="alias">The host alias to look for.</param>
    public static bool ContainsHost(string text, string alias) => SplitLines(text)
        .Any(line => ReadHeader(line) is { IsHost: true } header && header.Patterns.Contains(alias, StringComparer.Ordinal));

    /// <summary>
    ///     Returns a value indicating whether the text contains the block that <see cref="AddHost" /> writes for
    ///     <paramref name="host" />.
    /// </summary>
    /// <param name="text">The configuration text.</param>
    /// <param name="host">The host to look for.</param>
    /// <exception cref="ArgumentException">A value cannot be written as a single configuration token.</exception>
    public static bool ContainsBlock(string text, SshHostEntry host) =>
        $"\n{text.ReplaceLineEndings("\n")}\n".Contains($"\n{BuildBlock(host, "\n")}", StringComparison.Ordinal);

    /// <summary>
    ///     Adds a <c>Host</c> block. OpenSSH uses the first value it finds, so the block is placed before the first
    ///     <c>Match</c> block or wildcard <c>Host</c> block, or at the end if there is none.
    /// </summary>
    /// <param name="text">The configuration text.</param>
    /// <param name="host">The host to add.</param>
    /// <returns>The configuration text including the new block.</returns>
    /// <exception cref="ArgumentException">A value cannot be written as a single configuration token.</exception>
    public static string AddHost(string text, SshHostEntry host)
    {
        var newLine = DetectNewLine(text);
        var block = BuildBlock(host, newLine);
        var lines = SplitLines(text);

        var index = Array.FindIndex(lines, line => ReadHeader(line) is { } header && (!header.IsHost || header.Patterns.Any(IsWildcard)));
        if (index < 0)
        {
            var existing = text.TrimEnd();
            return existing.Length == 0 ? block : string.Concat(existing, newLine, newLine, block);
        }

        // Comments directly above a block describe that block.
        while (index > 0 && lines[index - 1].TrimStart().StartsWith(CommentMarker)) index--;

        var before = string.Join(newLine, lines[..index]).TrimEnd();
        var after = string.Join(newLine, lines[index..]);
        return before.Length == 0
            ? string.Concat(block, newLine, after)
            : string.Concat(before, newLine, newLine, block, newLine, after);
    }

    /// <summary>
    ///     Returns the patterns of all <c>Include</c> lines, also of those in <c>Host</c> and <c>Match</c> blocks. Lines with
    ///     syntax errors do not matter.
    /// </summary>
    /// <param name="text">The configuration text.</param>
    public static IReadOnlyList<string> GetIncludePatterns(string text) =>
        [..SplitLines(text).Select(ReadTokens).Where(tokens => tokens is [var keyword, ..] && keyword.Equals("Include", StringComparison.OrdinalIgnoreCase)).SelectMany(tokens => tokens[1..])];

    /// <summary>
    ///     Returns the paths of all <c>IdentityFile</c> lines with their line numbers, starting at 1. <c>none</c> is not a path and
    ///     is left out.
    /// </summary>
    /// <param name="text">The configuration text.</param>
    public static IReadOnlyList<(int Line, string Path)> GetIdentityFiles(string text) =>
    [
        ..SplitLines(text).Select((line, index) => (Line: index + 1, Tokens: ReadTokens(line)))
            .Where(line => line.Tokens is [var keyword, var path, ..]
                           && keyword.Equals("IdentityFile", StringComparison.OrdinalIgnoreCase) && !path.Equals("none", StringComparison.OrdinalIgnoreCase))
            .Select(line => (line.Line, line.Tokens[1]))
    ];

    /// <summary>
    ///     Returns the line ending used in <paramref name="text" />, or the platform default if there is none.
    /// </summary>
    /// <param name="text">The configuration text.</param>
    public static string DetectNewLine(string text)
    {
        if (text.Contains("\r\n", StringComparison.Ordinal)) return "\r\n";
        return text.Contains('\n') ? "\n" : Environment.NewLine;
    }

    /// <summary>
    ///     Returns a value indicating whether <see cref="AddHost" /> can write <paramref name="value" /> as an alias, host name
    ///     or user name.
    /// </summary>
    /// <param name="value">The value to check.</param>
    public static bool IsToken(string value) =>
        value.Length > 0 && !value.Any(c => char.IsWhiteSpace(c) || char.IsControl(c) || c is '"' or '\'' or '\\' or '=' or CommentMarker);

    private static string[] SplitLines(string text) => text.ReplaceLineEndings("\n").Split('\n');

    private static bool IsWildcard(string pattern) => pattern.AsSpan().ContainsAny('*', '?');

    private static string BuildBlock(SshHostEntry host, string newLine)
    {
        var builder = new StringBuilder();
        builder.Append("Host ").Append(RequireToken(host.Alias, nameof(host.Alias))).Append(newLine);
        Append("HostName", host.HostName is { Length: > 0 } hostName ? RequireToken(hostName, nameof(host.HostName)) : null);
        Append("User", host.User is { Length: > 0 } user ? RequireToken(user, nameof(host.User)) : null);
        Append("Port", host.Port?.ToString());
        Append("IdentityFile", host.IdentityFile is { Length: > 0 } identityFile ? Quote(identityFile) : null);
        Append("IdentitiesOnly", host.IdentitiesOnly ? "yes" : null);
        return builder.ToString();

        void Append(string key, string? value)
        {
            if (value is not null) builder.Append("    ").Append(key).Append(' ').Append(value).Append(newLine);
        }
    }

    private static string RequireToken(string value, string name) => IsToken(value)
        ? value
        : throw new ArgumentException($"'{value}' is not a valid value.", name);

    private static string Quote(string path)
    {
        if (path.Any(c => char.IsControl(c) || c == '"'))
            throw new ArgumentException($"'{path}' is not a valid path.", nameof(path));
        return path.Any(c => char.IsWhiteSpace(c) || c == CommentMarker) ? $"\"{path}\"" : path;
    }

    /// <returns>The keyword and its values without quotes and comments.</returns>
    private static List<string> ReadTokens(string line)
    {
        var content = line.Trim();
        var end = content.AsSpan().IndexOfAny(" \t=");
        if (end <= 0 || content[0] == CommentMarker) return [];
        List<string> tokens = [content[..end]];
        var rest = content[end..].TrimStart();
        if (rest.StartsWith('=')) rest = rest[1..].TrimStart();
        while (rest is [not CommentMarker, ..])
        {
            var isQuoted = rest[0] is '"' or '\'';
            if (isQuoted) end = rest.IndexOf(rest[0], 1);
            else end = rest.AsSpan().IndexOfAny(' ', '\t');
            if (end < 0) end = rest.Length;
            tokens.Add(rest[(isQuoted ? 1 : 0)..end]);
            rest = rest[Math.Min(end + 1, rest.Length)..].TrimStart();
        }

        return tokens;
    }

    private static BlockHeader? ReadHeader(string line)
    {
        var tokens = line.Split([' ', '\t', '='], StringSplitOptions.RemoveEmptyEntries);
        if (tokens.Length == 0) return null;
        var isHost = tokens[0].Equals("Host", StringComparison.OrdinalIgnoreCase);
        if (!isHost && !tokens[0].Equals("Match", StringComparison.OrdinalIgnoreCase)) return null;
        return new BlockHeader(
            isHost, tokens.Skip(1).TakeWhile(token => !token.StartsWith(CommentMarker)).Select(token => token.Trim('"')).ToArray());
    }

    private sealed record BlockHeader(bool IsHost, string[] Patterns);
}
