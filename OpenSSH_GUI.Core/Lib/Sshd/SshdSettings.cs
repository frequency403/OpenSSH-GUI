namespace OpenSSH_GUI.Core.Lib.Sshd;

/// <summary>The settings that <c>sshd</c> uses, including its defaults, as <c>sshd -T</c> prints them.</summary>
public sealed class SshdSettings
{
    private readonly ILookup<string, string> _values;

    private SshdSettings(IEnumerable<(string Keyword, string Value)> values) =>
        _values = values.ToLookup(item => item.Keyword, item => item.Value, StringComparer.OrdinalIgnoreCase);

    /// <summary>Used when the installed version does not tell its settings.</summary>
    public static SshdSettings Empty { get; } = new([]);

    /// <summary>The ports on which <c>sshd</c> listens.</summary>
    public IReadOnlyList<int> Ports =>
    [
        .._values["listenaddress"].Select(address => address[(address.LastIndexOf(':') + 1)..].Split(' ')[0])
            .Select(port => int.TryParse(port, out var number) ? number : 0).Where(port => port > 0).Distinct()
    ];

    /// <summary>Returns the value of a keyword, or <see langword="null" /> if it is unknown or not set. The values of a list are separated by spaces.</summary>
    public string? this[string keyword] => _values.Contains(keyword) ? string.Join(' ', _values[keyword].Select(Normalize)) : null;

    internal static SshdSettings Parse(string output) => new(
        output.Split('\n').Select(line => line.TrimEnd('\r').Split(' ', 2)).Where(parts => parts.Length == 2).Select(parts => (parts[0], parts[1])));

    /// <summary><c>sshd -T</c> prints the old name of this value.</summary>
    private static string Normalize(string value) => value is "without-password" ? "prohibit-password" : value;
}
