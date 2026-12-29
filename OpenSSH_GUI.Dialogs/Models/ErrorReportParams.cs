namespace OpenSSH_GUI.Dialogs.Models;

/// <summary>
///     Parameters for displaying an error together with a report that the user can publish.
/// </summary>
public class ErrorReportParams : MessageBoxParams
{
    /// <summary>
    ///     Gets or sets the text that explains the report.
    /// </summary>
    public string Description { get; set; } = string.Empty;

    /// <summary>
    ///     Gets or sets the full report. The dialog shows and copies exactly this text.
    /// </summary>
    public string Report { get; set; } = string.Empty;

    /// <summary>
    ///     Gets or sets the address that opens in the browser when the user clicks the issue button.
    /// </summary>
    public required Uri IssueUri { get; set; }

    /// <summary>
    ///     Gets or sets the hint shown below the report. An empty text hides it.
    /// </summary>
    public string Hint { get; set; } = string.Empty;

    /// <summary>
    ///     Gets or sets the text of the copy button.
    /// </summary>
    public string CopyText { get; set; } = "Copy";

    /// <summary>
    ///     Gets or sets the hint shown after the report was copied.
    /// </summary>
    public string CopiedText { get; set; } = "Copied";

    /// <summary>
    ///     Gets or sets the text of the issue button.
    /// </summary>
    public string OpenIssueText { get; set; } = "Open GitHub issue";

    /// <summary>
    ///     Gets or sets the hint shown when the browser could not be opened.
    /// </summary>
    public string OpenIssueFailedText { get; set; } = "The browser could not be opened";

    /// <summary>
    ///     Gets or sets the text of the close button.
    /// </summary>
    public string CloseText { get; set; } = "Close";
}
