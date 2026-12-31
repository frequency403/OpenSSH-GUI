using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Material.Icons;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using OpenSSH_GUI.Core.Configuration;
using OpenSSH_GUI.Core.Extensions;
using OpenSSH_GUI.Core.Interfaces;
using OpenSSH_GUI.Core.Interfaces.Hosts;
using OpenSSH_GUI.Core.Lib.HostKeys;
using OpenSSH_GUI.Core.Lib.Keys;
using OpenSSH_GUI.Core.Lib.Misc;
using OpenSSH_GUI.Core.Services;
using OpenSSH_GUI.Dialogs.Enums;
using OpenSSH_GUI.Dialogs.Interfaces;
using OpenSSH_GUI.Resources;
using OpenSSH_GUI.SshConfig.Extensions;
using OpenSSH_GUI.Tests.Core.Services;
using OpenSSH_GUI.Tests.Headless;
using OpenSSH_GUI.ViewModels;
using OpenSSH_GUI.Views;
using Shouldly;
using SshNet.Keygen;
using Xunit;

namespace OpenSSH_GUI.Tests.ViewModels;

/// <summary>Uploads a key from the main window to an <c>sshd</c> process.</summary>
[Collection(HomeDirectoryCollection.Name)]
[Trait("Category", "UI")]
public sealed class UploadKeyUiTests : IDisposable
{
    private static readonly string HomeVariable = OperatingSystem.IsWindows() ? "USERPROFILE" : "HOME";
    private readonly DirectoryInfo _directory = Directory.CreateTempSubdirectory("osg-");
    private readonly string? _originalHome = Environment.GetEnvironmentVariable(HomeVariable);
    private readonly ServiceProvider _services;
    private readonly List<string> _messages = [];
    private MessageBoxResult _answer;
    private SshTestServer? _server;

    public UploadKeyUiTests()
    {
        Environment.SetEnvironmentVariable(HomeVariable, LocalPath());
        Directory.CreateDirectory(LocalPath(".ssh"));
        Directory.CreateDirectory(RemotePath(".ssh"));
        var prompt = Substitute.For<IHostKeyTrustPrompt>();
        prompt.ConfirmUnknownHostKeyAsync(Arg.Any<HostKeyInfo>(), Arg.Any<IReadOnlyList<string>>()).Returns(true);
        var messageBoxes = Substitute.For<IMessageBoxProvider>();
        messageBoxes.ShowMessageBoxAsync(Arg.Any<string>(), Arg.Do<string>(_messages.Add), Arg.Any<MessageBoxButtons>(), Arg.Any<MaterialIconKind>())
            .Returns(_ => _answer);
        var services = new ServiceCollection();
        services.AddSingleton(messageBoxes);
        services.AddLogging();
        services.AddSingleton(Application.Current!);
        services.AddSingleton<IConfiguration>(new ConfigurationBuilder().AddSshConfig(LocalPath(".ssh", "config"), true, false).Build());
        services.AddSingleton(prompt);
        services.AddSingleton<IKnownHostKeyStore>(new KnownHostKeyStore(NullLogger<KnownHostKeyStore>.Instance, LocalPath(".ssh", "known_hosts")));
        services.AddSingleton(Substitute.For<IDialogHost>());
        services.AddSingleton(Substitute.For<IGitConfigService>());
        services.AddSingleton(Substitute.For<ISshdConfigService>());
        services.AddSingleton(Substitute.For<IDirectoryCrawler>());
        services.AddSingleton(Substitute.For<IMutableConfiguration<ApplicationConfiguration>>());
        services.AddSingleton(Substitute.For<IKeyFileBackupService>());
        services.AddSingleton(Substitute.For<IFileOwnershipService>());
        services.AddSingleton<ServerConnectionService>();
        services.AddSingleton<ISshKeyFactory, SshKeyFactory>();
        services.AddSingleton<IKeyFileWriterService, KeyFileWriterService>();
        services.AddSingleton<ISshKeyGenerator, SshKeyGenerator>();
        services.AddSingleton<SshKeyManager>();
        services.AddSingleton<ISshBackupService, SshBackupService>();
        services.AddTransient<SshKeyFile>();
        services.RegisterViewWithViewModel<MainWindow, MainWindowViewModel>();
        _services = services.BuildServiceProvider();
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public void Dispose()
    {
        _services.Dispose();
        _server?.Dispose();
        Environment.SetEnvironmentVariable(HomeVariable, _originalHome);
        _directory.Delete(true);
    }

    [AvaloniaFact]
    public async Task UploadButton_UploadsTheKeyToTheConnectedServerAfterTheConfirmation()
    {
        SshTestServer.SkipIfMissing();
        await CreateKeyAsync(Path.Combine(_directory.FullName, "host"));
        var login = await CreateKeyAsync(LocalPath(".ssh", "id_login"));
        _server = await SshTestServer.StartAsync(
            _directory, Path.Combine(_directory.FullName, "host"), $"{login.AbsoluteFilePath}.pub {RemotePath(".ssh", "authorized_keys")}");
        var window = await _services.ResolveViewAsync<MainWindow, MainWindowViewModel>(token: Token);
        window.Show();
        Dispatcher.UIThread.RunJobs();
        var button = window.GetVisualDescendants().OfType<Button>()
            .Single(button => button.Name == "UploadKeyButton" && ReferenceEquals(button.DataContext, login));
        button.IsEffectivelyVisible.ShouldBeFalse();

        var service = _services.GetRequiredService<ServerConnectionService>();
        await ConnectAsync();

        _answer = MessageBoxResult.No;
        await PressAsync(window, button, 1);
        _messages.ShouldBe([string.Format(StringsAndTexts.MainWindowUploadKeyQuestion, "id_login", $"{Environment.UserName}@127.0.0.1")]);
        File.Exists(RemotePath(".ssh", "authorized_keys")).ShouldBeFalse();

        _answer = MessageBoxResult.Yes;
        await PressAsync(window, button, 3);
        _messages[^1].ShouldBe($"{StringsAndTexts.MainWindowUploadKeyAdded} {StringsAndTexts.MainWindowUploadKeyLoginSucceeded}");
        var publicKey = (await File.ReadAllTextAsync($"{login.AbsoluteFilePath}.pub", Token)).Trim();
        (await File.ReadAllTextAsync(RemotePath(".ssh", "authorized_keys"), Token)).ShouldBe($"{publicKey}\n");

        await WaitAsync(() => !button.IsEffectivelyEnabled);
        ToolTip.SetIsOpen(button, true);
        Dispatcher.UIThread.RunJobs();
        ((Control)ToolTip.GetTip(button)!).GetVisualDescendants().OfType<Label>().Where(label => label.IsEffectivelyVisible)
            .Select(label => label.Content).ShouldBe([StringsAndTexts.MainWindowUploadKey, StringsAndTexts.MainWindowUploadKeyOnServer]);
        ToolTip.SetIsOpen(button, false);

        // The key is known again after a new connection, and it can be uploaded again after it was removed from the server.
        await service.CloseConnection(token: Token);
        await ConnectAsync();
        button.IsEffectivelyEnabled.ShouldBeFalse();
        var authorizedKeys = await service.ServerConnection.GetAuthorizedKeysFromServerAsync(Token);
        authorizedKeys.AuthorizedKeys.ShouldHaveSingleItem().MarkedForDeletion = true;
        await service.ServerConnection.WriteAuthorizedKeysChangesToServerAsync(authorizedKeys, Token);
        await WaitAsync(() => button.IsEffectivelyEnabled);

        // Another program adds the key.
        await File.WriteAllTextAsync(RemotePath(".ssh", "authorized_keys"), $"{publicKey}\n", Token);
        window.Activate();
        await WaitAsync(() => !button.IsEffectivelyEnabled);

        await service.CloseConnection(token: Token);
        await WaitAsync(() => !button.IsEffectivelyVisible);
        window.Close();

        async Task ConnectAsync()
        {
            (await service.EstablishConnection(new KeyConnectionCredentials(_server.Address, Environment.UserName, login), Token)).ShouldBeTrue();
            await WaitAsync(() => button.IsEffectivelyVisible);
        }
    }

    private string LocalPath(params string[] parts) => Path.Combine([_directory.FullName, "local", ..parts]);
    private string RemotePath(params string[] parts) => Path.Combine([_directory.FullName, "home", ..parts]);

    private async Task<SshKeyFile> CreateKeyAsync(string path)
    {
        var manager = _services.GetRequiredService<SshKeyManager>();
        (await manager.GenerateNewKey(path, new SshKeyGenerateInfo(SshKeyType.ED25519))).ThrowIfFailure();
        Dispatcher.UIThread.RunJobs();
        return manager.SshKeys.Single(key => key.AbsoluteFilePath == path);
    }

    private async Task PressAsync(MainWindow window, Button button, int expectedMessages)
    {
        await WaitAsync(() => button.IsEffectivelyEnabled);
        button.Focus(NavigationMethod.Tab).ShouldBeTrue();
        window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
        await WaitAsync(() => _messages.Count >= expectedMessages);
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
