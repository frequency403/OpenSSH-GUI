namespace OpenSSH_GUI.Core.Interfaces;

/// <summary>Shows an unhandled error together with a report that the user can publish.</summary>
public interface IErrorReportPrompt
{
    /// <summary>Shows the error and returns when the user closed the dialog. It sends nothing on its own.</summary>
    Task ShowAsync(Exception exception);
}
