using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Threading;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using OpenSSH_GUI.Core.Interfaces;
using ReactiveUI;

namespace OpenSSH_GUI.Core;

/// <summary>
///     Receives errors that no other code handled. It logs them and shows them with a report that the user can publish, so a
///     failed action does not end the application.
/// </summary>
public class ExceptionHandler(ILogger<ExceptionHandler> logger, IServiceProvider serviceProvider) : IObserver<Exception>
{
    private bool _isDialogOpen;

    /// <inheritdoc />
    public void OnCompleted()
    {
        if (Debugger.IsAttached)
            Debugger.Break();
    }

    /// <inheritdoc />
    public void OnError(Exception error) => OnNext(error);

    /// <inheritdoc />
    public void OnNext(Exception value)
    {
        if (Debugger.IsAttached)
            Debugger.Break();
        logger.LogError(value, "Unhandled Exception:");
        Dispatcher.UIThread.Post(() => ShowAsync(value is UnhandledErrorException { InnerException: { } inner } ? inner : value));
    }

    private async void ShowAsync(Exception exception)
    {
        if (_isDialogOpen || !IsMainWindowVisible) return;
        try
        {
            _isDialogOpen = true;
            await serviceProvider.GetRequiredService<IErrorReportPrompt>().ShowAsync(exception);
        }
        catch (Exception e)
        {
            logger.LogError(e, "The error could not be shown");
        }
        finally
        {
            _isDialogOpen = false;
        }
    }

    /// <summary>Whether a dialog can be shown. Without a visible main window there is nothing that could own it.</summary>
    protected virtual bool IsMainWindowVisible =>
        Avalonia.Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime { MainWindow: { IsVisible: true } };
}
