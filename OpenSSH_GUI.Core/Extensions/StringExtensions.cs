using OpenSSH_GUI.Core.Lib.Misc;

namespace OpenSSH_GUI.Core.Extensions;

/// <summary>
///     Provides extension methods for string manipulation.
/// </summary>
public static class StringExtensions
{
    /// <param name="input">The text.</param>
    extension(string input)
    {
        /// <summary>
        ///     Resolves an absolute path from a path which can contain <c>~</c>, <c>~user</c> or variables like
        ///     <c>%AppData%</c>. The name of an unknown user stays in the path, as in a shell.
        /// </summary>
        public string ResolvePath()
        {
            var path = Environment.ExpandEnvironmentVariables(input);
            if (!path.StartsWith('~')) return Path.GetFullPath(path);
            var separator = path.AsSpan().IndexOfAny(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            var userName = separator < 0 ? path[1..] : path[1..separator];
            var home = userName.Length == 0
                ? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)
                : UserHomeDirectory.Find(userName);
            if (home is null) return Path.GetFullPath(path);
            return Path.GetFullPath(separator < 0 ? home : Path.Join(home, path[separator..]));
        }

        /// <summary>
        ///     Splits the text into lines that keep their line ending, so joining them gives the same text again.
        /// </summary>
        public IEnumerable<string> SplitLines()
        {
            for (var start = 0; start < input.Length;)
            {
                var newLine = input.IndexOf('\n', start);
                var end = newLine < 0 ? input.Length : newLine + 1;
                yield return input[start..end];
                start = end;
            }
        }
    }
}
