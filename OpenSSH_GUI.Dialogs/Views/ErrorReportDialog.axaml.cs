using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using OpenSSH_GUI.Dialogs.Models;
using OpenSSH_GUI.Dialogs.Services;

namespace OpenSSH_GUI.Dialogs.Views;

/// <summary>
///     Shows an error and the report about it. The report leaves the application only when the user clicks a button.
///     The dialog stays open after that, so the user can copy the report and paste it into the opened form.
///     Use <see cref="MessageBoxProvider" /> for convenient async access.
/// </summary>
public partial class ErrorReportDialog : Window
{
    private readonly ILauncher _launcher;
    private readonly ErrorReportParams _params;

    /// <summary>
    ///     Initialises a new <see cref="ErrorReportDialog" /> with the provided <see cref="ErrorReportParams" />.
    /// </summary>
    /// <param name="params">The parameters for the dialog.</param>
    /// <param name="launcher">Opens the browser. By default, the dialog uses its own launcher.</param>
    public ErrorReportDialog(ErrorReportParams @params, ILauncher? launcher = null)
    {
        InitializeComponent();

        _params = @params;
        _launcher = launcher ?? Launcher;
        Title = @params.Title;
        PART_Message.Text = @params.Message;
        PART_Description.Text = @params.Description;
        PART_Report.Text = @params.Report;
        ToolTip.SetTip(PART_CopyButton, @params.CopyText);
        AutomationProperties.SetName(PART_CopyButton, @params.CopyText);
        ToolTip.SetTip(PART_OpenIssueButton, @params.OpenIssueText);
        AutomationProperties.SetName(PART_OpenIssueButton, @params.OpenIssueText);
        ToolTip.SetTip(PART_CloseButton, @params.CloseText);
        AutomationProperties.SetName(PART_CloseButton, @params.CloseText);
        ShowHint(@params.Hint);

        if (@params.Icon is not { } icon) return;
        PART_MaterialIcon.IsVisible = true;
        PART_MaterialIcon.Kind = icon;
    }

    private void ShowHint(string text)
    {
        PART_Hint.Text = text;
        PART_Hint.IsVisible = !string.IsNullOrEmpty(text);
    }

    private async void OnCopyClick(object? sender, RoutedEventArgs e)
    {
        if (Clipboard is not { } clipboard) return;
        await clipboard.SetTextAsync(_params.Report);
        ShowHint(_params.CopiedText);
    }

    private async void OnOpenIssueClick(object? sender, RoutedEventArgs e)
    {
        if (!await _launcher.LaunchUriAsync(_params.IssueUri))
            ShowHint(_params.OpenIssueFailedText);
    }

    private void OnCloseClick(object? sender, RoutedEventArgs e) => Close();
}
