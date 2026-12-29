using System.Text;
using Avalonia.Controls;
using Avalonia.Headless;
using OpenSSH_GUI.Tests.Headless;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Threading;
using OpenSSH_GUI.Dialogs.Models;
using OpenSSH_GUI.Dialogs.Views;
using Shouldly;
using Xunit;

namespace OpenSSH_GUI.Tests.ViewModels;

/// <summary>The entered passphrase must be exactly what the user typed, pasted and deleted.</summary>
[Trait("Category", "UI")]
public sealed class SecureInputDialogTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [AvaloniaFact]
    public async Task Typed_IsReturned()
    {
        var (dialog, input, result) = Show();
        dialog.KeyTextInput("pässwörd€😀");
        input.Text!.Length.ShouldBe(10);

        (await ConfirmAsync(dialog, result)).ShouldBe("pässwörd€😀");
    }

    [AvaloniaFact]
    public async Task Pasted_IsReturnedAndNotShown()
    {
        var (dialog, input, result) = Show();
        await dialog.Clipboard!.SetTextAsync("from the password manager");
        dialog.KeyTextInput("a");

        Press(dialog, PhysicalKey.V, RawInputModifiers.Control);
        await WaitForLengthAsync(input, 26);

        input.Text.ShouldBe(new string('●', 26));
        (await ConfirmAsync(dialog, result)).ShouldBe("afrom the password manager");
    }

    [AvaloniaFact]
    public async Task Pasted_WithLineBreak_IgnoresIt()
    {
        var (dialog, input, result) = Show();
        await dialog.Clipboard!.SetTextAsync("secret\r\n");

        Press(dialog, PhysicalKey.V, RawInputModifiers.Control);
        await WaitForLengthAsync(input, 6);

        (await ConfirmAsync(dialog, result)).ShouldBe("secret");
    }

    [AvaloniaFact]
    public async Task EditedInTheMiddle_IsReturned()
    {
        var (dialog, input, result) = Show();
        dialog.KeyTextInput("abcd");
        input.CaretIndex = 2;

        dialog.KeyTextInput("X");
        Press(dialog, PhysicalKey.Delete);
        Press(dialog, PhysicalKey.ArrowLeft);
        Press(dialog, PhysicalKey.Backspace);

        (await ConfirmAsync(dialog, result)).ShouldBe("aXd");
    }

    [AvaloniaTheory]
    [InlineData(PhysicalKey.Backspace)]
    [InlineData(PhysicalKey.Delete)]
    public async Task SelectedAndRemoved_IsReturned(PhysicalKey key)
    {
        var (dialog, input, result) = Show();
        dialog.KeyTextInput("abcd");
        input.SelectAll();

        Press(dialog, key);
        input.Text.ShouldBeNullOrEmpty();
        dialog.KeyTextInput("new");
        Press(dialog, PhysicalKey.Z, RawInputModifiers.Control);

        input.Text!.Length.ShouldBe(3);
        (await ConfirmAsync(dialog, result)).ShouldBe("new");
    }

    [AvaloniaTheory]
    [InlineData(PhysicalKey.Delete, RawInputModifiers.Control)]
    [InlineData(PhysicalKey.Delete, RawInputModifiers.Shift)]
    [InlineData(PhysicalKey.Backspace, RawInputModifiers.Control)]
    [InlineData(PhysicalKey.X, RawInputModifiers.Control)]
    public async Task AnyDeletingShortcut_KeepsDisplayAndValueEqual(PhysicalKey key, RawInputModifiers modifiers)
    {
        var (dialog, input, result) = Show();
        dialog.KeyTextInput("abcd");
        input.CaretIndex = 2;

        Press(dialog, key, modifiers);

        var shown = input.Text!.Length;
        (await ConfirmAsync(dialog, result)).Length.ShouldBe(shown);
    }

    [AvaloniaFact]
    public async Task TextSetByOtherCode_IsNotShown()
    {
        var (dialog, input, result) = Show();
        dialog.KeyTextInput("abc");

        input.Text = "something else";
        Dispatcher.UIThread.RunJobs();

        input.Text.ShouldBe("●●●");
        (await ConfirmAsync(dialog, result)).ShouldBe("abc");
    }

    [AvaloniaFact]
    public async Task Selected_IsReplacedByTyping()
    {
        var (dialog, input, result) = Show();
        dialog.KeyTextInput("abcd");
        input.SelectionStart = 1;
        input.SelectionEnd = 3;

        dialog.KeyTextInput("X");

        (await ConfirmAsync(dialog, result)).ShouldBe("aXd");
    }

    private static (SecureInputDialog Dialog, TextBox Input, Task<SecureInputResult?> Result) Show()
    {
        var owner = new Window();
        owner.Show();
        var dialog = new SecureInputDialog(new SecureInputParams { Title = "Test", Prompt = "Test", MinLength = 0 });
        var result = dialog.ShowDialog<SecureInputResult?>(owner);
        Dispatcher.UIThread.RunJobs();
        return (dialog, dialog.FindControl<TextBox>("PART_Input")!, result);
    }

    private static void Press(Window window, PhysicalKey key, RawInputModifiers modifiers = RawInputModifiers.None)
    {
        window.KeyPressQwerty(key, modifiers);
        window.KeyReleaseQwerty(key, modifiers);
        Dispatcher.UIThread.RunJobs();
    }

    /// <summary>The text box reads the clipboard asynchronously.</summary>
    private static async Task WaitForLengthAsync(TextBox input, int length)
    {
        for (var i = 0; i < 500 && input.Text?.Length != length; i++)
        {
            await Task.Delay(10, Token);
            Dispatcher.UIThread.RunJobs();
        }

        input.Text?.Length.ShouldBe(length);
    }

    private static async Task<string> ConfirmAsync(Window dialog, Task<SecureInputResult?> result)
    {
        dialog.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
        using var value = await result.WaitAsync(TimeSpan.FromSeconds(5), Token);
        return Encoding.UTF8.GetString(value!.Value.Span);
    }
}
