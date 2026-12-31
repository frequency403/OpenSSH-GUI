using System.IO.Enumeration;

namespace OpenSSH_GUI.SshConfig.Editing;

/// <summary>
///     Reads and changes single settings in the text of <c>sshd_config(5)</c> files. Every other line stays untouched, so the
///     application does not have to know the keywords of all OpenSSH versions. Only the lines before the first <c>Match</c>
///     block are considered, because the others do not apply to every connection.
/// </summary>
/// <remarks>The first file of a list is the main file. The others are the files that it can include.</remarks>
public static class SshdConfigTextEditor
{
    private const char CommentMarker = '#';
    private const string Include = "Include";
    private const string Match = "Match";
    private const string Port = "Port";

    /// <summary>Keywords whose lines are added up. For all others <c>sshd</c> uses the first line.</summary>
    private static readonly string[] ListKeywords = [Port, "AllowUsers", "AllowGroups", "DenyUsers", "DenyGroups"];

    /// <summary>Old names that <c>sshd</c> still accepts.</summary>
    private static readonly (string Old, string Current)[] Aliases = [("ChallengeResponseAuthentication", "KbdInteractiveAuthentication")];

    /// <summary>Returns the value that applies to every connection and the file that contains it.</summary>
    /// <param name="files">The configuration files.</param>
    /// <param name="keyword">The keyword to look for.</param>
    /// <returns><see langword="null" /> if no file sets the keyword. The values of a list are separated by spaces.</returns>
    public static SshdConfigFile? Find(IReadOnlyList<SshdConfigFile> files, string keyword)
    {
        var lines = FindLines(files, keyword);
        if (lines.Count == 0) return null;
        var values = IsList(keyword) ? lines.Select(line => line.Value) : [lines[0].Value];
        return new SshdConfigFile(files[lines[0].File].Path, string.Join(' ', values));
    }

    /// <summary>Changes a value where <c>sshd</c> reads it, or adds a line to the main file.</summary>
    /// <param name="files">The configuration files.</param>
    /// <param name="keyword">The keyword to change.</param>
    /// <param name="value">The new value, or an empty text to use the default of <c>sshd</c>.</param>
    /// <returns>The files with the change.</returns>
    /// <exception cref="ArgumentException">The value would be more than one line or a comment.</exception>
    public static IReadOnlyList<SshdConfigFile> Set(IReadOnlyList<SshdConfigFile> files, string keyword, string value)
    {
        value = value.Trim();
        if (value.Any(char.IsControl) || value.Contains(CommentMarker))
            throw new ArgumentException($"'{value}' is not a valid value.", nameof(value));

        var texts = files.Select(file => SplitLines(file.Text)).ToArray();
        var lines = FindLines(files, keyword);
        string[] values = value.Length == 0 ? []
            : keyword.Equals(Port, StringComparison.OrdinalIgnoreCase) ? value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
            : [value];

        // From the end, so that the positions of the lines before stay valid.
        foreach (var line in lines.Skip(values.Length > 0 && !IsList(keyword) ? lines.Count : 1).Reverse()) texts[line.File].RemoveAt(line.Index);
        if (lines.Count > 0)
        {
            var first = lines[0];
            var original = texts[first.File][first.Index];
            var ending = original[original.AsSpan().TrimEnd("\r\n").Length..];
            var separator = ending.Length > 0 ? ending : DetectNewLine(files[first.File].Text);
            texts[first.File].RemoveAt(first.Index);
            if (values.Length > 0)
                texts[first.File].Insert(
                    first.Index, string.Join(separator, values.Select(item => $"{first.Prefix}{item}")) + first.Suffix + ending);
        }
        else if (values.Length > 0)
        {
            Insert(texts[0], keyword, values, DetectNewLine(files[0].Text));
        }

        return [..files.Select((file, index) => file with { Text = string.Concat(texts[index]) })];
    }

    /// <summary>Returns the patterns of the <c>Include</c> lines that apply to every connection.</summary>
    /// <param name="text">The content of the main file.</param>
    public static IReadOnlyList<string> GetIncludePatterns(string text) =>
    [
        ..SplitLines(text).Select(ReadLine).OfType<SettingLine>().TakeWhile(line => !IsKeyword(line.Keyword, Match))
            .Where(line => IsKeyword(line.Keyword, Include))
            .SelectMany(line => line.Value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)).Select(pattern => pattern.Trim('"'))
    ];

    private static bool IsList(string keyword) => ListKeywords.Contains(keyword, StringComparer.OrdinalIgnoreCase);

    /// <summary>Below the commented default if there is one, otherwise at the end of the part before the first <c>Match</c> block.</summary>
    private static void Insert(List<string> lines, string keyword, string[] values, string newLine)
    {
        var end = lines.FindIndex(line => ReadLine(line) is { } setting && IsKeyword(setting.Keyword, Match));
        var hasMatch = end >= 0;
        if (!hasMatch) end = lines.Count;
        var index = lines.FindIndex(
            0, end, line => line.TrimStart() is ['#', .. var rest] && ReadLine(rest) is { } setting && IsKeyword(setting.Keyword, keyword)) + 1;
        if (index == 0)
        {
            index = end;
            // Comments directly above a block describe that block.
            while (hasMatch && index > 0 && lines[index - 1].TrimStart().StartsWith(CommentMarker)) index--;
            while (index > 0 && string.IsNullOrWhiteSpace(lines[index - 1])) index--;
        }

        if (index > 0 && !lines[index - 1].EndsWith('\n')) lines[index - 1] += newLine;
        lines.Insert(index, string.Concat(values.Select(value => $"{keyword} {value}{newLine}")));
    }

    /// <summary>Finds the lines in the order in which <c>sshd</c> reads them, including the files of <c>Include</c> lines.</summary>
    private static List<SettingLine> FindLines(IReadOnlyList<SshdConfigFile> files, string keyword)
    {
        List<SettingLine> result = [];
        var visited = new HashSet<int>();
        Read(0);
        return result;

        void Read(int file)
        {
            // An included file cannot include itself again. sshd reports that as an error.
            if (files.Count == 0 || !visited.Add(file)) return;
            var lines = SplitLines(files[file].Text);
            for (var i = 0; i < lines.Count; i++)
            {
                if (ReadLine(lines[i]) is not { } line) continue;
                if (IsKeyword(line.Keyword, Match)) return;
                if (IsKeyword(line.Keyword, Include))
                    foreach (var included in GetIncludedFiles(files, line.Value)) Read(included);
                else if (IsKeyword(line.Keyword, keyword))
                    result.Add(line with { File = file, Index = i });
            }
        }
    }

    private static IEnumerable<int> GetIncludedFiles(IReadOnlyList<SshdConfigFile> files, string patterns)
    {
        var directory = GetDirectory(Normalize(files[0].Path));
        foreach (var token in patterns.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
        {
            var pattern = Normalize(token.Trim('"'));
            if (!pattern.StartsWith('/') && pattern is not [_, ':', ..]) pattern = $"{directory}/{pattern}";
            var matches = Enumerable.Range(1, files.Count - 1)
                .Where(index =>
                {
                    var path = Normalize(files[index].Path);
                    return GetDirectory(path).Equals(GetDirectory(pattern), StringComparison.OrdinalIgnoreCase) &&
                           FileSystemName.MatchesSimpleExpression(GetName(pattern), GetName(path), false);
                })
                .OrderBy(index => files[index].Path, StringComparer.Ordinal);
            foreach (var index in matches) yield return index;
        }
    }

    private static string Normalize(string path) => path.Replace('\\', '/');
    private static string GetDirectory(string path) => path[..Math.Max(path.LastIndexOf('/'), 0)];
    private static string GetName(string path) => path[(path.LastIndexOf('/') + 1)..];

    private static bool IsKeyword(string found, string keyword) =>
        found.Equals(keyword, StringComparison.OrdinalIgnoreCase) ||
        Aliases.Any(alias => found.Equals(alias.Old, StringComparison.OrdinalIgnoreCase) && keyword.Equals(alias.Current, StringComparison.OrdinalIgnoreCase));

    private static SettingLine? ReadLine(string line)
    {
        var content = line.TrimEnd();
        var start = content.Length - content.TrimStart().Length;
        if (start == content.Length || content[start] == CommentMarker) return null;
        var end = content.AsSpan(start).IndexOfAny(" \t=");
        if (end < 0) return new SettingLine(0, 0, content[start..], string.Empty, $"{content} ", string.Empty);
        end += start;
        var valueStart = end;
        while (valueStart < content.Length && content[valueStart] is ' ' or '\t' or '=') valueStart++;
        var valueEnd = FindEndOfValue(content, valueStart);
        return new SettingLine(0, 0, content[start..end], content[valueStart..valueEnd], content[..valueStart], content[valueEnd..]);
    }

    /// <summary>A comment at the end of the line does not belong to the value.</summary>
    private static int FindEndOfValue(string line, int start)
    {
        var quoted = false;
        for (var i = start; i < line.Length; i++)
        {
            if (line[i] == '"') quoted = !quoted;
            if (quoted || line[i] != CommentMarker || i > start && !char.IsWhiteSpace(line[i - 1])) continue;
            while (i > start && char.IsWhiteSpace(line[i - 1])) i--;
            return i;
        }

        return line.Length;
    }

    private static string DetectNewLine(string text) => text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";

    /// <summary>Splits the text into lines that keep their line ending.</summary>
    private static List<string> SplitLines(string text)
    {
        List<string> lines = [];
        for (var start = 0; start < text.Length;)
        {
            var end = text.IndexOf('\n', start);
            end = end < 0 ? text.Length : end + 1;
            lines.Add(text[start..end]);
            start = end;
        }

        return lines;
    }

    /// <summary>A line with a keyword. <c>Prefix</c>, <c>Value</c> and <c>Suffix</c> are the whole line without its ending.</summary>
    private sealed record SettingLine(int File, int Index, string Keyword, string Value, string Prefix, string Suffix);
}
