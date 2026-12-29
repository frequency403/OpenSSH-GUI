using System.Text;

namespace OpenSSH_GUI.Core.Lib.Misc;

/// <summary>The text of a file and the encoding that writes unchanged lines back byte by byte.</summary>
public sealed record TextContent(string Text, Encoding Encoding)
{
    private static readonly UTF8Encoding Utf8 = new(false, true);

    /// <summary>
    ///     Reads UTF-8. Other content is read as Latin-1, because that maps every byte to one character. Old key files contain
    ///     such comments, and a replacement character would destroy them when the file is saved.
    /// </summary>
    public static TextContent Read(byte[] bytes)
    {
        try
        {
            return new TextContent(Read(bytes, Utf8), Utf8);
        }
        catch (DecoderFallbackException)
        {
            return new TextContent(Read(bytes, Encoding.Latin1), Encoding.Latin1);
        }
    }

    private static string Read(byte[] bytes, Encoding encoding)
    {
        using var reader = new StreamReader(new MemoryStream(bytes), encoding);
        return reader.ReadToEnd();
    }
}
