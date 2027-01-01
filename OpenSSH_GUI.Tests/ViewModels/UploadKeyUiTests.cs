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
using OpenSSH_GUI.Services;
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
        services.AddSingleton<ActivityLog>();
        services.AddTransient<KeyActions>();
        services.AddSingleton(Application.Current!);
        services.AddSingleton<IConfiguration>(new ConfigurationBuilder().AddSshConfig(LocalPath(".ssh", "config"), true, false).Build());
        services.AddSingleton(prompt);
        services.AddSingleton<IKnownHostKeyStore>(new KnownHostKeyStore(NullLogger<KnownHostKeyStore>.Instance, LocalPath(".ssh", "known_hosts")));
        services.AddSingleton(Substitute.For<IDialogHost>());
        services.AddSingleton(Substitute.For<IGitConfigService>());
        services.AddSingleton(Substitute.For<ISshdConfigService>());
        services.AddSingleton(Substitute.For<ISmartcardService>());
        services.AddSingleton(Substitute.For<IDirectoryCrawler>());
        services.AddSingleton(Substitute.For<IMutableConfiguration<ApplicationConfiguration>>());
        services.AddSingleton(Substitute.For<IKeyFileBackupService>());
        services.AddSingleton(Substitute.For<IFileOwnershipService>());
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
            .Single(button => button.Name == "PublicKeyButton" && ReferenceEquals(button.DataContext, login));
        var upload = button.Flyout.ShouldBeOfType<MenuFlyout>().Items.OfType<MenuItem>().Single(item => item.Name == "UploadPublicKeyItem");
        ExpectUpload(StringsAndTexts.MainWindowPublicKeyNotConnected);

        var service = _services.GetRequiredService<ServerConnectionService>();
        await ConnectAsync();

        _answer = MessageBoxResult.No;
        await UploadAsync(1);
        _messages.ShouldBe([string.Format(StringsAndTexts.MainWindowUploadKeyQuestion, "id_login", $"{Environment.UserName}@127.0.0.1")]);
        File.Exists(RemotePath(".ssh", "authorized_keys")).ShouldBeFalse();

        _answer = MessageBoxResult.Yes;
        await UploadAsync(3);
        _messages[^1].ShouldBe($"{StringsAndTexts.MainWindowUploadKeyAdded} {StringsAndTexts.MainWindowUploadKeyLoginSucceeded}");
        var publicKey = (await File.ReadAllTextAsync($"{login.AbsoluteFilePath}.pub", Token)).Trim();
        (await File.ReadAllTextAsync(RemotePath(".ssh", "authorized_keys"), Token)).ShouldBe($"{publicKey}\n");

        ExpectUpload(StringsAndTexts.MainWindowUploadKeyOnServer);

        // The key is known again after a new connection, and it can be uploaded again after it was removed from the server.
        await service.CloseConnectionAsync(Token);
        await ConnectAsync();
        ExpectUpload(StringsAndTexts.MainWindowUploadKeyOnServer);
        var authorizedKeys = await service.ServerConnection!.GetAuthorizedKeysFromServerAsync(Token);
        authorizedKeys.AuthorizedKeys.ShouldHaveSingleItem().MarkedForDeletion = true;
        await service.ServerConnection!.WriteAuthorizedKeysChangesToServerAsync(authorizedKeys, Token);
        ExpectUpload(null);

        // Another program adds the key.
        await File.WriteAllTextAsync(RemotePath(".ssh", "authorized_keys"), $"{publicKey}\n", Token);
        window.Activate();
        await WaitAsync(() => service.ServerConnection.AuthorizedKeyBlobs is { Count: > 0 });
        ExpectUpload(StringsAndTexts.MainWindowUploadKeyOnServer);

        // The history names a connection that the user did not close.
        var activities = window.ViewModel!.Activities;
        activities.Entries.ShouldNotContain(entry => entry.State == ActivityState.Failed);
        _server.Kill();
        await WaitAsync(() => activities.Current is { State: ActivityState.Failed });
        activities.Current!.Text.ShouldBe(string.Format(StringsAndTexts.ActivityConnectionLost, $"{Environment.UserName}@127.0.0.1"));
        ExpectUpload(StringsAndTexts.MainWindowPublicKeyNotConnected);
        window.Close();

        async Task ConnectAsync()
        {
            (await service.EstablishConnection(new KeyConnectionCredentials(_server.Address, Environment.UserName, login), Token)).ShouldBeTrue();
            Dispatcher.UIThread.RunJobs();
        }

        async Task UploadAsync(int expectedMessages)
        {
            OpenMenu();
            upload.IsEffectivelyEnabled.ShouldBeTrue();
            upload.Command!.Execute(upload.CommandParameter);
            await WaitAsync(() => _messages.Count >= expectedMessages);
            button.Flyout.Hide();
            Dispatcher.UIThread.RunJobs();
        }

        // The entries only know their state while the menu is open.
        void OpenMenu()
        {
            button.Focus(NavigationMethod.Tab).ShouldBeTrue();
            window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
            Dispatcher.UIThread.RunJobs();
        }

        void ExpectUpload(string? reasonWhyDisabled)
        {
            OpenMenu();
            upload.IsEffectivelyEnabled.ShouldBe(reasonWhyDisabled is null);
            ToolTip.GetServiceEnabled(upload).ShouldBe(reasonWhyDisabled is not null);
            if (reasonWhyDisabled is not null)
            {
                ToolTip.SetIsOpen(upload, true);
                Dispatcher.UIThread.RunJobs();
                ((Control)ToolTip.GetTip(upload)!).GetVisualDescendants().OfType<Label>().Where(label => label.IsEffectivelyVisible)
                    .Select(label => label.Content).ShouldBe([reasonWhyDisabled]);
                ToolTip.SetIsOpen(upload, false);
            }

            button.Flyout.Hide();
            Dispatcher.UIThread.RunJobs();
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
