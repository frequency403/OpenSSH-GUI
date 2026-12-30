using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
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
            LoggerConfiguration = LoggerConfiguration.Default
        });
        _messageBoxes.ShowMessageBoxAsync(Arg.Any<string>(), Arg.Do<string>(_messages.Add), Arg.Any<MessageBoxButtons>(), Arg.Any<MaterialIconKind>())
            .Returns(MessageBoxResult.Ok);
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(_messageBoxes);
        services.AddSingleton(configuration);
        services.AddSingleton(Application.Current!);
        services.AddSingleton<IConfiguration>(new ConfigurationBuilder().Build());
        services.AddSingleton(Substitute.For<IHostKeyTrustPrompt>());
        services.AddSingleton(Substitute.For<IKnownHostKeyStore>());
        services.AddSingleton(Substitute.For<IDialogHost>());
        services.AddSingleton(Substitute.For<IGitConfigService>());
        services.AddSingleton(Substitute.For<IFileOwnershipService>());
        services.AddSingleton(Substitute.For<IDirectoryCrawler>());
        services.AddSingleton(Substitute.For<IKeyFileBackupService>());
        services.AddSingleton<ServerConnectionService>();
        services.AddSingleton<ISshKeyFactory, SshKeyFactory>();
        services.AddSingleton<IKeyFileWriterService, KeyFileWriterService>();
        services.AddSingleton<ISshKeyGenerator, SshKeyGenerator>();
        services.AddSingleton<SshKeyManager>();
        services.AddTransient<SshKeyFile>();
        services.RegisterViewWithViewModel<MainWindow, MainWindowViewModel>();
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
