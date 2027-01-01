using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Material.Icons;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using OpenSSH_GUI.Core.Configuration;
using OpenSSH_GUI.Core.Extensions;
using OpenSSH_GUI.Core.Interfaces;
using OpenSSH_GUI.Core.Interfaces.Hosts;
using OpenSSH_GUI.Core.Lib.Keys;
using OpenSSH_GUI.Core.Services;
using OpenSSH_GUI.Dialogs.Enums;
using OpenSSH_GUI.Dialogs.Interfaces;
using OpenSSH_GUI.Dialogs.Models;
using OpenSSH_GUI.Resources;
using OpenSSH_GUI.Services;
using OpenSSH_GUI.Tests.Headless;
using OpenSSH_GUI.ViewModels;
using OpenSSH_GUI.Views;
using Shouldly;
using SshNet.Keygen;
using Xunit;

namespace OpenSSH_GUI.Tests.ViewModels;

/// <summary>Drops files on the main window.</summary>
[Collection(HomeDirectoryCollection.Name)]
[Trait("Category", "UI")]
public sealed class ImportKeyUiTests : IDisposable
{
    private static readonly string HomeVariable = OperatingSystem.IsWindows() ? "USERPROFILE" : "HOME";
    private readonly IDialogHost _dialogHost = Substitute.For<IDialogHost>();
    private readonly DirectoryInfo _home = Directory.CreateTempSubdirectory("osg-");
    private readonly IMessageBoxProvider _messageBoxes = Substitute.For<IMessageBoxProvider>();
    private readonly List<string> _messages = [];
    private readonly string? _originalHome = Environment.GetEnvironmentVariable(HomeVariable);
    private readonly ServiceProvider _services;

    public ImportKeyUiTests()
    {
        Environment.SetEnvironmentVariable(HomeVariable, _home.FullName);
        _home.CreateSubdirectory(".ssh");
        _home.CreateSubdirectory("Downloads");
        var configuration = Substitute.For<IMutableConfiguration<ApplicationConfiguration>>();
        configuration.Current.Returns(new ApplicationConfiguration
        {
            LookupPaths = [HomePath("missing"), HomePath(".ssh")],
            PreferredTheme = default,
            LogLevel = default,
            FontSize = 14,
            LoggerConfiguration = LoggerConfiguration.Default,
            GitHosts = []
        });
        _messageBoxes.ShowMessageBoxAsync(Arg.Any<string>(), Arg.Do<string>(_messages.Add), Arg.Any<MessageBoxButtons>(), Arg.Any<MaterialIconKind>())
            .Returns(MessageBoxResult.Ok);
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<ActivityLog>();
        services.AddTransient<KeyActions>();
        services.AddSingleton(_messageBoxes);
        services.AddSingleton(configuration);
        services.AddSingleton(Application.Current!);
        services.AddSingleton<IConfiguration>(new ConfigurationBuilder().Build());
        services.AddSingleton(Substitute.For<IHostKeyTrustPrompt>());
        services.AddSingleton(Substitute.For<IKnownHostKeyStore>());
        services.AddSingleton(_dialogHost);
        services.AddSingleton(Substitute.For<IGitConfigService>());
        services.AddSingleton(Substitute.For<ISshdConfigService>());
        services.AddSingleton(Substitute.For<ISmartcardService>());
        services.AddSingleton(Substitute.For<IFileOwnershipService>());
        services.AddSingleton(Substitute.For<IDirectoryCrawler>());
        services.AddSingleton(Substitute.For<IKeyFileBackupService>());
        services.AddSingleton(Substitute.For<IServerKeyStore>());
        services.AddSingleton<ServerConnectionService>();
        services.AddSingleton(Substitute.For<ISshAgentService>());
        services.AddSingleton<ISshKeyFactory, SshKeyFactory>();
        services.AddSingleton<IKeyFileWriterService, KeyFileWriterService>();
        services.AddSingleton<ISshKeyGenerator, SshKeyGenerator>();
        services.AddSingleton<SshKeyManager>();
        services.AddSingleton<ISshBackupService, SshBackupService>();
        services.AddTransient<SshKeyFile>();
        services.RegisterViewWithViewModel<MainWindow, MainWindowViewModel>();
        services.RegisterViewWithViewModel<RestoreBackupWindow, RestoreBackupWindowViewModel>();
        _services = services.BuildServiceProvider();
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;
    private SshKeyManager Manager => _services.GetRequiredService<SshKeyManager>();

    public void Dispose()
    {
        _services.Dispose();
        Environment.SetEnvironmentVariable(HomeVariable, _originalHome);
        _home.Delete(true);
    }

    [AvaloniaFact]
    public async Task Drop_KeyPairAndOtherFile_ImportsTheKeyAsCopyAndNamesTheOtherFile()
    {
        await CreateKeyAsync("id_download");
        await File.WriteAllTextAsync(HomePath("Downloads", "notes.txt"), "text", Token);
        var window = await ShowAsync();

        var effects = await DropAsync(window, DragDropEffects.Copy | DragDropEffects.Move | DragDropEffects.Link, "id_download", "id_download.pub", "notes.txt");
        await WaitAsync(() => _messages.Count > 0);

        // After a move, the file manager would delete the original.
        effects.ShouldBe(DragDropEffects.Copy);
        _messages.ShouldBe([string.Format(StringsAndTexts.MainWindowImportKeyNotAPrivateKey, "notes.txt")]);
        Files(".ssh").ShouldBe(["id_download", "id_download.pub"]);
        Files("Downloads").ShouldBe(["id_download", "id_download.pub", "notes.txt"]);
        window.FindControl<DataGrid>("KeyList")!.SelectedItem.ShouldBeSameAs(Manager.SshKeys.ShouldHaveSingleItem());
        window.FindControl<Border>("DropHint")!.IsVisible.ShouldBeFalse();
        window.Close();
    }

    [AvaloniaFact]
    public async Task Drop_NameIsUsed_AsksForAnotherName()
    {
        await CreateKeyAsync("id_test");
        await File.WriteAllTextAsync(HomePath(".ssh", "id_test"), "other", Token);
        _messageBoxes.ShowValidatedInputAsync(Arg.Any<ValidatedInputParams>()).Returns(new ValidatedInputResult("id_test"), new ValidatedInputResult("id_new"));
        var window = await ShowAsync();

        await DropAsync(window, DragDropEffects.Copy, "id_test");
        await WaitAsync(() => Manager.SshKeys.Count > 0);

        await _messageBoxes.Received(2).ShowValidatedInputAsync(Arg.Any<ValidatedInputParams>());
        Files(".ssh").ShouldBe(["id_new", "id_new.pub", "id_test"]);
        (await File.ReadAllTextAsync(HomePath(".ssh", "id_test"), Token)).ShouldBe("other");
        _messages.ShouldBeEmpty();
        window.Close();
    }

    [AvaloniaFact]
    public async Task Drop_Backup_RestoresTheSelectedFilesAndReplacesNothing()
    {
        await CreateKeyAsync("id_listed");
        await CreateKeyAsync("id_lost");
        foreach (var name in (string[])["id_listed", "id_lost"])
            (await Manager.ImportKeyAsync(HomePath("Downloads", name), HomePath(".ssh"), token: Token)).ThrowIfFailure();
        foreach (var name in (string[])["known_hosts", "authorized_keys"])
            await File.WriteAllTextAsync(HomePath(".ssh", name), $"# {name}\n", Token);
        await File.WriteAllTextAsync(HomePath(".ssh", "config"), "Include conf.d/*\n", Token);
        var included = Directory.CreateDirectory(HomePath(".ssh", "conf.d"));
        await File.WriteAllTextAsync(HomePath(".ssh", "conf.d", "work"), "User work\n", Token);
        const string certificate = "ssh-ed25519-cert-v01@openssh.com AAAA\n";
        await File.WriteAllTextAsync(HomePath(".ssh", "id_lost-cert.pub"), certificate, Token);
        var service = _services.GetRequiredService<ISshBackupService>();
        await File.WriteAllBytesAsync(HomePath("Downloads", "backup.zip"), (await service.CreateAsync(Manager.SshKeys, "password", Token))!.Content, Token);
        var lost = Manager.SshKeys.Single(key => key.FileName == "id_lost");
        var content = await File.ReadAllTextAsync(lost.AbsoluteFilePath!, Token);
        (await Manager.TryDeleteKeyAsync(lost, Token)).ThrowIfFailure();
        File.Delete(HomePath(".ssh", "id_lost-cert.pub"));
        File.Delete(HomePath(".ssh", "config"));
        included.Delete(true);
        File.Delete(HomePath(".ssh", "known_hosts"));
        await File.WriteAllTextAsync(HomePath(".ssh", "authorized_keys"), "changed", Token);
        _messageBoxes.ShowSecureInputAsync(Arg.Any<SecureInputParams>())
            .Returns(_ => new SecureInputResult("wrong"u8.ToArray()), _ => new SecureInputResult("password"u8.ToArray()));
        var passwordResults = new List<RetryResult>();
        _messageBoxes.ShowRetryMessageBoxAsync(Arg.Any<Func<Task<RetryResult>>>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<MaterialIconKind>(), Arg.Any<int>(), Arg.Any<bool>())
            .Returns(async call =>
            {
                var tryAction = call.Arg<Func<Task<RetryResult>>>();
                do passwordResults.Add(await tryAction());
                while (passwordResults[^1] is RetryResult.Failed);
                return passwordResults[^1];
            });
        (string Name, bool IsSelected, bool IsEnabled)[] choices = [];
        _dialogHost.ShowDialog(Arg.Any<RestoreBackupWindow>()).Returns(call =>
        {
            var dialog = call.Arg<RestoreBackupWindow>();
            dialog.Show();
            Dispatcher.UIThread.RunJobs();
            choices = [..dialog.GetVisualDescendants().OfType<CheckBox>().Select(box => (AutomationProperties.GetName(box)!, box.IsChecked == true, box.IsEffectivelyEnabled))];
            dialog.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
            return Task.CompletedTask;
        });
        var window = await ShowAsync();

        await DropAsync(window, DragDropEffects.Copy, "backup.zip");
        await WaitAsync(() => File.Exists(HomePath(".ssh", "conf.d", "work")));

        passwordResults.ShouldBe([RetryResult.Failed, RetryResult.Succeeded]);
        choices.ShouldBe([("id_listed", false, false), ("id_lost", true, true), ("config", true, true), ("known_hosts", false, true), ("authorized_keys", false, false), ("conf.d/work", true, true)]);
        Files(".ssh").ShouldBe(["authorized_keys", "config", "id_listed", "id_listed.pub", "id_lost", "id_lost-cert.pub", "id_lost.pub"]);
        (await File.ReadAllTextAsync(HomePath(".ssh", "id_lost"), Token)).ShouldBe(content);
        (await File.ReadAllTextAsync(HomePath(".ssh", "id_lost-cert.pub"), Token)).ShouldBe(certificate);
        (await File.ReadAllTextAsync(HomePath(".ssh", "authorized_keys"), Token)).ShouldBe("changed");
        Manager.SshKeys.Select(key => key.FileName).ShouldBe(["id_listed", "id_lost"]);
        _messages.ShouldBeEmpty();
        window.Close();
    }

    [AvaloniaFact]
    public async Task Drop_WhileADialogIsOpen_IsRejected()
    {
        await CreateKeyAsync("id_test");
        var window = await ShowAsync();
        var dialog = new Window();
        _ = dialog.ShowDialog(window);

        (await DropAsync(window, DragDropEffects.Copy, "id_test")).ShouldBe(DragDropEffects.None);

        Files(".ssh").ShouldBeEmpty();
        dialog.Close();
        window.Close();
    }

    private string HomePath(params string[] parts) => Path.Combine([_home.FullName, ..parts]);

    private string[] Files(string directory) => [..new DirectoryInfo(HomePath(directory)).GetFiles().Select(file => file.Name).Order(StringComparer.Ordinal)];

    /// <summary>Creates a key pair in the directory for downloads. It does not appear in the list.</summary>
    private async Task CreateKeyAsync(string name)
    {
        var generator = _services.GetRequiredService<ISshKeyGenerator>();
        (await generator.Generate(HomePath("Downloads", name), new SshKeyGenerateInfo(SshKeyType.ED25519))).Dispose();
    }

    private async Task<MainWindow> ShowAsync()
    {
        var window = await _services.ResolveViewAsync<MainWindow, MainWindowViewModel>(token: Token);
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return window;
    }

    /// <returns>The effect that the source of the files receives.</returns>
    private async Task<DragDropEffects> DropAsync(MainWindow window, DragDropEffects allowed, params string[] names)
    {
        var data = new DataTransfer();
        foreach (var name in names)
            data.Add(DataTransferItem.CreateFile((await window.StorageProvider.TryGetFileFromPathAsync(HomePath("Downloads", name)))!));
        var result = DragDropEffects.None;
        window.AddHandler(DragDrop.DropEvent, (_, e) => result = e.DragEffects, handledEventsToo: true);
        window.DragDrop(new Point(200, 200), RawDragEventType.DragEnter, data, allowed);
        window.DragDrop(new Point(200, 200), RawDragEventType.Drop, data, allowed);
        Dispatcher.UIThread.RunJobs();
        return result;
    }

    private static async Task WaitAsync(Func<bool> condition)
    {
        for (var i = 0; i < 1200 && !condition(); i++)
        {
            await Task.Delay(25, Token);
            Dispatcher.UIThread.RunJobs();
        }

        condition().ShouldBeTrue();
    }
}
