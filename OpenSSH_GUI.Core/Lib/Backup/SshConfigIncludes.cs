using System.Text;
using System.Text.RegularExpressions;
using OpenSSH_GUI.Core.Extensions;
using OpenSSH_GUI.SshConfig.Editing;

namespace OpenSSH_GUI.Core.Lib.Backup;

/// <summary>Finds the files that the SSH config of the user includes, like <c>ssh</c> does.</summary>
internal static class SshConfigIncludes
{
    /// <summary>Follows the <c>Include</c> lines, also in included files.</summary>
    /// <param name="configPath">The path of the SSH config. Relative patterns belong to its directory, also those in included files.</param>
    /// <returns>
    ///     Every pattern as it is written, as an absolute path, and the files that it matches. The absolute path is
    ///     <see langword="null" /> if the pattern contains tokens or variables that only <c>ssh</c> replaces.
    /// </returns>
    public static IEnumerable<(string Pattern, string? FullPattern, IReadOnlyList<string> Files)> Find(string configPath)
    {
        var directory = Path.GetDirectoryName(configPath)!;
        var visited = new HashSet<string>(Path.FileSystemComparer) { configPath };
        var pending = new Queue<string>([configPath]);
        while (pending.TryDequeue(out var path))
        {
            string text;
            try
            {
                text = File.ReadAllText(path);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // Files in the backup are read again, and an error then stops the backup.
                continue;
            }

            foreach (var pattern in SshConfigTextEditor.GetIncludePatterns(text))
            {
                if (pattern.AsSpan().ContainsAny('%', '\0') || pattern.Contains("${", StringComparison.Ordinal))
                {
                    yield return (pattern, null, []);
                    continue;
                }

                var fullPattern = pattern.StartsWith('~') ? pattern.ResolvePath() : Path.GetFullPath(pattern, directory);
                string[] files = [..Expand(fullPattern)];
                yield return (pattern, fullPattern, files);
                foreach (var file in files.Where(visited.Add)) pending.Enqueue(file);
            }
        }
    }

    /// <summary>Expands the wildcards of glob(7), also in the names of directories.</summary>
    private static IEnumerable<string> Expand(string pattern)
    {
        var root = Path.GetPathRoot(pattern)!;
        IEnumerable<string> paths = [root];
        foreach (var segment in pattern[root.Length..].Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries))
        {
            if (segment.AsSpan().IndexOfAny("*?[") < 0)
            {
                paths = paths.Select(path => Path.Combine(path, segment));
                continue;
            }

            var regex = CreateRegex(segment);
            var options = new EnumerationOptions { AttributesToSkip = FileAttributes.None };
            paths = paths.Where(Directory.Exists).SelectMany(path => Directory.EnumerateFileSystemEntries(path, "*", options))
                .Where(path => Path.GetFileName(path) is var name && (!name.StartsWith('.') || segment.StartsWith('.')) && regex.IsMatch(name));
        }

        return paths.Where(File.Exists).Order(StringComparer.Ordinal);
    }

    private static Regex CreateRegex(string glob)
    {
        var builder = new StringBuilder(@"\A");
        for (var i = 0; i < glob.Length; i++)
        {
            // A closing bracket at the first position belongs to the set.
            var isNegated = glob.AsSpan(i) is ['[', '!' or '^', ..];
            var start = isNegated ? i + 2 : i + 1;
            var end = glob[i] is '[' && start < glob.Length ? glob.IndexOf(']', start + 1) : -1;
            if (end > 0)
            {
                builder.Append(isNegated ? "[^" : "[").Append(glob[start..end].Replace(@"\", @"\\").Replace("[", @"\[").Replace("]", @"\]").Replace("^", @"\^")).Append(']');
                i = end;
            }
            else
            {
                builder.Append(glob[i] switch { '*' => ".*", '?' => ".", var c => Regex.Escape(c.ToString()) });
            }
        }

        var options = RegexOptions.CultureInvariant | RegexOptions.Singleline | RegexOptions.NonBacktracking;
        if (OperatingSystem.IsWindows()) options |= RegexOptions.IgnoreCase;
        try
        {
            return new Regex(builder.Append(@"\z").ToString(), options);
        }
        catch (RegexParseException)
        {
            // A range such as [z-a] matches nothing.
            return new Regex(@"\A\z", options);
        }
    }
}
