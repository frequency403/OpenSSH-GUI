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
        ///     Resolves a absolute path from a relative path which can contain <c>~</c> or <c>~user</c> or <c>%AppData%</c> or
        ///     <c>%UserProfile%</c> etc.
        /// </summary>
        public string ResolvePath()
        {
            var path = input;
            path = Environment.ExpandEnvironmentVariables(path);
            if (!path.StartsWith('~')) return Path.GetFullPath(path);
            var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            path = path.Length == 1 ? home : Path.Combine(home, path[2..]);
            return Path.GetFullPath(path);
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
