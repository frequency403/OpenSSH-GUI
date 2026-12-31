using Avalonia.Controls;
using Material.Icons;
using OpenSSH_GUI.Dialogs.Enums;
using OpenSSH_GUI.Dialogs.Interfaces;
using OpenSSH_GUI.Dialogs.Models;
using OpenSSH_GUI.Dialogs.Resources;
using OpenSSH_GUI.Dialogs.Views;

namespace OpenSSH_GUI.Dialogs.Services;

/// <summary>
///     Provides static factory methods for showing application dialogs.
///     All methods must be called from the UI thread.
/// </summary>
public class MessageBoxProvider(Window owner) : IMessageBoxProvider
{
    /// <inheritdoc />
    public Task<MessageBoxResult> ShowMessageBoxAsync(
        string title,
        string message,
        MessageBoxButtons buttons = MessageBoxButtons.Ok,
        MaterialIconKind icon = MaterialIconKind.ErrorOutline) => ShowMessageBoxAsync(
        new MessageBoxParams
        {
            Title = title,
            Message = message,
            Buttons = buttons,
            Icon = icon
        });

    /// <inheritdoc />
    public Task<MessageBoxResult> ShowMessageBoxAsync(MessageBoxParams @params)
    {
        var dialog = new MessageBoxDialog(@params);
        return dialog.ShowDialog<MessageBoxResult>(GetTopWindow());
    }

    /// <inheritdoc />
    public async Task<bool> ConfirmRemovalAsync(string title, string message) => await ShowMessageBoxAsync(
        new MessageBoxParams
        {
            Title = title,
            Message = message,
            Buttons = MessageBoxButtons.YesNo,
            Icon = MaterialIconKind.AlertOutline,
            IsDestructive = true
        }) is MessageBoxResult.Yes;

    public Task<MessageBoxResult> ShowErrorMessageBoxAsync(Exception? e = null, string? customMessage = null)
    {
        return ShowMessageBoxAsync(
            new MessageBoxParams
            {
                Title = e?.GetType().Name ?? DialogTexts.Error,
                Message = e switch
                {
                    not null when !string.IsNullOrWhiteSpace(customMessage) => string.Join(" ", customMessage, e.Message),
                    null when !string.IsNullOrWhiteSpace(customMessage) => customMessage,
                    not null => e.Message,
                    _ => string.Empty
                },
                Buttons = MessageBoxButtons.Ok,
                Icon = MaterialIconKind.ErrorOutline
            });
    }

    /// <inheritdoc />
    public Task ShowErrorReportAsync(ErrorReportParams @params) => new ErrorReportDialog(@params).ShowDialog(GetTopWindow());

    public async Task<bool> ShowRetryMessageBoxAsync(Func<Task<bool?>> tryActionAsync, string title, string message,
        MaterialIconKind icon = MaterialIconKind.ErrorOutline, int retries = 3, bool showTryCountInTitle = true)
    {
        var tryCount = 1;
        var titleBase = title;

        while (tryCount <= retries)
        {
            if (showTryCountInTitle)
                title = string.Join(" ", titleBase, string.Join("/", tryCount, retries));
            if (await tryActionAsync() is null or true)
                return true;
            if (await ShowMessageBoxAsync(title, message, MessageBoxButtons.OkCancel, icon) is MessageBoxResult.Cancel)
                return true;
            tryCount++;
        }

        return tryCount <= retries;
    }

    /// <inheritdoc />
    public Task<SecureInputResult?> ShowSecureInputAsync(
        string title,
        string prompt,
        int minLength = 1,
        int maxLength = 0) => ShowSecureInputAsync(
        new SecureInputParams
        {
            Title = title,
            Prompt = prompt,
            MinLength = minLength,
            MaxLength = maxLength
        });

    /// <inheritdoc />
    public Task<SecureInputResult?> ShowSecureInputAsync(SecureInputParams @params)
    {
        var dialog = new SecureInputDialog(@params);
        return dialog.ShowDialog<SecureInputResult?>(GetTopWindow());
    }

    /// <inheritdoc />
    public Task<ValidatedInputResult?> ShowValidatedInputAsync(
        string title,
        string prompt,
        Func<string, string?> validator,
        string initialValue = "",
        string? watermark = null) => ShowValidatedInputAsync(
        new ValidatedInputParams
        {
            Title = title,
            Prompt = prompt,
            Validator = validator,
            InitialValue = initialValue,
            Watermark = watermark ?? DialogTexts.EnterValue
        });

    /// <inheritdoc />
    public Task<ValidatedInputResult?> ShowValidatedInputAsync(ValidatedInputParams @params)
    {
        var dialog = new ValidatedInputDialog(@params);
        return dialog.ShowDialog<ValidatedInputResult?>(GetTopWindow());
    }

    /// <summary>
    ///     Gets the window the user is working in. A dialog that belongs to the main window would bring the main window in
    ///     front of the other windows when it closes.
    /// </summary>
    private Window GetTopWindow()
    {
        var window = owner;
        while (window.OwnedWindows.LastOrDefault(owned => owned.IsVisible) is { } owned) window = owned;
        return window;
    }
}
