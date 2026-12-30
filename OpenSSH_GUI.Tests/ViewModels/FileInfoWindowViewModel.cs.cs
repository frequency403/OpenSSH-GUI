using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using OpenSSH_GUI.Tests.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Material.Icons;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using OpenSSH_GUI.Core.Extensions;
using OpenSSH_GUI.Core.Interfaces;
using OpenSSH_GUI.Core.Lib.Agent;
using OpenSSH_GUI.Core.Lib.Keys;
using OpenSSH_GUI.Core.Services;
using OpenSSH_GUI.Dialogs.Enums;
using OpenSSH_GUI.Dialogs.Interfaces;
using OpenSSH_GUI.Dialogs.Models;
using OpenSSH_GUI.ViewModels;
using OpenSSH_GUI.Views;
using Renci.SshNet;
using Shouldly;
using SshNet.Keygen;
using Xunit;

namespace OpenSSH_GUI.Tests.ViewModels;

[Collection(HomeDirectoryCollection.Name)]
[Trait("Category", "UI")]
public sealed class FileInfoWindowViewModelTests : IDisposable
{
    private static readonly string HomeVariable = OperatingSystem.IsWindows() ? "USERPROFILE" : "HOME";
    private readonly DirectoryInfo _home = Directory.CreateTempSubdirectory("openssh-gui-ui-");
    private readonly IMessageBoxProvider _messageBoxes = Substitute.For<IMessageBoxProvider>();
    private readonly string? _originalHome = Environment.GetEnvironmentVariable(HomeVariable);
    private readonly ServiceProvider _services;

    public FileInfoWindowViewModelTests()
    {
        Environment.SetEnvironmentVariable(HomeVariable, _home.FullName);

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(Application.Current!);
        services.AddSingleton(_messageBoxes);
        services.AddSingleton(Substitute.For<IDirectoryCrawler>());
        services.AddSingleton(Substitute.For<IKeyFileBackupService>());
        services.AddSingleton(Substitute.For<IFileOwnershipService>());
        services.AddSingleton<ISshKeyFactory, SshKeyFactory>();
        services.AddSingleton<ISshKeyGenerator, SshKeyGenerator>();
        services.AddSingleton<IKeyFileWriterService, KeyFileWriterService>();
        services.AddSingleton<SshKeyManager>();
        services.AddTransient<SshKeyFile>();
        services.RegisterViewWithViewModel<FileInfoWindow, FileInfoWindowViewModel>();
        _services = services.BuildServiceProvider();
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public void Dispose()
    {
        _services.Dispose();
        Environment.SetEnvironmentVariable(HomeVariable, _originalHome);
        _home.Delete(true);
    }

    [AvaloniaFact]
    public async Task RenameKey_UpdatesFileOnDiskAndWindowTitle()
    {
        var key = await CreateKeyAsync("id_name");
        var originalPath = key.AbsoluteFilePath
                ?? throw new InvalidOperationException("The SSH key has no path.");
        var window = await ShowAsync(key);

        _messageBoxes
            .ShowValidatedInputAsync(Arg.Any<ValidatedInputParams>())
            .Returns(new ValidatedInputResult("id_renamed"));

        var RenameKeyButton = window.FindControl<Button>("ChangeFilenameButton")!;

        Click(window, RenameKeyButton);

        var expectedPath = Path.Combine(_home.FullName, "id_renamed");
        await WaitUntilAsync(() =>
            File.Exists(expectedPath) &&
            (window.Title?.Contains("id_renamed", StringComparison.OrdinalIgnoreCase) ?? false));

        File.Exists(originalPath).ShouldBeFalse();
        File.Exists(expectedPath).ShouldBeTrue();
        (window.Title?.Contains("id_renamed", StringComparison.OrdinalIgnoreCase) ?? false)
            .ShouldBeTrue();

        await _messageBoxes.Received(1)
            .ShowValidatedInputAsync(Arg.Any<ValidatedInputParams>());

        window.Close();
    }
    [AvaloniaFact]
    public async Task DeleteKey_DecliningPrompt_KeepsKeyAndLeavesWindowOpen()
    {
        var key = await CreateKeyAsync("id_DeleteKey");
        var closed = false;

        _messageBoxes
            .ShowMessageBoxAsync(
                Arg.Any<string>(),
                Arg.Any<string>(),
                Arg.Any<MessageBoxButtons>(),
                Arg.Any<MaterialIconKind>())
            .Returns(MessageBoxResult.No);

        var window = await ShowAsync(key);

        window.Closed += (sender, eventArgs) =>
        {
            closed = true;
        };

        var DeleteKeyButton = window.FindControl<Button>("DeleteKeyButton")!;
        Click(window, DeleteKeyButton);

        await _messageBoxes.Received(1).ShowMessageBoxAsync(
            Arg.Any<string>(),
            Arg.Any<string>(),
            Arg.Any<MessageBoxButtons>(),
            Arg.Any<MaterialIconKind>());

        File.Exists(key.AbsoluteFilePath).ShouldBeTrue();
        closed.ShouldBeFalse();

        window.Close();
    }

    [AvaloniaFact]
    public async Task DeleteKey_ConfirmingPrompt_DeletesKeyAndClosesWindow()
    {
        var key = await CreateKeyAsync("id_DeleteKey");

        var closed = false;

        _messageBoxes
            .ShowMessageBoxAsync(
                Arg.Any<string>(),
                Arg.Any<string>(),
                Arg.Any<MessageBoxButtons>(),
                Arg.Any<MaterialIconKind>())
            .Returns(MessageBoxResult.Yes);

        var window = await ShowAsync(key);
        window.Closed += (sender, eventArgs) =>
        {
            closed = true;
        };

        var DeleteKeyButton = window.FindControl<Button>("DeleteKeyButton")!;
        Click(window, DeleteKeyButton);

        await WaitUntilAsync(() => !File.Exists(key.AbsoluteFilePath) && closed);

        await _messageBoxes.Received(1).ShowMessageBoxAsync(
            Arg.Any<string>(),
            Arg.Any<string>(),
            Arg.Any<MessageBoxButtons>(),
            Arg.Any<MaterialIconKind>());

        File.Exists(key.AbsoluteFilePath).ShouldBeFalse();
        closed.ShouldBeTrue();

        window.Close();
    }
    [AvaloniaFact]
    public async Task ConvertKey_UpdatesDisplayedFormat()
    {
        var validFormats = new[]
        {
            "PuTTYv3",
            "PuTTYv2",
            "OpenSSH"
        };
        var key = await CreateKeyAsync("id_Format");
        var window = await ShowAsync(key);

        var formatLabel = window.FindControl<TextBlock>("KeyFormatsTextBlock")!;
        var formatBefore = window.ViewModel!.KeyFile.Format;
        var textBefore = formatLabel.Text;

        validFormats.ShouldContain(textBefore);
        textBefore.ShouldBe(formatBefore.ToString());

        var ChangeFormatButton = window.FindControl<SplitButton>("ChangeKeyFormatButton")!;
        Click(window, ChangeFormatButton);

        await WaitUntilAsync(() => window.ViewModel.KeyFile.Format != formatBefore);

        var formatAfter = window.ViewModel.KeyFile.Format;
        var textAfter = formatLabel.Text;

        formatAfter.ShouldNotBe(formatBefore);
        validFormats.ShouldContain(textAfter);
        textAfter.ShouldBe(formatAfter.ToString());

        window.Close();
    }

    [AvaloniaFact]
    public async Task RenameKey_WhenRenameFails_ShowsErrorAndKeepsWindowOpen()
    {
        var key = await CreateKeyAsync("id_failure");
        var conflictingPath = Path.Combine(_home.FullName, "id_existing");

        await File.WriteAllTextAsync(
            conflictingPath,
            "existing file",
            TestContext.Current.CancellationToken);

        _messageBoxes
            .ShowValidatedInputAsync(Arg.Any<ValidatedInputParams>())
            .Returns(new ValidatedInputResult("id_existing"));

        _messageBoxes
            .ShowMessageBoxAsync(Arg.Any<MessageBoxParams>())
            .Returns(MessageBoxResult.No);

        var errorShown = new TaskCompletionSource(
            TaskCreationOptions.RunContinuationsAsynchronously);

        _messageBoxes
            .ShowErrorMessageBoxAsync(Arg.Any<Exception>())
            .Returns(_ =>
            {
                errorShown.TrySetResult();
                return Task.FromResult(MessageBoxResult.None);
            });

        var window = await ShowAsync(key);
        var renameButton = window.FindControl<Button>("ChangeFilenameButton")!;

        Click(window, renameButton);

        await WaitUntilAsync(() => errorShown.Task.IsCompleted);

        await _messageBoxes.Received(1)
            .ShowErrorMessageBoxAsync(Arg.Any<Exception>());

        File.Exists(key.AbsoluteFilePath).ShouldBeTrue();
        File.Exists(conflictingPath).ShouldBeTrue();
        window.IsVisible.ShouldBeTrue();

        window.Close();
    }

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        for (var attempt = 0; attempt < 100; attempt++)
        {
            Dispatcher.UIThread.RunJobs();

            if (condition())
                return;

            await Task.Delay(10, Token);
        }

        condition().ShouldBeTrue();
    }

    private async Task<SshKeyFile> CreateKeyAsync(string name)
    {
        var manager = _services.GetRequiredService<SshKeyManager>();
        var path = Path.Combine(_home.FullName, name);
        (await manager.GenerateNewKey(path, new SshKeyGenerateInfo(SshKeyType.ED25519))).ThrowIfFailure();
        Dispatcher.UIThread.RunJobs();
        return manager.SshKeys.Single(key => key.AbsoluteFilePath == path);
    }
    
    private async Task<FileInfoWindow> ShowAsync()
    {
        var window = await _services.ResolveViewAsync<FileInfoWindow, FileInfoWindowViewModel>(token: Token);
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return window;
    }

    private async Task<FileInfoWindow> ShowAsync(SshKeyFile key)
    {
        var source = key.KeyFileInfo?.KeyFileSource
            ?? throw new InvalidOperationException("The SSH key has no source.");

        var window = await _services.ResolveViewAsync<
            FileInfoWindow,
            FileInfoWindowViewModel,
            SshKeyFileSource>(
            initializerParameters: source,
            token: Token);

        window.Show();
        Dispatcher.UIThread.RunJobs();
        return window;
    }

    private static void Click(FileInfoWindow window, Control control)
    {
        var center = control.TranslatePoint(
            new Point(control.Bounds.Width / 2, control.Bounds.Height / 2),
            window)!.Value;

        window.MouseDown(center, MouseButton.Left);
        window.MouseUp(center, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
    }
}
