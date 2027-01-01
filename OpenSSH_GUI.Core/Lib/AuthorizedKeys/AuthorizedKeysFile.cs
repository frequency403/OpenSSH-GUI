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
        AddEntries([key]);
        return true;
    }

    /// <summary>
    ///     Adds a key next to the one that it replaces, with the same options. Otherwise the new key would lose restrictions such
    ///     as <c>from="..."</c>. An entry that already exists stays as it is.
    /// </summary>
    /// <returns><see langword="false" /> if the file does not contain the old key. Nothing is added then.</returns>
    public bool AddReplacement(AuthorizedKey oldKey, AuthorizedKey newKey)
    {
        var options = FindLoginEntries(oldKey).Select(entry => entry.Options).Distinct().ToArray();
        if (options.Length == 0) return false;
        if (CanAdd(newKey)) AddEntries(options.Select(newKey.WithOptions));
        return true;
    }

    /// <summary>
    ///     Marks all entries for deletion that allow a login with the key. An entry for a certificate authority stays, because the
    ///     certificates of other users depend on it.
    /// </summary>
    /// <returns>The marked entries.</returns>
    public IReadOnlyList<AuthorizedKey> MarkForDeletion(AuthorizedKey key)
    {
        var entries = FindLoginEntries(key);
        foreach (var entry in entries) entry.MarkedForDeletion = true;
        return entries;
    }

    /// <summary>Adds entries again that were removed from the file.</summary>
    public void Restore(IEnumerable<AuthorizedKey> entries) => AddEntries(entries.Select(entry => entry.WithOptions(entry.Options)));

    private AuthorizedKey[] FindLoginEntries(AuthorizedKey key) => [..AuthorizedKeys.Where(entry => entry.Blob == key.Blob && !entry.IsCertificateAuthority)];

    private void AddEntries(IEnumerable<AuthorizedKey> entries)
    {
        foreach (var entry in entries)
        {
            _added.Add(entry);
            AuthorizedKeys.Add(entry);
        }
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
