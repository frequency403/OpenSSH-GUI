using System.Security.Cryptography;
using System.Text;
using OpenSSH_GUI.Core.Lib.Misc;
using OpenSSH_GUI.SshConfig.Editing;

namespace OpenSSH_GUI.Core.Lib.Sshd;

/// <summary>The server configuration of one computer while it is edited. Disposing it clears the password for <c>sudo</c>.</summary>
public sealed class SshdConfigSession : IDisposable
{
    private readonly Dictionary<string, Encoding> _encodings;

    internal SshdConfigSession(ServerConnection? server, IReadOnlyList<(string Path, TextContent Content)> files, SshdSettings effective)
    {
        Server = server;
        Files = [..files.Select(file => new SshdConfigFile(file.Path, file.Content.Text))];
        _encodings = files.ToDictionary(file => file.Path, file => file.Content.Encoding);
        Effective = effective;
    }

    /// <summary>The files as they were read. The first one is the main file, the others are included by it.</summary>
    public IReadOnlyList<SshdConfigFile> Files { get; }

    /// <summary>The settings that <c>sshd</c> uses with these files.</summary>
    public SshdSettings Effective { get; }

    /// <summary>The connection, or <see langword="null" /> for this computer.</summary>
    internal ServerConnection? Server { get; }

    internal RemoteRights? Rights { get; set; }

    /// <summary>The password for <c>sudo</c> with the line feed that ends it.</summary>
    internal byte[] Password { get; set; } = [];

    /// <inheritdoc />
    public void Dispose()
    {
        CryptographicOperations.ZeroMemory(Password);
        Password = [];
    }

    internal SshdConfigScript.ChangedFile[] GetChanges(IEnumerable<SshdConfigFile> files) =>
    [
        ..files.Join(Files, file => file.Path, file => file.Path, (changed, original) => (Changed: changed, Original: original))
            .Where(pair => pair.Changed.Text != pair.Original.Text)
            .Select(pair => new SshdConfigScript.ChangedFile(
                pair.Changed.Path, _encodings[pair.Changed.Path].GetBytes(pair.Original.Text), GetBytes(pair.Changed)))
    ];

    /// <summary>A file that is not UTF-8 stays readable for its other lines. New characters that it cannot contain change it to UTF-8.</summary>
    private byte[] GetBytes(SshdConfigFile file)
    {
        var encoding = _encodings[file.Path];
        var bytes = encoding.GetBytes(file.Text);
        return encoding.GetString(bytes) == file.Text ? bytes : Encoding.UTF8.GetBytes(file.Text);
    }
}
