using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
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
using OpenSSH_GUI.Core.Services;
using OpenSSH_GUI.Dialogs.Interfaces;
using OpenSSH_GUI.Resources;
using OpenSSH_GUI.Services;
using OpenSSH_GUI.SshConfig.Extensions;
using OpenSSH_GUI.SshConfig.Models;
using OpenSSH_GUI.Tests.Core.Services;
using OpenSSH_GUI.Tests.Headless;
using OpenSSH_GUI.ViewModels;
using OpenSSH_GUI.Views;
using Renci.SshNet;
using Shouldly;
using SshNet.Keygen;
using SshNet.Keygen.Extensions;
using Xunit;

namespace OpenSSH_GUI.Tests.ViewModels;

/// <summary>Connects from the window to an <c>sshd</c> process behind a second one, as the SSH config describes it.</summary>
[Collection(HomeDirectoryCollection.Name)]
[Trait("Category", "UI")]
public sealed class ConnectToServerUiTests : IDisposable
{
    private static readonly string HomeVariable = OperatingSystem.IsWindows() ? "USERPROFILE" : "HOME";
    private readonly DirectoryInfo _directory = Directory.CreateTempSubdirectory("osg-");
    private readonly string? _originalHome = Environment.GetEnvironmentVariable(HomeVariable);
    private SshTestServer? _jumpServer;
    private SshTestServer? _server;
    private ServiceProvider? _services;

    public ConnectToServerUiTests()
    {
        Environment.SetEnvironmentVariable(HomeVariable, _directory.FullName);
        _directory.CreateSubdirectory(".ssh");
        _directory.CreateSubdirectory("home");
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public void Dispose()
    {
        _services?.Dispose();
        _server?.Dispose();
        _jumpServer?.Dispose();
        Environment.SetEnvironmentVariable(HomeVariable, _originalHome);
        _directory.Delete(true);
    }

    [AvaloniaFact]
    public async Task HostWithProxyJump_SelectedOrEntered_ConnectsThroughTheJumpHostAndCloses()
    {
        SshTestServer.SkipIfMissing();
        CreateKey("host");
        CreateKey("jump_host");
        var login = GetPath(".ssh", "id_login");
        _server = await SshTestServer.StartAsync(_directory, GetPath("host"), $"{login}.pub");
        _jumpServer = await SshTestServer.StartAsync(_directory.CreateSubdirectory("jump"), GetPath("jump_host"), $"{login}.pub");
        var port = _server.Address.Split(':')[1];
        var jumpPort = _jumpServer.Address.Split(':')[1];
        await File.WriteAllTextAsync(
            GetPath(".ssh", "config"),
            $"""
             Host target
                 HostName localhost
                 Port {port}
             Host bastion
                 HostName 127.0.0.1
                 Port {jumpPort}
             Host target localhost
                 ProxyJump bastion
             """, Token);
        _services = CreateServices();
        (await _services.GetRequiredService<SshKeyManager>().GenerateNewKey(login, new SshKeyGenerateInfo(SshKeyType.ED25519))).ThrowIfFailure();
        var service = _services.GetRequiredService<ServerConnectionService>();
        var window = await ShowAsync();

        var hosts = window.GetControl<ComboBox>("SelectConnectionFromConfig");
        hosts.SelectedItem = hosts.Items.OfType<SshHostSettings>().Single(host => host.HostName == "localhost");
        await WaitAsync(() => !window.IsVisible);
        CheckConnection();

        await service.CloseConnectionAsync(Token);
        window = await ShowAsync();
        var viewModel = window.ViewModel!;
        viewModel.HostName = $"localhost:{port}";
        viewModel.Username = Environment.UserName;
        viewModel.AuthWithPublicKey = true;
        viewModel.AuthWithAllKeys = true;
        Dispatcher.UIThread.RunJobs();
        window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
        await WaitAsync(() => !window.IsVisible);
        CheckConnection();

        (await File.ReadAllLinesAsync(GetPath(".ssh", "known_hosts"), Token)).Select(line => line.Split(' ')[0])
            .ShouldBe([$"[127.0.0.1]:{jumpPort}", $"[localhost]:{port}"]);
        return;

        void CheckConnection()
        {
            service.IsConnected.ShouldBeTrue();
            window.ViewModel!.Progress.ShouldBe(string.Format(
                StringsAndTexts.ConnectToServerConnectingWithJumpHosts, $"{Environment.UserName}@localhost:{port}", "127.0.0.1"));
        }
    }

    [AvaloniaFact]
    public async Task ServerDoesNotAnswer_CancelEndsTheAttempt()
    {
        // Accepts the connection, but never sends the greeting of an SSH server.
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        _services = CreateServices();
        var service = _services.GetRequiredService<ServerConnectionService>();
        var window = await ShowAsync();
        var viewModel = window.ViewModel!;
        viewModel.HostName = $"127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}";
        viewModel.Username = "me";
        viewModel.Password = "secret";
        Dispatcher.UIThread.RunJobs();

        window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
        await WaitAsync(() => window.GetControl<Border>("ConnectingRow").IsEffectivelyVisible);
        window.IsVisible.ShouldBeTrue();
        window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);

        await WaitAsync(() => !window.IsVisible && !viewModel.IsConnecting);
        service.IsConnected.ShouldBeFalse();
    }

    /// <summary>The key of a smart card is not in the key list, so the login needs no key file.</summary>
    [AvaloniaFact]
    public async Task KeyOnlyInTheAgent_ConnectsWithTheSwitchForTheAgent()
    {
        SshTestServer.SkipIfMissing();
        CreateKey("host");
        CreateKey("card");
        _server = await SshTestServer.StartAsync(_directory, GetPath("host"), GetPath("card.pub"));
        var socket = GetPath("a");
        using var process = Process.Start(new ProcessStartInfo("ssh-agent", ["-D", "-a", socket]) { RedirectStandardOutput = true })!;
        try
        {
            await WaitAsync(() => File.Exists(socket));
            var agent = new SshAgentService(NullLogger<SshAgentService>.Instance, socket);
            using var key = new PrivateKeyFile(GetPath("card"));
            await agent.AddAsync(key, Token);
            _services = CreateServices(agent);
            var window = await ShowAsync();
            var viewModel = window.ViewModel!;
            viewModel.HostName = _server.Address;
            viewModel.Username = Environment.UserName;
            viewModel.AuthWithPublicKey = true;
            viewModel.AuthWithAllKeys = true;
            Dispatcher.UIThread.RunJobs();

            var agentSwitch = window.GetControl<ToggleSwitch>("AgentSwitch");
            agentSwitch.IsEffectivelyVisible.ShouldBeTrue();
            agentSwitch.IsChecked = true;
            Dispatcher.UIThread.RunJobs();
            viewModel.AuthWithAllKeys.ShouldBeFalse();
            window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);

            await WaitAsync(() => !window.IsVisible);
            _services.GetRequiredService<ServerConnectionService>().IsConnected.ShouldBeTrue();
        }
        finally
        {
            process.Kill();
        }
    }

    /// <summary>Actions such as the upload of a key go to the server of the connection, so it has to be the one that the window showed.</summary>
    [AvaloniaFact]
    public async Task SecondHostSelectedWhileConnecting_ShownServerIsTheConnectedOne()
    {
        SshTestServer.SkipIfMissing();
        CreateKey("host");
        var login = GetPath(".ssh", "id_login");
        _server = await SshTestServer.StartAsync(_directory, GetPath("host"), $"{login}.pub");
        using var silent = new TcpListener(IPAddress.Loopback, 0);
        silent.Start();
        await File.WriteAllTextAsync(
            GetPath(".ssh", "config"),
            $"""
             Host slow
                 HostName 127.0.0.1
                 Port {((IPEndPoint)silent.LocalEndpoint).Port}
             Host fast
                 HostName localhost
                 Port {_server.Address.Split(':')[1]}
             """, Token);
        _services = CreateServices();
        (await _services.GetRequiredService<SshKeyManager>().GenerateNewKey(login, new SshKeyGenerateInfo(SshKeyType.ED25519))).ThrowIfFailure();
        var service = _services.GetRequiredService<ServerConnectionService>();
        var window = await ShowAsync();
        var hosts = window.GetControl<ComboBox>("SelectConnectionFromConfig");
        var viewModel = window.ViewModel!;

        hosts.SelectedItem = hosts.Items.OfType<SshHostSettings>().Single(host => host.HostName == "127.0.0.1");
        await WaitAsync(() => viewModel.IsConnecting);
        hosts.IsEffectivelyEnabled.ShouldBeFalse();
        hosts.SelectedItem = hosts.Items.OfType<SshHostSettings>().Single(host => host.HostName == "localhost");
        Dispatcher.UIThread.RunJobs();
        viewModel.HostName.ShouldStartWith("127.0.0.1:");

        window.Close();
        await WaitAsync(() => !viewModel.IsConnecting);
        window = await ShowAsync();
        hosts = window.GetControl<ComboBox>("SelectConnectionFromConfig");
        hosts.SelectedItem = hosts.Items.OfType<SshHostSettings>().Single(host => host.HostName == "localhost");
        await WaitAsync(() => !window.IsVisible);

        service.IsConnected.ShouldBeTrue();
        service.ServerConnection!.ConnectionString.ShouldBe($"{Environment.UserName}@localhost");
        window.ViewModel!.HostName.ShouldStartWith("localhost:");
    }

    private async Task<ConnectToServerWindow> ShowAsync()
    {
        var window = await _services!.ResolveViewAsync<ConnectToServerWindow, ConnectToServerViewModel>(token: Token);
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return window;
    }

    private ServiceProvider CreateServices(ISshAgentService? agent = null)
    {
        var prompt = Substitute.For<IHostKeyTrustPrompt>();
        prompt.ConfirmUnknownHostKeyAsync(Arg.Any<HostKeyInfo>(), Arg.Any<IReadOnlyList<string>>()).Returns(true);
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<ActivityLog>();
        services.AddTransient<KeyActions>();
        services.AddSingleton(Application.Current!);
        services.AddSingleton<IConfiguration>(new ConfigurationBuilder().AddSshConfig(GetPath(".ssh", "config"), true, false).Build());
        services.AddSingleton(prompt);
        services.AddSingleton<IKnownHostKeyStore>(new KnownHostKeyStore(NullLogger<KnownHostKeyStore>.Instance, GetPath(".ssh", "known_hosts")));
        services.AddSingleton(Substitute.For<IMessageBoxProvider>());
        services.AddSingleton(Substitute.For<IDialogHost>());
        services.AddSingleton(Substitute.For<IDirectoryCrawler>());
        services.AddSingleton(Substitute.For<IMutableConfiguration<ApplicationConfiguration>>());
        services.AddSingleton(Substitute.For<IKeyFileBackupService>());
        services.AddSingleton(Substitute.For<IFileOwnershipService>());
        services.AddSingleton<IKeyFileWriterService, KeyFileWriterService>();
        services.AddSingleton<ISshKeyGenerator, SshKeyGenerator>();
        services.AddSingleton<ISshKeyFactory, SshKeyFactory>();
        services.AddSingleton(Substitute.For<IServerKeyStore>());
        services.AddSingleton<SshConfigHosts>();
        services.AddSingleton<ServerConnectionService>();
        services.AddSingleton(agent ?? Substitute.For<ISshAgentService>());
        services.AddSingleton<SshKeyManager>();
        services.RegisterViewWithViewModel<ConnectToServerWindow, ConnectToServerViewModel>();
        return services.BuildServiceProvider();
    }

    private string GetPath(params string[] parts) => Path.Combine([_directory.FullName, ..parts]);

    private void CreateKey(string name)
    {
        var path = GetPath(name);
        File.WriteAllText($"{path}.pub", SshKey.Generate(path, FileMode.CreateNew, new SshKeyGenerateInfo(SshKeyType.ED25519)).ToOpenSshPublicFormat());
#pragma warning disable CA1416
        if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
#pragma warning restore CA1416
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
