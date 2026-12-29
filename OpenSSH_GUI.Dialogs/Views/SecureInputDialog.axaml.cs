using System.Text;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using OpenSSH_GUI.Dialogs.Models;
using OpenSSH_GUI.Dialogs.Resources;

namespace OpenSSH_GUI.Dialogs.Views;

/// <summary>
///     A modal password-prompt dialog that stores the entered characters directly
///     into a UTF-8 byte buffer, bypassing .NET's managed string allocation as
///     much as Avalonia's text pipeline allows.
/// </summary>
/// <remarks>
///     <para>
///         Avalonia's <see cref="TextBox" /> internally represents its content as a
///         <see cref="string" />.  To minimise exposure, this dialog:
///         <list type="bullet">
///             <item>
///                 Intercepts <see cref="TextBox.TextInputEvent" /> at tunnel phase,
///                 marking the event handled so the default string accumulation is
///                 suppressed.
///             </item>
///             <item>
///                 Maintains its own <see cref="List{T}" /> of raw UTF-8 byte segments,
///                 assembled per typed character.
///             </item>
///             <item>
///                 Handles deleting, replacing a selection and pasting
///                 itself, so the buffer always matches the display.
///             </item>
///         </list>
///         The resulting <see cref="SecureInputResult" /> owns the consolidated byte
///         array and zeros it via
///         <see cref="System.Security.Cryptography.CryptographicOperations.ZeroMemory" />
///         when disposed.
///     </para>
///     <para>
///         Note: The display <see cref="TextBox" /> still holds a string of bullet
///         characters (●), not the actual password, so no sensitive data appears there.
///     </para>
/// </remarks>
public partial class SecureInputDialog : Window
{
    private readonly Encoding _encoding = Encoding.UTF8;
    private readonly int _maxLength;
    private readonly int _minLength;

    // Each entry represents the UTF-8 encoding of one logical character typed
    // by the user.  Kept as separate segments so Backspace can remove the last
    // character correctly even for multi-byte code points.
    private readonly List<byte[]> _segments = new();

    private bool _isInternalClose;

    /// <summary>
    ///     Initialises a new <see cref="SecureInputDialog" />.
    /// </summary>
    /// <param name="title">The window title bar text.</param>
    /// <param name="prompt">Descriptive text shown above the input field.</param>
    /// <param name="minLength">
    ///     Minimum number of characters required. <c>0</c> disables the lower-bound check.
    /// </param>
    /// <param name="maxLength">
    ///     Maximum number of characters allowed. <c>0</c> disables the upper-bound check.
    /// </param>
    public SecureInputDialog(
        string title,
        string prompt,
        int minLength = 1,
        int maxLength = 0)
    {
        InitializeComponent();

        Title = title;
        PART_Prompt.Text = prompt;
        PART_Prompt.IsVisible = !string.IsNullOrWhiteSpace(prompt);

        _minLength = minLength;
        _maxLength = maxLength;

        InterceptInput();
    }

    /// <summary>
    ///     Initialises a new <see cref="SecureInputDialog" /> with the provided <see cref="SecureInputParams" />.
    /// </summary>
    /// <param name="params">The parameters for the secure-input prompt.</param>
    public SecureInputDialog(SecureInputParams @params)
    {
        InitializeComponent();

        _encoding = @params.Encoding;
        Title = @params.Title;
        PART_Prompt.Text = @params.Prompt;
        PART_Prompt.IsVisible = !string.IsNullOrWhiteSpace(@params.Prompt);

        if (@params.Icon.HasValue)
        {
            PART_MaterialIcon.IsVisible = true;
            PART_MaterialIcon.Kind = @params.Icon.Value;
        }

        _minLength = @params.MinLength;
        _maxLength = @params.MaxLength;

        InterceptInput();
    }

    /// <summary>
    ///     Handles every way to change the text before the <see cref="TextBox" /> does, so the display and the stored
    ///     passphrase never differ.
    /// </summary>
    private void InterceptInput()
    {
        PART_Input.AddHandler(TextInputEvent, OnInputTextInput, RoutingStrategies.Tunnel);
        PART_Input.AddHandler(KeyDownEvent, OnInputKeyDown, RoutingStrategies.Tunnel);
        PART_Input.PastingFromClipboard += OnInputPasting;
        // A change that none of the handlers above knows must not be shown, because it is not part of the passphrase.
        PART_Input.TextChanged += (_, _) => ShowBullets(PART_Input.CaretIndex);
    }

    // -------------------------------------------------------------------------
    //  Window events
    // -------------------------------------------------------------------------

    /// <summary>
    ///     Moves keyboard focus to the password field once the window is shown.
    /// </summary>
    private void OnOpened(object? sender, EventArgs e) { PART_Input.Focus(); }

    // -------------------------------------------------------------------------
    //  Secure input interception
    // -------------------------------------------------------------------------

    /// <summary>Takes typed characters before the <see cref="TextBox" /> stores them in a string.</summary>
    private void OnInputTextInput(object? sender, TextInputEventArgs e)
    {
        e.Handled = true;
        if (!string.IsNullOrEmpty(e.Text)) ReplaceSelection(e.Text);
    }

    private async void OnInputPasting(object? sender, RoutedEventArgs e)
    {
        e.Handled = true;
        try
        {
            if (Clipboard is not null && await Clipboard.TryGetTextAsync() is { Length: > 0 } text) ReplaceSelection(text);
        }
        catch (Exception exception)
        {
            ShowError(exception.Message);
        }
    }

    /// <summary>Handles the keys that delete characters, and <see cref="Key.Enter" /> to confirm the dialog.</summary>
    private void OnInputKeyDown(object? sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Back:
                e.Handled = true;
                Delete(-1);
                break;

            case Key.Delete:
                e.Handled = true;
                Delete(1);
                break;

            case Key.Enter:
                e.Handled = true;
                TryConfirm();
                break;
        }
    }

    /// <summary>Deletes the selection, or the character before (-1) or after (1) the caret.</summary>
    private void Delete(int direction)
    {
        var (start, end) = GetSelection();
        if (start != end)
            Replace(start, end, string.Empty);
        else if (direction < 0)
            Replace(Math.Max(0, start - 1), start, string.Empty);
        else
            Replace(start, Math.Min(_segments.Count, start + 1), string.Empty);
    }

    private void ReplaceSelection(string text)
    {
        var (start, end) = GetSelection();
        Replace(start, end, text);
    }

    /// <summary>
    ///     Every character has one bullet in the text box, so the positions there are the positions in
    ///     <see cref="_segments" />. Without a selection both values are the caret position.
    /// </summary>
    private (int Start, int End) GetSelection()
    {
        var (start, end) = (PART_Input.SelectionStart, PART_Input.SelectionEnd);
        if (start == end) start = end = PART_Input.CaretIndex;
        return (Math.Min(Math.Min(start, end), _segments.Count), Math.Min(Math.Max(start, end), _segments.Count));
    }

    /// <summary>
    ///     Replaces a range of characters. Control characters, such as a line break at the end of a copied passphrase, are
    ///     left out.
    /// </summary>
    private void Replace(int start, int end, string text)
    {
        for (var i = start; i < end; i++) Array.Clear(_segments[i]);
        _segments.RemoveRange(start, end - start);

        var position = start;
        foreach (var rune in text.EnumerateRunes())
        {
            if (Rune.IsControl(rune)) continue;
            if (_maxLength > 0 && _segments.Count >= _maxLength) break;
            _segments.Insert(position++, _encoding.GetBytes(rune.ToString()));
        }

        ShowBullets(position);
        HideError();
    }

    private void ShowBullets(int caretIndex)
    {
        var bullets = new string('●', _segments.Count);
        if ((PART_Input.Text ?? string.Empty) != bullets) PART_Input.Text = bullets;
        PART_Input.ClearSelection();
        PART_Input.CaretIndex = Math.Min(caretIndex, _segments.Count);
    }

    // -------------------------------------------------------------------------
    //  Button handlers
    // -------------------------------------------------------------------------

    private void OnOkClick(object? sender, RoutedEventArgs e) { TryConfirm(); }

    private void OnCancelClick(object? sender, RoutedEventArgs e)
    {
        ZeroSegments();
        _isInternalClose = true;
        Close(null);
    }

    // -------------------------------------------------------------------------
    //  Private helpers
    // -------------------------------------------------------------------------

    /// <summary>
    ///     Validates the current input length, then consolidates all byte segments
    ///     into a single array, wraps it in a <see cref="SecureInputResult" />,
    ///     and closes the dialog with that result.
    /// </summary>
    private void TryConfirm()
    {
        if (_minLength > 0 && _segments.Count < _minLength)
        {
            ShowError(string.Format(DialogTexts.PasswordTooShort, _minLength));
            return;
        }

        var buffer = ConsolidateBuffer();
        ZeroSegments();
        _isInternalClose = true;
        Close(new SecureInputResult(buffer));
    }

    /// <summary>
    ///     Merges all <see cref="_segments" /> into one contiguous byte array.
    /// </summary>
    private byte[] ConsolidateBuffer()
    {
        var totalLength = 0;
        foreach (var seg in _segments) totalLength += seg.Length;

        var buffer = new byte[totalLength];
        var offset = 0;

        foreach (var seg in _segments)
        {
            seg.CopyTo(buffer, offset);
            offset += seg.Length;
        }

        return buffer;
    }

    /// <summary>
    ///     Zeros and clears all byte segments in <see cref="_segments" />.
    /// </summary>
    private void ZeroSegments()
    {
        foreach (var seg in _segments)
            Array.Clear(seg, 0, seg.Length);

        _segments.Clear();
    }

    private void ShowError(string message)
    {
        PART_Error.Text = message;
        PART_Error.IsVisible = true;
    }

    private void HideError()
    {
        PART_Error.IsVisible = false;
        PART_Error.Text = string.Empty;
    }
    private void Window_OnClosing(object? sender, WindowClosingEventArgs e)
    {
        if (_isInternalClose)
            return;

        e.Cancel = true;
        _isInternalClose = true;
        Closing -= Window_OnClosing;
        Close(null);
    }
}