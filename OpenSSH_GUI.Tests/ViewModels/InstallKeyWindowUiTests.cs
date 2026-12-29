using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using OpenSSH_GUI.Core.Extensions;
using OpenSSH_GUI.Core.Interfaces;
using OpenSSH_GUI.Core.Interfaces.Hosts;
using OpenSSH_GUI.Core.Lib.HostKeys;
using OpenSSH_GUI.Core.Lib.Keys;
using OpenSSH_GUI.Core.Services;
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

/// <summary>Sets up a key on an <c>sshd</c> process and saves the server in the SSH config.</summary>
[Collection(HomeDirectoryCollection.Name)]
[Trait("Category", "UI")]
public sealed class InstallKeyWindowUiTests : IDisposable
{
    private static readonly string HomeVariable = OperatingSystem.IsWindows() ? "USERPROFILE" : "HOME";
    private readonly DirectoryInfo _directory = Directory.CreateTempSubdirectory("osg-");
    private readonly string? _originalHome = Environment.GetEnvironmentVariable(HomeVariable);
    private readonly ServiceProvider _services;
    private SshTestServer? _server;

    public InstallKeyWindowUiTests()
    {
        Environment.SetEnvironmentVariable(HomeVariable, LocalPath());
        Directory.CreateDirectory(LocalPath(".ssh"));
        Directory.CreateDirectory(RemotePath(".ssh"));
        var prompt = Substitute.For<IHostKeyTrustPrompt>();
        prompt.ConfirmUnknownHostKeyAsync(Arg.Any<HostKeyInfo>(), Arg.Any<IReadOnlyList<string>>()).Returns(true);
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(Application.Current!);
        services.AddSingleton<IConfiguration>(new ConfigurationBuilder().AddSshConfig(LocalPath(".ssh", "config"), true, false).Build());
        services.AddSingleton(prompt);
        services.AddSingleton<IKnownHostKeyStore>(new KnownHostKeyStore(NullLogger<KnownHostKeyStore>.Instance, LocalPath(".ssh", "known_hosts")));
        services.AddSingleton(Substitute.For<IDialogHost>());
        services.AddSingleton(Substitute.For<IDirectoryCrawler>());
        services.AddSingleton(Substitute.For<IKeyFileBackupService>());
        services.AddSingleton<ServerConnectionService>();
        services.AddSingleton<ISshKeyFactory, SshKeyFactory>();
        services.AddSingleton<IKeyFileWriterService, KeyFileWriterService>();
        services.AddSingleton<ISshKeyGenerator, SshKeyGenerator>();
        services.AddSingleton<ITextConfigFileService, TextConfigFileService>();
        services.AddSingleton<SshKeyManager>();
        services.AddTransient<SshKeyFile>();
        services.RegisterViewWithViewModel<InstallKeyWindow, InstallKeyWindowViewModel>();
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
    public async Task Enter_SetsUpTheKeyAndThenSavesTheServer()
    {
        SshTestServer.SkipIfMissing();
        await CreateKeyAsync(Path.Combine(_directory.FullName, "host"));
        await CreateKeyAsync(LocalPath(".ssh", "id_login"));
        var key = await CreateKeyAsync(LocalPath(".ssh", "id_new"));
        _server = await SshTestServer.StartAsync(
            _directory, Path.Combine(_directory.FullName, "host"), $"{LocalPath(".ssh", "id_login")}.pub {RemotePath(".ssh", "authorized_keys")}");
        var window = await ShowAsync(key);
        window.ViewModel!.HostName = _server.Address;
        window.ViewModel.UseKeys = true;

        await PressEnterAsync(window, () => window.ViewModel.CanSaveHost || window.ViewModel.ErrorText.Length > 0);

        window.ViewModel.ErrorText.ShouldBeEmpty();
        window.ViewModel.ResultText.ShouldBe($"{StringsAndTexts.InstallKeyWindowAdded} {StringsAndTexts.InstallKeyWindowLoginSucceeded}");
        var publicKey = (await File.ReadAllTextAsync($"{LocalPath(".ssh", "id_new")}.pub", Token)).Trim();
        (await File.ReadAllTextAsync(RemotePath(".ssh", "authorized_keys"), Token)).ShouldBe($"{publicKey}\n");

        window.ViewModel.Alias = "web";
        await PressEnterAsync(window, () => !window.ViewModel.CanSaveHost || window.ViewModel.ErrorText.Length > 0);

        window.ViewModel.ErrorText.ShouldBeEmpty();
        (await File.ReadAllTextAsync(LocalPath(".ssh", "config"), Token)).ShouldBe(
            $"Host web\n    HostName 127.0.0.1\n    User {Environment.UserName}\n    Port {_server.Address.Split(':')[1]}\n    IdentityFile ~/.ssh/id_new\n");
        window.Close();
    }

    [AvaloniaFact]
    public async Task Enter_WithoutPassword_ShowsWhatIsMissing()
    {
        var window = await ShowAsync(await CreateKeyAsync(LocalPath(".ssh", "id_new")));
        window.ViewModel!.HostName = "example.com";

        await PressEnterAsync(window, () => window.ViewModel.ErrorText.Length > 0);

        window.ViewModel.ErrorText.ShouldBe(StringsAndTexts.ConnectToServerValidationError);
        window.ViewModel.CanSaveHost.ShouldBeFalse();
        window.Close();
    }

    [AvaloniaFact]
    public async Task ButtonsAndFields_HaveANameForScreenReaders() =>
        KeyFileEditorsUiTests.ControlsWithoutName(await ShowAsync(await CreateKeyAsync(LocalPath(".ssh", "id_new")))).ShouldBeEmpty();

    private string LocalPath(params string[] parts) => Path.Combine([_directory.FullName, "local", ..parts]);
    private string RemotePath(params string[] parts) => Path.Combine([_directory.FullName, "home", ..parts]);

    private async Task<SshKeyFile> CreateKeyAsync(string path)
    {
        var manager = _services.GetRequiredService<SshKeyManager>();
        (await manager.GenerateNewKey(path, new SshKeyGenerateInfo(SshKeyType.ED25519))).ThrowIfFailure();
        Dispatcher.UIThread.RunJobs();
        return manager.SshKeys.Single(key => key.AbsoluteFilePath == path);
    }

    private async Task<InstallKeyWindow> ShowAsync(SshKeyFile key)
    {
        var window = await _services.ResolveViewAsync<InstallKeyWindow, InstallKeyWindowViewModel, SshKeyFile>(key, token: Token);
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return window;
    }

    private static async Task PressEnterAsync(InstallKeyWindow window, Func<bool> isDone)
    {
        window.GetVisualDescendants().OfType<TextBox>().Single(box => box.Name == "HostNameTextBox").Focus();
        window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
        for (var i = 0; i < 1200 && !isDone(); i++)
        {
            await Task.Delay(25, Token);
            Dispatcher.UIThread.RunJobs();
        }
    }
}
