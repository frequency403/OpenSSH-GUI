using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using OpenSSH_GUI.Core.Configuration;
using OpenSSH_GUI.Core.Extensions;
using OpenSSH_GUI.Core.Interfaces;
using OpenSSH_GUI.Core.Interfaces.Hosts;
using OpenSSH_GUI.Core.Lib.Git;
using OpenSSH_GUI.Core.Lib.HostKeys;
using OpenSSH_GUI.Core.Lib.Keys;
using OpenSSH_GUI.Core.Lib.Misc;
using OpenSSH_GUI.Core.Lib.ServerKeys;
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

/// <summary>Replaces a key on several <c>sshd</c> processes through the buttons of the real window.</summary>
[Collection(HomeDirectoryCollection.Name)]
[Trait("Category", "UI")]
public sealed class KeyRotationWindowUiTests : IDisposable
{
    private static readonly string HomeVariable = OperatingSystem.IsWindows() ? "USERPROFILE" : "HOME";
    private readonly IDialogHost _dialogHost = Substitute.For<IDialogHost>();
    private readonly DirectoryInfo _directory = Directory.CreateTempSubdirectory("osg-");
    private readonly IMessageBoxProvider _messageBoxes = Substitute.For<IMessageBoxProvider>();
    private readonly string? _originalHome = Environment.GetEnvironmentVariable(HomeVariable);
    private readonly IHostKeyTrustPrompt _prompt = Substitute.For<IHostKeyTrustPrompt>();
    private readonly List<string> _questions = [];
    private readonly Dictionary<string, SshTestServer> _servers = [];
    private readonly ServiceProvider _services;
    private readonly ApplicationConfiguration _settings;

    public KeyRotationWindowUiTests()
    {
        Environment.SetEnvironmentVariable(HomeVariable, _directory.FullName);
        _directory.CreateSubdirectory(".ssh");
        var defaults = ApplicationConfiguration.Default;
        _settings = new ApplicationConfiguration
        {
            LookupPaths = [GetPath(".ssh")], PreferredTheme = defaults.PreferredTheme, LogLevel = defaults.LogLevel, FontSize = defaults.FontSize,
            LoggerConfiguration = defaults.LoggerConfiguration, GitHosts = []
        };
        var configuration = Substitute.For<IMutableConfiguration<ApplicationConfiguration>>();
        configuration.Current.Returns(_settings);
        configuration.ExecuteConfigurationUpdateAsync(Arg.Do<Action<ApplicationConfiguration>>(update => update(_settings)), Arg.Any<CancellationToken>()).Returns(Task.CompletedTask);
        _prompt.ConfirmUnknownHostKeyAsync(Arg.Any<HostKeyInfo>(), Arg.Any<IReadOnlyList<string>>()).Returns(true);
        _messageBoxes.ConfirmRemovalAsync(Arg.Any<string>(), Arg.Do<string>(_questions.Add)).Returns(true);

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<ActivityLog>();
        services.AddTransient<KeyActions>();
        services.AddSingleton(Application.Current!);
        services.AddSingleton<IConfiguration>(new ConfigurationBuilder().AddSshConfig(GetPath(".ssh", "config"), true, false).Build());
        services.AddSingleton(_prompt);
        services.AddSingleton<IKnownHostKeyStore>(new KnownHostKeyStore(NullLogger<KnownHostKeyStore>.Instance, GetPath(".ssh", "known_hosts")));
        services.AddSingleton(_messageBoxes);
        services.AddSingleton(_dialogHost);
        services.AddSingleton(configuration);
        var monitor = Substitute.For<IOptionsMonitor<ApplicationConfiguration>>();
        monitor.CurrentValue.Returns(_settings);
        services.AddSingleton(monitor);
        services.AddSingleton(Substitute.For<IDirectoryCrawler>());
        services.AddSingleton(Substitute.For<IKeyFileBackupService>());
        services.AddSingleton(Substitute.For<IFileOwnershipService>());
        services.AddSingleton(Substitute.For<ISshAgentService>());
        services.AddSingleton(Substitute.For<ISecurityKeyService>());
        services.AddSingleton<IKeyFileWriterService, KeyFileWriterService>();
        services.AddSingleton<ISshKeyGenerator, SshKeyGenerator>();
        services.AddSingleton<ISshKeyFactory, SshKeyFactory>();
        services.AddSingleton<ITextConfigFileService, TextConfigFileService>();
        services.AddSingleton<IServerKeyStore>(provider => new ServerKeyStore(
            NullLogger<ServerKeyStore>.Instance, provider.GetRequiredService<IKeyFileWriterService>(), GetPath("server-keys.json")));
        services.AddSingleton<IHealthCheckService, HealthCheckService>();
        services.AddSingleton<SshConfigHosts>();
        services.AddSingleton<ServerConnectionService>();
        services.AddSingleton<SshKeyManager>();
        services.AddTransient<SshKeyFile>();
        services.RegisterViewWithViewModel<KeyRotationWindow, KeyRotationViewModel>();
        services.RegisterViewWithViewModel<AddKeyWindow, AddKeyWindowViewModel>();
        _services = services.BuildServiceProvider();
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;
    private IServerKeyStore Store => _services.GetRequiredService<IServerKeyStore>();

    public void Dispose()
    {
        _services.Dispose();
        foreach (var server in _servers.Values) server.Dispose();
        Environment.SetEnvironmentVariable(HomeVariable, _originalHome);
        _directory.Delete(true);
    }

    /// <summary>One server is off and comes back later. Until then it keeps the old key, and the replacement continues where it stopped.</summary>
    [AvaloniaFact]
    public async Task Replace_OneServerIsOff_ContinuesInANewWindow()
    {
        SshTestServer.SkipIfMissing();
        var (oldKey, newKey) = (await CreateKeyAsync("id_old"), await CreateKeyAsync("id_new"));
        foreach (var name in (string[])["a", "b", "c"]) await StartServerAsync(name, oldKey);
        await RememberServersAsync(oldKey, "a", "b", "c");
        _servers["b"].Dispose();
        var window = await ShowAsync(oldKey);
        var viewModel = window.ViewModel!;
        window.GetControl<Button>("DistributeButton").IsEffectivelyEnabled.ShouldBeFalse();
        viewModel.NewKey = newKey;
        Dispatcher.UIThread.RunJobs();

        await PressAsync(window, "DistributeButton");

        viewModel.Servers.Select(server => server.State).ShouldBe([KeyRotationState.Verified, KeyRotationState.Failed, KeyRotationState.Verified]);
        foreach (var name in (string[])["a", "c"]) ReadKeys(name).ShouldBe([oldKey.AuthorizedKey.Line, newKey.AuthorizedKey.Line]);
        _questions.ShouldBeEmpty();
        viewModel.Servers[2].IsSelected = false;
        Dispatcher.UIThread.RunJobs();

        await PressAsync(window, "RemoveButton");

        var question = _questions.ShouldHaveSingleItem();
        question.IndexOf(viewModel.Servers[0].Address, StringComparison.Ordinal).ShouldBeLessThan(question.IndexOf(viewModel.Servers[1].Address, StringComparison.Ordinal));
        question.ShouldContain(viewModel.Servers[2].Address);
        viewModel.Servers.Select(server => server.State).ShouldBe([KeyRotationState.Replaced, KeyRotationState.Failed, KeyRotationState.Verified]);
        ReadKeys("a").ShouldBe([newKey.AuthorizedKey.Line]);
        ReadKeys("b").ShouldBe([oldKey.AuthorizedKey.Line]);
        ReadKeys("c").ShouldBe([oldKey.AuthorizedKey.Line, newKey.AuthorizedKey.Line]);
        viewModel.CanTakeOverName.ShouldBeFalse();
        window.Close();
        _settings.KeyReplacements.ShouldBe(new Dictionary<string, string> { [oldKey.Fingerprint] = newKey.Fingerprint });

        // b is back, but on another port, so the record leads nowhere. The user connects to the new address and forgets the old one.
        var outdated = (await Store.GetAllAsync(Token)).Single(record => record.Contains(oldKey.Fingerprint) && !record.Contains(newKey.Fingerprint));
        await Store.RemoveAsync(outdated, Token);
        await StartServerAsync("b", oldKey);
        await RememberServersAsync(oldKey, "b");
        window = await ShowAsync(oldKey);
        viewModel = window.ViewModel!;
        viewModel.NewKey.ShouldBe(newKey);
        viewModel.Servers.Count.ShouldBe(2);

        await PressAsync(window, "DistributeButton");
        await PressAsync(window, "RemoveButton");

        viewModel.Servers.ShouldAllBe(server => server.State == KeyRotationState.Replaced);
        foreach (var name in _servers.Keys) ReadKeys(name).ShouldBe([newKey.AuthorizedKey.Line]);
        _settings.KeyReplacements.ShouldBeEmpty();
        File.Exists(oldKey.AbsoluteFilePath).ShouldBeTrue();
        window.GetVisualDescendants().OfType<Button>().Where(button => button.IsEffectivelyVisible && button.TemplatedParent is null && string.IsNullOrEmpty(AutomationProperties.GetName(button))).ShouldBeEmpty();
        window.Close();
    }

    [AvaloniaFact]
    public async Task Distribute_ServerDoesNotAcceptTheNewKey_KeepsTheOldOne()
    {
        SshTestServer.SkipIfMissing();
        var (oldKey, newKey) = (await CreateKeyAsync("id_old"), await CreateKeyAsync("id_new"));
        // The server reads the old key from a file that the application does not change.
        await StartServerAsync("a", oldKey, $"{oldKey.AbsoluteFilePath}.pub");
        await File.WriteAllTextAsync(KeysPath("a"), $"{oldKey.AuthorizedKey.Line}\n", Token);
        await RememberServersAsync(oldKey, "a");
        var window = await ShowAsync(oldKey);
        window.ViewModel!.NewKey = newKey;
        Dispatcher.UIThread.RunJobs();

        await PressAsync(window, "DistributeButton");

        window.ViewModel.Servers.ShouldHaveSingleItem().State.ShouldBe(KeyRotationState.Failed);
        window.GetControl<Button>("RemoveButton").IsEffectivelyEnabled.ShouldBeFalse();
        ReadKeys("a").ShouldContain(oldKey.AuthorizedKey.Line);
        window.Close();
    }

    /// <summary>The question about the unknown host key holds the first server, so that the cancellation always hits it.</summary>
    [AvaloniaFact]
    public async Task Distribute_Cancelled_LeavesTheOtherServersAlone()
    {
        SshTestServer.SkipIfMissing();
        var (oldKey, newKey) = (await CreateKeyAsync("id_old"), await CreateKeyAsync("id_new"));
        await StartServerAsync("a", oldKey);
        await StartServerAsync("b", oldKey);
        await RememberServersAsync(oldKey, "a", "b");
        File.Delete(GetPath(".ssh", "known_hosts"));
        var answer = new TaskCompletionSource<bool>();
        var asked = false;
        _prompt.ConfirmUnknownHostKeyAsync(Arg.Any<HostKeyInfo>(), Arg.Any<IReadOnlyList<string>>()).Returns(_ =>
        {
            asked = true;
            return answer.Task;
        });
        var window = await ShowAsync(oldKey);
        var viewModel = window.ViewModel!;
        viewModel.NewKey = newKey;
        Dispatcher.UIThread.RunJobs();
        Press(window, "DistributeButton");
        await WaitAsync(() => asked);

        Press(window, "CancelButton");
        answer.SetResult(true);
        await WaitAsync(() => !viewModel.IsBusy);

        viewModel.Servers.ShouldAllBe(server => server.State == KeyRotationState.Pending);
        foreach (var name in _servers.Keys) ReadKeys(name).ShouldBe([oldKey.AuthorizedKey.Line]);
        window.Close();
    }

    /// <summary>The website is changed by hand, so only the login tells how far the user is.</summary>
    [AvaloniaFact]
    public async Task GitHost_CheckFollowsTheChangesOfTheUser()
    {
        SshTestServer.SkipIfMissing();
        var (oldKey, newKey) = (await CreateKeyAsync("id_old"), await CreateKeyAsync("id_new"));
        await StartServerAsync("git", oldKey);
        var port = int.Parse(_servers["git"].Address.Split(':')[1]);
        _settings.GitHosts = [new GitHost("Forge", "127.0.0.1", new Uri("https://git.example.com/keys"), User: Environment.UserName, Port: port)];
        var now = DateTimeOffset.Now;
        await Store.SaveLoginTestAsync(new ServerKeyRecord("127.0.0.1", port, Environment.UserName, now, [new ServerKey(oldKey.Fingerprint, "ED25519", "old", now)], true), true, Token);
        var window = await ShowAsync(oldKey);
        var viewModel = window.ViewModel!;
        viewModel.Servers.ShouldBeEmpty();
        viewModel.NewKey = newKey;
        Dispatcher.UIThread.RunJobs();

        await PressAsync(window, "CheckButton");
        viewModel.GitHosts.ShouldHaveSingleItem().State.ShouldBe(KeyRotationState.Failed);

        await File.AppendAllTextAsync(KeysPath("git"), $"{newKey.AuthorizedKey.Line}\n", Token);
        await PressAsync(window, "CheckButton");
        viewModel.GitHosts[0].State.ShouldBe(KeyRotationState.Verified);

        await File.WriteAllTextAsync(KeysPath("git"), $"{newKey.AuthorizedKey.Line}\n", Token);
        await PressAsync(window, "CheckButton");
        viewModel.GitHosts[0].State.ShouldBe(KeyRotationState.Replaced);
        window.Close();
    }

    /// <summary>After the last server, <c>ssh</c> has to find the new key where the old one was.</summary>
    [AvaloniaFact]
    public async Task TakeOverName_SwapsTheFilesAndKeepsTheOldKey()
    {
        SshTestServer.SkipIfMissing();
        var (oldKey, newKey) = (await CreateKeyAsync("id_old"), await CreateKeyAsync("id_new"));
        var (oldContent, newContent) = (await File.ReadAllTextAsync(oldKey.AbsoluteFilePath!, Token), await File.ReadAllTextAsync(newKey.AbsoluteFilePath!, Token));
        await StartServerAsync("a", oldKey);
        await RememberServersAsync(oldKey, "a");
        await File.WriteAllTextAsync(GetPath(".ssh", "config"), $"Host a\n  IdentityFile {oldKey.AbsoluteFilePath}\n", Token);
        _messageBoxes.ShowMessageBoxAsync(default!, default!, default, default).ReturnsForAnyArgs(MessageBoxResult.Yes);
        var window = await ShowAsync(oldKey);
        window.ViewModel!.ConfigLines.ShouldHaveSingleItem().Entry.Line.ShouldBe(2);
        window.ViewModel.NewKey = newKey;
        Dispatcher.UIThread.RunJobs();
        await PressAsync(window, "DistributeButton");
        await PressAsync(window, "RemoveButton");

        await PressAsync(window, "TakeOverNameButton");
        await WaitAsync(() => !window.ViewModel.CanTakeOverName);

        (await File.ReadAllTextAsync(GetPath(".ssh", "id_old"), Token)).ShouldBe(newContent);
        (await File.ReadAllTextAsync(GetPath(".ssh", "id_old_old"), Token)).ShouldBe(oldContent);
        File.Exists(GetPath(".ssh", "id_new")).ShouldBeFalse();
        // The path in the SSH config leads to the new key now.
        window.ViewModel.ConfigLines.ShouldBeEmpty();
        window.Close();
    }

    [AvaloniaFact]
    public async Task CreateKey_SuggestsAFreeNameAndSelectsTheNewKey()
    {
        var oldKey = await CreateKeyAsync("id_ed25519");
        string? name = null;
        string? comment = null;
        _dialogHost.ShowDialog(Arg.Any<AddKeyWindow>()).Returns(async call =>
        {
            var viewModel = call.Arg<AddKeyWindow>()!.ViewModel!;
            (name, comment) = (viewModel.KeyName, viewModel.Comment);
            await CreateKeyAsync(viewModel.KeyName);
        });
        var window = await ShowAsync(oldKey);

        Press(window, "CreateKeyButton");

        await WaitAsync(() => window.ViewModel!.NewKey is not null);
        window.ViewModel!.NewKey!.FileName.ShouldBe("id_ed25519_new");
        name.ShouldBe("id_ed25519_new");
        comment.ShouldBe(oldKey.Comment);
        window.Close();
    }

    private string GetPath(params string[] parts) => Path.Combine([_directory.FullName, ..parts]);

    private string KeysPath(string server) => GetPath("servers", server, "home", ".ssh", "authorized_keys");

    private string[] ReadKeys(string server) => File.ReadAllLines(KeysPath(server));

    private async Task<SshKeyFile> CreateKeyAsync(string name)
    {
        var manager = _services.GetRequiredService<SshKeyManager>();
        var path = GetPath(".ssh", name);
        (await manager.GenerateNewKey(path, new SshKeyGenerateInfo(SshKeyType.ED25519) { Comment = $"{name} key" })).ThrowIfFailure();
        Dispatcher.UIThread.RunJobs();
        return manager.SshKeys.Single(key => key.AbsoluteFilePath == path);
    }

    /// <summary>Starts a server that has the key. Starting it again keeps its files.</summary>
    private async Task StartServerAsync(string name, SshKeyFile key, string? authorizedKeysFile = null)
    {
        var directory = _directory.CreateSubdirectory(Path.Combine("servers", name));
        directory.CreateSubdirectory(Path.Combine("home", ".ssh"));
        var hostKey = Path.Combine(directory.FullName, "host");
        if (!File.Exists(hostKey))
        {
            SshKey.Generate(hostKey, FileMode.CreateNew, new SshKeyGenerateInfo(SshKeyType.ED25519));
            KeyFilePermissions.RestrictToOwner(hostKey);
            await File.WriteAllTextAsync(KeysPath(name), $"{key.AuthorizedKey.Line}\n", Token);
        }

        _servers[name] = await SshTestServer.StartAsync(directory, hostKey, authorizedKeysFile ?? KeysPath(name));
    }

    /// <summary>Connects once, like the user did in the past. The names in the SSH config give the servers a fixed order.</summary>
    private async Task RememberServersAsync(SshKeyFile key, params string[] names)
    {
        var service = _services.GetRequiredService<ServerConnectionService>();
        foreach (var name in names)
        {
            (await service.EstablishConnection(new KeyConnectionCredentials(_servers[name].Address, Environment.UserName, key), Token)).ShouldBeTrue();
            await service.ServerConnection!.GetAuthorizedKeysFromServerAsync(Token);
            await service.CloseConnectionAsync(Token);
        }
    }

    private async Task<KeyRotationWindow> ShowAsync(SshKeyFile key)
    {
        var configuration = (IConfigurationRoot)_services.GetRequiredService<IConfiguration>();
        if (!File.Exists(GetPath(".ssh", "config")))
            await File.WriteAllTextAsync(
                GetPath(".ssh", "config"), string.Concat(_servers.Select(server => $"Host {server.Key}\n  HostName 127.0.0.1\n  Port {server.Value.Address.Split(':')[1]}\n")), Token);
        configuration.Reload();
        var window = await _services.ResolveViewAsync<KeyRotationWindow, KeyRotationViewModel, SshKeyFile>(key, token: Token);
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return window;
    }

    private static async Task PressAsync(KeyRotationWindow window, string button)
    {
        Press(window, button);
        await WaitAsync(() => !window.ViewModel!.IsBusy);
    }

    private static void Press(Window window, string name)
    {
        var button = window.GetVisualDescendants().OfType<Button>().Single(button => button.Name == name);
        button.BringIntoView();
        button.Focus(NavigationMethod.Tab).ShouldBeTrue();
        window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
        Dispatcher.UIThread.RunJobs();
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
