using System.Text;
using OpenSSH_GUI.Core.Lib.Misc;

namespace OpenSSH_GUI.Core.Lib.Sshd;

/// <summary>
///     The script that reads and replaces the server configuration, and the format of its input and output. One script does all steps,
///     so an interrupted connection cannot leave a configuration behind that <c>sshd</c> has not accepted.
/// </summary>
internal static class SshdConfigScript
{
    public const int NoServer = 103;
    public const int NoFile = 104;
    public const int Conflict = 105;
    public const int Rejected = 106;
    public const int NotReloaded = 107;
    public const int NotReadable = 108;

    /// <summary>The text for <c>sh</c>. It has no apostrophe, so it can be quoted with them.</summary>
    public static string Text { get; } = ReadResource("sshd-config.sh");

    /// <summary>The text for Windows PowerShell.</summary>
    public static string WindowsText { get; } = ReadResource("sshd-config.ps1");

    public static byte[] CreateRead(string mainPath) => Encoding.UTF8.GetBytes($"BEGIN\nread\n{mainPath}\n");

    public static byte[] CreateApply(string mainPath, bool serviceRequired, IEnumerable<ChangedFile> files) =>
        Encoding.UTF8.GetBytes(
            $"BEGIN\napply\n{mainPath}\n{(serviceRequired ? "required" : string.Empty)}\n" +
            string.Concat(files.Select(file => $"{EncodePath(file)} :{Convert.ToBase64String(file.Old)} :{Convert.ToBase64String(file.New)}\n")) + "END\n");

    public static byte[] CreateRestore(string mainPath, IEnumerable<ChangedFile> files) =>
        Encoding.UTF8.GetBytes($"BEGIN\nrestore\n{mainPath}\n{string.Concat(files.Select(file => $"{EncodePath(file)}\n"))}END\n");

    /// <summary>Reads the lines <c>file path content</c> and <c>effective settings</c>. Paths and contents are encoded with Base64.</summary>
    public static (IReadOnlyList<(string Path, TextContent Content)> Files, SshdSettings Effective) ParseOutput(string output)
    {
        List<(string, TextContent)> files = [];
        var effective = SshdSettings.Empty;
        foreach (var fields in output.Split('\n').Select(line => line.TrimEnd('\r').Split(' ')))
            switch (fields)
            {
                case ["file", var path, var content]:
                    files.Add((Encoding.UTF8.GetString(Convert.FromBase64String(path)), TextContent.Read(Convert.FromBase64String(content))));
                    break;
                case ["effective", var settings]:
                    effective = SshdSettings.Parse(Encoding.UTF8.GetString(Convert.FromBase64String(settings)));
                    break;
            }

        return (files, effective);
    }

    private static string EncodePath(ChangedFile file) => Convert.ToBase64String(Encoding.UTF8.GetBytes(file.Path));

    private static string ReadResource(string name)
    {
        using var reader = new StreamReader(typeof(SshdConfigScript).Assembly.GetManifestResourceStream($"OpenSSH_GUI.Core.Resources.Scripts.{name}")!);
        // Git can check the file out with the line endings of Windows, which sh does not accept.
        return reader.ReadToEnd().ReplaceLineEndings("\n");
    }

    /// <summary>A file with its content before and after the change.</summary>
    public sealed record ChangedFile(string Path, byte[] Old, byte[] New);
}
