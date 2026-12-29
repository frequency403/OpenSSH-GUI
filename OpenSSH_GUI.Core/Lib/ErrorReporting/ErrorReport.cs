using System.Diagnostics;
using System.Text;

namespace OpenSSH_GUI.Core.Lib.ErrorReporting;

/// <summary>
///     A report about an unhandled error that a user can publish. It holds only the system description, the types of the
///     exceptions and the names of the methods in the stack trace. <see cref="Exception.Message" />,
///     <see cref="Exception.Data" />, <see cref="Exception.StackTrace" /> and <c>ToString()</c> can contain paths, host
///     names and user names, so nothing here may read them.
/// </summary>
public sealed class ErrorReport
{
    /// <summary>
    ///     The longest URL that the browser gets. Windows passes at most INTERNET_MAX_URL_LENGTH (about 2048) characters
    ///     to it.
    /// </summary>
    public const int MaximumUrlLength = 2000;

    private const string ShortenedNote = "(shortened, the error dialog has the full report)";

    private readonly ErrorReportEnvironment _environment;
    private readonly List<ReportedException> _exceptions;

    public ErrorReport(ErrorReportEnvironment environment, Exception exception)
    {
        _environment = environment;
        _exceptions = GetExceptions(exception);
        Text = Format(int.MaxValue);
    }

    /// <summary>The full report. It is always in English, because it is meant for the issue tracker.</summary>
    public string Text { get; }

    /// <summary>Returns the address of the bug report form with the fields that the report can fill.</summary>
    /// <param name="sourceUrl">The address of the repository.</param>
    /// <returns>The address, and whether the stack trace was shortened to keep it below <see cref="MaximumUrlLength" />.</returns>
    public (Uri Uri, bool IsShortened) GetIssueUri(string sourceUrl)
    {
        // The names are the ids of the fields in .github/ISSUE_TEMPLATE/bug-report.yml.
        var url = $"{sourceUrl}/issues/new?template=bug-report.yml" +
                  $"&version={Uri.EscapeDataString(_environment.ApplicationVersion)}" +
                  $"&platform={Uri.EscapeDataString(_environment.Platform)}" +
                  $"&os_version={Uri.EscapeDataString($"{_environment.OperatingSystemVersion}, {_environment.Architecture}")}";
        if (GetInstallationOption(_environment.Installation) is { } option)
            url += $"&installation_method={Uri.EscapeDataString(option)}";
        url += "&logs=";

        var available = MaximumUrlLength - url.Length;
        var logs = Uri.EscapeDataString(Text);
        if (logs.Length <= available) return (new Uri(url + logs), false);

        // Fewer frames for every exception, so that the inner exceptions stay in the report.
        for (var frames = _exceptions.Max(exception => exception.Frames.Length) - 1; frames >= 0; frames--)
        {
            logs = Uri.EscapeDataString($"{Format(frames)}\n{ShortenedNote}");
            if (logs.Length <= available) return (new Uri(url + logs), true);
        }

        return (new Uri(url + Uri.EscapeDataString(ShortenedNote)), true);
    }

    private static List<ReportedException> GetExceptions(Exception exception)
    {
        var result = new List<ReportedException>();
        var visited = new HashSet<Exception>(ReferenceEqualityComparer.Instance);
        var pending = new Stack<Exception>([exception]);
        while (pending.TryPop(out var current))
        {
            if (!visited.Add(current)) continue;
            // Without file information, the text has only the types, methods and parameters.
            var frames = new StackTrace(current, false).ToString()
                .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            result.Add(new ReportedException($"{current.GetType()}", frames));

            if (current is AggregateException aggregate)
                foreach (var inner in aggregate.InnerExceptions.Reverse())
                    pending.Push(inner);
            else if (current.InnerException is { } inner)
                pending.Push(inner);
        }

        return result;
    }

    /// <summary>Returns the option of the field "installation_method" in bug-report.yml.</summary>
    private static string? GetInstallationOption(InstallationType installation) => installation switch
    {
        InstallationType.MicrosoftStore => "Microsoft Store",
        InstallationType.AppImage => "AppImage",
        InstallationType.Aur => "AUR (Arch Linux)",
        // The setup file can come from winget or from the release page.
        _ => null
    };

    private string Format(int maximumFrames)
    {
        var builder = new StringBuilder();
        builder.Append("Version: ").Append(_environment.ApplicationVersion).Append('\n');
        builder.Append("Operating system: ").Append(_environment.OperatingSystemVersion).Append('\n');
        builder.Append("Architecture: ").Append(_environment.Architecture);
        if (_environment.Installation is not InstallationType.Unknown)
            builder.Append("\nInstallation: ").Append(GetInstallationOption(_environment.Installation) ?? "Windows setup or winget");

        for (var i = 0; i < _exceptions.Count; i++)
        {
            builder.Append(i == 0 ? "\n\nException: " : "\n\nInner exception: ").Append(_exceptions[i].Type);
            foreach (var frame in _exceptions[i].Frames.Take(maximumFrames))
                builder.Append("\n  ").Append(frame);
        }

        return builder.ToString();
    }

    private sealed record ReportedException(string Type, string[] Frames);
}
