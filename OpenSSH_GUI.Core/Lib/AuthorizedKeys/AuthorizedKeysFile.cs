using System.Collections.ObjectModel;
using OpenSSH_GUI.Core.Extensions;

namespace OpenSSH_GUI.Core.Lib.AuthorizedKeys;

/// <summary>
///     The keys of an <c>authorized_keys</c> file. Comments and lines that cannot be read are not listed, and they are kept
///     when the file is changed.
/// </summary>
public sealed class AuthorizedKeysFile
{
    private readonly List<AuthorizedKey> _added = [];

    private AuthorizedKeysFile(IEnumerable<AuthorizedKey> keys) => AuthorizedKeys = new ObservableCollection<AuthorizedKey>(keys);

    /// <summary>The listed keys in the order of the file, followed by the added ones.</summary>
    public ObservableCollection<AuthorizedKey> AuthorizedKeys { get; }

    /// <summary>Whether a key was added or marked for deletion.</summary>
    public bool ChangesMade => AuthorizedKeys.Any(key => key.MarkedForDeletion != _added.Contains(key));

    /// <summary>Reads the content of an <c>authorized_keys</c> file.</summary>
    public static AuthorizedKeysFile Parse(string content) => new(content.SplitLines().Select(AuthorizedKey.TryParse).OfType<AuthorizedKey>());

    /// <summary>Whether the file does not contain the key yet.</summary>
    public bool CanAdd(AuthorizedKey key) => AuthorizedKeys.All(existing => existing.Blob != key.Blob);

    /// <summary>Adds a key.</summary>
    /// <returns><see langword="false" /> if the file already contains the key.</returns>
    public bool Add(AuthorizedKey key)
    {
        if (!CanAdd(key)) return false;
        _added.Add(key);
        AuthorizedKeys.Add(key);
        return true;
    }

    /// <summary>
    ///     Applies the changes to <paramref name="content" />, which is the current content of the file. All other lines stay
    ///     unchanged, including those that were added since this instance was read.
    /// </summary>
    public string ApplyTo(string content)
    {
        var removed = AuthorizedKeys.Where(key => key.MarkedForDeletion).Select(key => key.Line).ToHashSet(StringComparer.Ordinal);
        var lines = content.SplitLines().Where(line => !removed.Contains(line.Trim())).ToList();
        var newLine = content.Contains("\r\n") ? "\r\n" : "\n";
        var existing = lines.Select(AuthorizedKey.TryParse).OfType<AuthorizedKey>().Select(key => key.Blob).ToHashSet();
        foreach (var key in _added.Where(key => !key.MarkedForDeletion && !existing.Contains(key.Blob)))
        {
            if (lines.Count > 0 && !lines[^1].EndsWith('\n')) lines[^1] += newLine;
            lines.Add(key.Line + newLine);
        }

        return string.Concat(lines);
    }
}
