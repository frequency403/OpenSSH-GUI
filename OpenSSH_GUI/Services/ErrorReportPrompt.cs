using System.Reflection;
using Material.Icons;
using Microsoft.Extensions.Configuration;
using OpenSSH_GUI.Core.Interfaces;
using OpenSSH_GUI.Core.Lib.ErrorReporting;
using OpenSSH_GUI.Dialogs.Interfaces;
using OpenSSH_GUI.Dialogs.Models;
using OpenSSH_GUI.Extensions;
using OpenSSH_GUI.Resources;

namespace OpenSSH_GUI.Services;

/// <summary>Shows the report about an unhandled error in a dialog.</summary>
public sealed class ErrorReportPrompt(IMessageBoxProvider messageBoxProvider, IConfiguration configuration) : IErrorReportPrompt
{
    /// <inheritdoc />
    public Task ShowAsync(Exception exception)
    {
        var environment = ErrorReportEnvironment.GetCurrent(configuration[Program.VersionEnvVar] ?? "unknown");
        var report = new ErrorReport(environment, exception);
        var (issueUri, isShortened) = report.GetIssueUri(Assembly.GetExecutingAssembly().GetMetadata("SourceUrl"));

        return messageBoxProvider.ShowErrorReportAsync(
            new ErrorReportParams
            {
                Title = StringsAndTexts.ErrorReportTitle,
                Message = exception.Message,
                Icon = MaterialIconKind.ErrorOutline,
                Description = StringsAndTexts.ErrorReportDescription,
                Report = report.Text,
                IssueUri = issueUri,
                Hint = isShortened ? StringsAndTexts.ErrorReportShortenedHint : string.Empty,
                CopyText = StringsAndTexts.ErrorReportCopy,
                CopiedText = StringsAndTexts.ErrorReportCopied,
                OpenIssueText = StringsAndTexts.ErrorReportOpenIssue,
                OpenIssueFailedText = StringsAndTexts.ErrorReportOpenIssueFailed,
                CloseText = StringsAndTexts.ErrorReportClose
            });
    }
}
