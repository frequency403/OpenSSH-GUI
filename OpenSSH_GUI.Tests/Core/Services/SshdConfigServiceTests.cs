using System.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using OpenSSH_GUI.Core.Interfaces;
using OpenSSH_GUI.Core.Lib.HostKeys;
using OpenSSH_GUI.Core.Lib.Keys;
using OpenSSH_GUI.Core.Lib.Misc;
using OpenSSH_GUI.Core.Lib.Sshd;
using OpenSSH_GUI.Core.Services;
using OpenSSH_GUI.SshConfig.Editing;
using OpenSSH_GUI.Tests.Headless;
using Shouldly;
using SshNet.Keygen;
using SshNet.Keygen.Extensions;
using Xunit;

#pragma warning disable CA1416 // sshd runs on Linux only in the tests.

namespace OpenSSH_GUI.Tests.Core.Services;

/// <summary>
///     Changes the configuration of an <c>sshd</c> process that belongs to the test. The script needs root rights, so the tests run as
///     root or as a user who can use <c>sudo</c> without a password, like in the CI.
/// </summary>
public sealed class SshdConfigServiceTests : IDisposable
{
    private readonly ServerConnectionService _connections;
    private readonly DirectoryInfo _directory = Directory.CreateTempSubdirectory("osg-");
    private readonly SshKeyFactory _keyFactory = new(NullLogger<SshKeyFactory>.Instance, NullLoggerFactory.Instance);
    private readonly ISudoPasswordPrompt _passwordPrompt = Substitute.For<ISudoPasswordPrompt>();
    private SshTestServer? _jumpServer;
    private SshTestServer? _server;

    public SshdConfigServiceTests()
    {
        var prompt = Substitute.For<IHostKeyTrustPrompt>();
        prompt.ConfirmUnknownHostKeyAsync(Arg.Any<HostKeyInfo>(), Arg.Any<IReadOnlyList<string>>()).Returns(true);
        _connections = new ServerConnectionService(
            NullLogger<ServerConnectionService>.Instance,
            new KnownHostKeyStore(NullLogger<KnownHostKeyStore>.Instance, Path.Combine(_directory.FullName, "client_known_hosts")), prompt, Substitute.For<ISshAgentService>(), Substitute.For<IServerKeyStore>());
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;
    private string ConfigPath => Path.Combine(_directory.FullName, "sshd_config");
    private string DropInPath => Path.Combine(_directory.FullName, "sshd_config.d", "50 test.conf");
    private int CurrentPort => int.Parse(_server!.Address.Split(':')[1]);

    public void Dispose()
    {
        _connections.Dispose();
        _server?.Dispose();
        _jumpServer?.Dispose();
        _directory.Delete(true);
    }

    [AvaloniaFact]
    public async Task Save_ReplacesTheFilesAndReloadsTheServer()
    {
        var service = await ConnectAsync();
        using var session = await service.OpenAsync(true, Token);
        session.Files.Select(file => file.Path).ShouldBe([ConfigPath, DropInPath]);
        session.Effective["MaxAuthTries"].ShouldBe("5");
        var mode = File.GetUnixFileMode(DropInPath);

        var effective = await service.SaveAsync(session, SshdConfigTextEditor.Set(session.Files, "MaxAuthTries", "4"), Token);

        effective["MaxAuthTries"].ShouldBe("4");
        (await File.ReadAllTextAsync(DropInPath, Token)).ShouldBe("# keep\nMaxAuthTries 4\n");
        File.GetUnixFileMode(DropInPath).ShouldBe(mode);
        (await File.ReadAllTextAsync(ConfigPath, Token)).ShouldBe(session.Files[0].Text);
        _connections.IsConnected.ShouldBeTrue();
        await _passwordPrompt.DidNotReceiveWithAnyArgs().RequestPasswordAsync(null!);
    }

    /// <summary><c>sshd -t</c> accepts this configuration, although nobody can log in with it.</summary>
    [AvaloniaFact]
    public async Task Save_ConfigurationThatLocksOut_IsReverted()
    {
        var service = await ConnectAsync();
        using var session = await service.OpenAsync(true, Token);

        var error = await Should.ThrowAsync<SshdConfigException>(
            () => service.SaveAsync(session, SshdConfigTextEditor.Set(session.Files, "AllowUsers", "nobody-has-this-name"), Token));

        error.Error.ShouldBe(SshdConfigError.LockedOut);
        (await File.ReadAllTextAsync(ConfigPath, Token)).ShouldBe(session.Files[0].Text);
        (await _connections.TestCurrentLoginAsync(CurrentPort, Token)).ShouldBeTrue();
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Save_OtherPort_TestsTheLoginThere(bool withJumpHost)
    {
        var service = await ConnectAsync(withJumpHost);
        using var session = await service.OpenAsync(true, Token);
        var port = SshTestServer.GetFreePort();

        var effective = await service.SaveAsync(session, SshdConfigTextEditor.Set(session.Files, "Port", port.ToString()), Token);

        effective.Ports.ShouldBe([port]);
        (await _connections.TestCurrentLoginAsync(port, Token)).ShouldBeTrue();
        _connections.IsConnected.ShouldBeTrue();
    }

    /// <summary>sshd ends when it cannot open any port, so the previous configuration needs a new process.</summary>
    [AvaloniaFact]
    public async Task Save_PortThatIsInUse_BringsTheServerBack()
    {
        var service = await ConnectAsync();
        // The script starts sshd as root, which needs this directory. The process of the test ran as a normal user without it.
        await RunAsRootAsync("mkdir", "-p", "/run/sshd");
        using var session = await service.OpenAsync(true, Token);
        using var blocker = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
        blocker.Start();
        var port = ((System.Net.IPEndPoint)blocker.LocalEndpoint).Port;

        var error = await Should.ThrowAsync<SshdConfigException>(
            () => service.SaveAsync(session, SshdConfigTextEditor.Set(session.Files, "Port", port.ToString()), Token));

        try
        {
            error.Error.ShouldBe(SshdConfigError.LockedOut);
            // No login: this process runs as root, and without PAM it refuses users with a locked password, like the one of the CI.
            using var client = new System.Net.Sockets.TcpClient();
            await client.ConnectAsync(System.Net.IPAddress.Loopback, CurrentPort, Token);
            using var reader = new StreamReader(client.GetStream());
            (await reader.ReadLineAsync(Token)).ShouldNotBeNull().ShouldStartWith("SSH-2.0-");
        }
        finally
        {
            // The new process does not belong to the test server.
            var pid = (await File.ReadAllTextAsync(Path.Combine(_directory.FullName, "sshd.pid"), Token)).Trim();
            await RunAsRootAsync("kill", pid);
        }
    }

    [AvaloniaFact]
    public async Task Save_UnknownKeyword_IsRejectedWithTheMessageOfTheServer()
    {
        var service = await ConnectAsync();
        using var session = await service.OpenAsync(true, Token);

        var error = await Should.ThrowAsync<SshdConfigException>(
            () => service.SaveAsync(session, [session.Files[0] with { Text = $"{session.Files[0].Text}\nPermitRootLogn no\n" }, session.Files[1]], Token));

        error.Error.ShouldBe(SshdConfigError.Rejected);
        error.Details.ShouldContain("Bad configuration option: PermitRootLogn");
        (await File.ReadAllTextAsync(ConfigPath, Token)).ShouldBe(session.Files[0].Text);
    }

    [AvaloniaFact]
    public async Task Save_FileWasChangedInTheMeantime_KeepsIt()
    {
        var service = await ConnectAsync();
        using var session = await service.OpenAsync(true, Token);
        await File.AppendAllTextAsync(DropInPath, "UseDNS no\n", Token);

        var error = await Should.ThrowAsync<SshdConfigException>(
            () => service.SaveAsync(session, SshdConfigTextEditor.Set(session.Files, "MaxAuthTries", "4"), Token));

        error.Error.ShouldBe(SshdConfigError.Conflict);
        (await File.ReadAllTextAsync(DropInPath, Token)).ShouldBe("# keep\nMaxAuthTries 5\nUseDNS no\n");
    }

    [AvaloniaFact]
    public async Task Open_LocalFile_NeedsNoElevatedRights()
    {
        await ConnectAsync();
        var service = CreateService();

        using var session = await service.OpenAsync(false, Token);

        session.Files.Select(file => file.Path).ShouldBe([ConfigPath, DropInPath]);
        session.Effective["MaxAuthTries"].ShouldBe("5");
        (await Should.ThrowAsync<SshdConfigException>(() => new SshdConfigService(
                NullLogger<SshdConfigService>.Instance, _connections, _passwordPrompt, $"{ConfigPath}.missing", ConfigPath).OpenAsync(false, Token)))
            .Error.ShouldBe(SshdConfigError.NoFile);
    }

    /// <summary>On the CI, administrators get elevated rights without a prompt.</summary>
    [AvaloniaTheory]
    [InlineData("MaxAuthTries 4", null)]
    [InlineData("PermitRootLogn no", SshdConfigError.Rejected)]
    public async Task Save_OnWindows_ReplacesTheFileOnlyIfSshdAcceptsIt(string line, SshdConfigError? expected)
    {
        Assert.SkipUnless(OperatingSystem.IsWindows() && Environment.IsPrivilegedProcess, "Would show the prompt for elevated rights.");
        Assert.SkipUnless(File.Exists(Path.Combine(Environment.SystemDirectory, "OpenSSH", "sshd.exe")), "Needs sshd.");
        var host = Path.Combine(_directory.FullName, "host");
        SshKey.Generate(host, FileMode.CreateNew, new SshKeyGenerateInfo(SshKeyType.ED25519));
        KeyFilePermissions.RestrictToOwner(host);
        var original = $"# keep\r\nHostKey {host.Replace('\\', '/')}\r\n";
        await File.WriteAllTextAsync(ConfigPath, original, Token);
        var service = CreateService();
        using var session = await service.OpenAsync(false, Token);
        var changed = $"{original}{line}\r\n";

        var error = await Record.ExceptionAsync(() => service.SaveAsync(session, [session.Files[0] with { Text = changed }], Token));

        var reason = (error as SshdConfigException)?.Error;
        reason.ShouldBe(expected);
        (error is null).ShouldBe(expected is null, error?.ToString());
        (await File.ReadAllTextAsync(ConfigPath, Token)).ShouldBe(expected is null ? changed : original);
        (await File.ReadAllTextAsync($"{ConfigPath}.openssh-gui.bak", Token)).ShouldBe(original);
    }

    private SshdConfigService CreateService() =>
        new(NullLogger<SshdConfigService>.Instance, _connections, _passwordPrompt, ConfigPath, ConfigPath);

    private async Task<SshdConfigService> ConnectAsync(bool withJumpHost = false)
    {
        SshTestServer.SkipIfMissing();
        _directory.CreateSubdirectory("home");
        Directory.CreateDirectory(Path.GetDirectoryName(DropInPath)!);
        await File.WriteAllTextAsync(DropInPath, "# keep\nMaxAuthTries 5\n", Token);
        var client = CreateKey("client");
        var key = _keyFactory.Create();
        await key.LoadAsync(SshKeyFileSource.FromDisk(client));
        // sshd resolves a relative path in /etc/ssh.
        _server = await SshTestServer.StartAsync(
            _directory, CreateKey("host"), $"{client}.pub", serverOptions: $"Include \"{_directory.FullName}/sshd_config.d/*.conf\"");
        var credentials = new KeyConnectionCredentials(_server.Address, Environment.UserName, key);
        if (withJumpHost)
        {
            _jumpServer = await SshTestServer.StartAsync(_directory.CreateSubdirectory("jump"), CreateKey("jump_host"), $"{client}.pub");
            credentials.JumpHosts = [new KeyConnectionCredentials(_jumpServer.Address, Environment.UserName, key)];
        }

        (await _connections.EstablishConnection(credentials, Token)).ShouldBeTrue();
        return CreateService();
    }

    private static async Task RunAsRootAsync(string command, params string[] arguments)
    {
        using var process = Environment.IsPrivilegedProcess ? Process.Start(command, arguments) : Process.Start("sudo", ["-n", command, ..arguments]);
        await process.WaitForExitAsync(Token);
        process.ExitCode.ShouldBe(0);
    }

    private string CreateKey(string name)
    {
        var path = Path.Combine(_directory.FullName, name);
        File.WriteAllText($"{path}.pub", SshKey.Generate(path, FileMode.CreateNew, new SshKeyGenerateInfo(SshKeyType.ED25519)).ToOpenSshPublicFormat());
        File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        return path;
    }
}
