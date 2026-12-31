using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Microsoft.Extensions.Configuration;
using NSubstitute;
using OpenSSH_GUI.Dialogs.Interfaces;
using OpenSSH_GUI.Dialogs.Models;
using OpenSSH_GUI.Dialogs.Services;
using OpenSSH_GUI.Dialogs.Views;
using OpenSSH_GUI.Services;
using OpenSSH_GUI.Tests.Headless;
using Shouldly;
using Xunit;

namespace OpenSSH_GUI.Tests.ErrorReporting;

[Trait("Category", "UI")]
public sealed class ErrorReportDialogTests
{
    private static readonly Uri IssueUri = new("https://example.com/issues/new");
    private readonly ILauncher _launcher = Substitute.For<ILauncher>();

    [AvaloniaFact]
    public async Task Dialog_ShowsTheReportAndSendsNothingWithoutAClick()
    {
        var dialog = Show();
        var clipboard = dialog.Clipboard!;
        await clipboard.SetTextAsync("before");

        dialog.GetVisualDescendants().OfType<TextBox>().ShouldHaveSingleItem().Text.ShouldBe("the report");
        dialog.GetVisualDescendants().OfType<TextBlock>().ShouldContain(text => text.Text == "the message" && text.IsVisible);
        Click(dialog, "Close");

        dialog.IsVisible.ShouldBeFalse();
        (await clipboard.TryGetTextAsync()).ShouldBe("before");
        _launcher.ReceivedCalls().ShouldBeEmpty();
    }

    [AvaloniaFact]
    public async Task Copy_PutsExactlyTheReportIntoTheClipboard()
    {
        var dialog = Show();

        Click(dialog, "Copy");

        (await dialog.Clipboard!.TryGetTextAsync()).ShouldBe("the report");
        GetHint(dialog).ShouldBe("Copied");
        dialog.IsVisible.ShouldBeTrue();
        _launcher.ReceivedCalls().ShouldBeEmpty();
        dialog.Close();
    }

    [AvaloniaTheory]
    [InlineData(true, "shortened")]
    [InlineData(false, "The browser could not be opened")]
    public async Task OpenIssue_OpensTheFormAndKeepsTheDialogOpen(bool opened, string hint)
    {
        _launcher.LaunchUriAsync(Arg.Any<Uri>()).Returns(opened);
        var dialog = Show();

        Click(dialog, "Open GitHub issue");

        await _launcher.Received(1).LaunchUriAsync(IssueUri);
        GetHint(dialog).ShouldBe(hint);
        dialog.IsVisible.ShouldBeTrue();
        dialog.Close();
    }

    [AvaloniaFact]
    public async Task Provider_ShowsTheDialogUntilTheUserClosesIt()
    {
        var main = new Window();
        main.Show();

        var shown = new MessageBoxProvider(main).ShowErrorReportAsync(new ErrorReportParams { IssueUri = IssueUri });
        Dispatcher.UIThread.RunJobs();
        var dialog = main.OwnedWindows.ShouldHaveSingleItem().ShouldBeOfType<ErrorReportDialog>();
        shown.IsCompleted.ShouldBeFalse();
        dialog.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);

        await shown;
        main.Close();
    }

    [AvaloniaFact]
    public async Task Prompt_ShowsTheMessageOutsideOfTheReport()
    {
        var messageBoxes = Substitute.For<IMessageBoxProvider>();
        ErrorReportParams? shown = null;
        await messageBoxes.ShowErrorReportAsync(Arg.Do<ErrorReportParams>(value => shown = value));
        var configuration = new ConfigurationBuilder().AddInMemoryCollection([new("RUNNING_VERSION", "3.5.0")]).Build();

        await new ErrorReportPrompt(messageBoxes, configuration).ShowAsync(new IOException("/home/jdoe/.ssh"));

        shown.ShouldNotBeNull();
        shown.Message.ShouldBe("/home/jdoe/.ssh");
        shown.Report.ShouldStartWith("Version: 3.5.0\n");
        shown.Report.ShouldNotContain("jdoe");
        shown.IssueUri.AbsoluteUri.ShouldStartWith("https://github.com/frequency403/OpenSSH-GUI/issues/new?template=bug-report.yml");
        shown.IssueUri.AbsoluteUri.ShouldNotContain("jdoe");
    }

    private ErrorReportDialog Show()
    {
        var dialog = new ErrorReportDialog(
            new ErrorReportParams { Message = "the message", Report = "the report", IssueUri = IssueUri, Hint = "shortened" }, _launcher);
        dialog.Show();
        Dispatcher.UIThread.RunJobs();
        return dialog;
    }

    private static string? GetHint(ErrorReportDialog dialog) => dialog.FindControl<TextBlock>("PART_Hint")!.Text;

    private static void Click(Window window, string name)
    {
        window.GetVisualDescendants().OfType<Button>().Single(button => AutomationProperties.GetName(button) == name).Focus();
        window.KeyPressQwerty(PhysicalKey.Space, RawInputModifiers.None);
        window.KeyReleaseQwerty(PhysicalKey.Space, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
    }
}
