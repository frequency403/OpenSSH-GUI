using System.Diagnostics;
using System.Text;
using OpenSSH_GUI.Tests.Headless;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using OpenSSH_GUI.Core.Enums;
using OpenSSH_GUI.Core.Interfaces;
using OpenSSH_GUI.Core.Lib.AuthorizedKeys;
using OpenSSH_GUI.Core.Lib.HostKeys;
using OpenSSH_GUI.Core.Lib.Keys;
using OpenSSH_GUI.Core.Lib.Misc;
using OpenSSH_GUI.Core.Lib.ServerKeys;
using OpenSSH_GUI.Core.Services;
using Renci.SshNet.Common;
using Shouldly;
using SshNet.Keygen;
using SshNet.Keygen.Extensions;
using SshNet.Keygen.SshKeyEncryption;
using Xunit;

namespace OpenSSH_GUI.Tests.Core.Services;

/// <summary>Runs against an <c>sshd</c> process that belongs to the test and serves a temporary directory.</summary>
public sealed class ServerConnectionServiceTests : IDisposable
{
    private readonly DirectoryInfo _directory = Directory.CreateTempSubdirectory("osg-");
    private readonly SshKeyFactory _keyFactory = new(NullLogger<SshKeyFactory>.Instance, NullLoggerFactory.Instance);
    private readonly ISshAgentService _agent = Substitute.For<ISshAgentService>();
    private readonly IHostKeyTrustPrompt _prompt = Substitute.For<IHostKeyTrustPrompt>();
    private readonly IServerKeyStore _serverKeys = Substitute.For<IServerKeyStore>();
    private readonly ServerConnectionService _service;
    private SshTestServer? _jumpServer;
    private SshTestServer? _server;

    public ServerConnectionServiceTests()
    {
        _prompt.ConfirmUnknownHostKeyAsync(Arg.Any<HostKeyInfo>(), Arg.Any<IReadOnlyList<string>>()).Returns(true);
        _service = new ServerConnectionService(
            NullLogger<ServerConnectionService>.Instance,
            new KnownHostKeyStore(NullLogger<KnownHostKeyStore>.Instance, Path.Combine(_directory.FullName, "client_known_hosts")),
            _prompt, _agent, _serverKeys);
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;
    private string RemoteSshDirectory => Path.Combine(_directory.FullName, "home", ".ssh");
    private string RemoteAuthorizedKeysPath => Path.Combine(RemoteSshDirectory, "authorized_keys");

    public void Dispose()
    {
        _service.Dispose();
        _server?.Dispose();
        _jumpServer?.Dispose();
        _directory.Delete(true);
    }

    [AvaloniaFact]
    public async Task EstablishConnection_WithSeveralKeys_SkipsLockedKeys()
    {
        var address = await StartServerAsync();
        SshKeyFile[] keys = [await LoadKeyAsync(CreateKey("locked", "secret")), await LoadKeyAsync(CreateKey("other")), await LoadKeyAsync(ClientKeyPath)];

        (await _service.EstablishConnection(new KeyConnectionCredentials(address, Environment.UserName, keys), Token)).ShouldBeTrue();

        _service.IsConnected.ShouldBeTrue();
        await _prompt.Received(1).ConfirmUnknownHostKeyAsync(Arg.Any<HostKeyInfo>(), Arg.Any<IReadOnlyList<string>>());
    }

    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task InstallPublicKey_AddsTheKeyOnceAndTestsTheLogin(bool serverReadsTheFile)
    {
        await ConnectAsync(await StartServerAsync(useHomeDirectory: serverReadsTheFile));
        var path = Path.Combine(RemoteSshDirectory, "authorized_keys");
        await File.WriteAllTextAsync(path, "# keep\n", Token);
        var key = await LoadKeyAsync(CreateKey("new"));

        (await _service.InstallPublicKeyAsync(key, Token)).ShouldBe(new KeyInstallation(true, PlatformID.Unix, serverReadsTheFile));
        (await _service.InstallPublicKeyAsync(key, Token)).ShouldBe(new KeyInstallation(false, PlatformID.Unix, serverReadsTheFile));

        var publicKey = (await File.ReadAllTextAsync(Path.Combine(_directory.FullName, "new.pub"), Token)).Trim();
        (await File.ReadAllTextAsync(path, Token)).ShouldBe($"# keep\n{publicKey}\n");
        _service.IsConnected.ShouldBeTrue();
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ReplaceKey_TheNewKeyWorks_RemovesOnlyTheOldOne(bool throughJumpHost)
    {
        var (login, oldKey, newKey) = await PrepareReplacementAsync(throughJumpHost: throughJumpHost);
        var other = (await LoadKeyAsync(CreateKey("colleague"))).AuthorizedKey.Line;
        await File.WriteAllTextAsync(RemoteAuthorizedKeysPath, $"# keep\nno-agent-forwarding {oldKey.AuthorizedKey.Line}\n{other}\n", Token);

        (await _service.AddReplacementKeyAsync(login, oldKey, newKey, Token)).ShouldBe(new KeyReplacement(true, PlatformID.Unix, true));
        // A second attempt after an interruption does not add the key again.
        (await _service.AddReplacementKeyAsync(login, oldKey, newKey, Token)).ShouldBe(new KeyReplacement(true, PlatformID.Unix, true));
        (await File.ReadAllLinesAsync(RemoteAuthorizedKeysPath, Token))
            .ShouldBe(["# keep", $"no-agent-forwarding {oldKey.AuthorizedKey.Line}", other, $"no-agent-forwarding {newKey.AuthorizedKey.Line}"]);

        (await _service.RemoveReplacedKeyAsync(login, oldKey, newKey, Token)).ShouldBe(KeyRemoval.Removed);

        (await File.ReadAllLinesAsync(RemoteAuthorizedKeysPath, Token)).ShouldBe(["# keep", other, $"no-agent-forwarding {newKey.AuthorizedKey.Line}"]);
        _service.IsConnected.ShouldBeFalse();
        await _serverKeys.Received().SaveAsync(Arg.Is<ServerKeyRecord>(record => record.Contains(newKey.Fingerprint) && !record.Contains(oldKey.Fingerprint)), Arg.Any<CancellationToken>());
    }

    [AvaloniaFact]
    public async Task RemoveReplacedKey_ServerDoesNotAcceptTheNewKey_ChangesNothing()
    {
        var (login, oldKey, newKey) = await PrepareReplacementAsync();
        var content = $"{oldKey.AuthorizedKey.Line}\n";
        await File.WriteAllTextAsync(RemoteAuthorizedKeysPath, content, Token);

        await Should.ThrowAsync<SshAuthenticationException>(async () => await _service.RemoveReplacedKeyAsync(login, oldKey, newKey, Token));

        (await File.ReadAllTextAsync(RemoteAuthorizedKeysPath, Token)).ShouldBe(content);
    }

    [AvaloniaFact]
    public async Task RemoveReplacedKey_LoginFailsAfterTheChange_RestoresTheOldKey()
    {
        var otherFile = Path.Combine(_directory.FullName, "other_keys");
        var (login, oldKey, newKey) = await PrepareReplacementAsync(otherFile);
        await File.WriteAllTextAsync(otherFile, $"{newKey.AuthorizedKey.Line}\n", Token);
        var content = $"# keep\n{oldKey.AuthorizedKey.Line}\n";
        await File.WriteAllTextAsync(RemoteAuthorizedKeysPath, content, Token);
        // The server stops accepting the new key after the connection that removes the old one was made.
        _serverKeys.When(store => store.SaveAsync(Arg.Any<ServerKeyRecord>(), Arg.Any<CancellationToken>())).Do(_ => File.WriteAllText(otherFile, string.Empty));

        (await _service.RemoveReplacedKeyAsync(login, oldKey, newKey, Token)).ShouldBe(KeyRemoval.Restored);

        (await File.ReadAllTextAsync(RemoteAuthorizedKeysPath, Token)).ShouldBe(content);
    }

    /// <summary>Windows servers have such a second file for administrators.</summary>
    [AvaloniaFact]
    public async Task ReplaceKey_ServerKnowsTheOldKeyFromAnotherFile_TellsIt()
    {
        var otherFile = Path.Combine(_directory.FullName, "other_keys");
        var (login, oldKey, newKey) = await PrepareReplacementAsync(otherFile);
        await File.WriteAllTextAsync(otherFile, $"{oldKey.AuthorizedKey.Line}\n", Token);

        (await _service.AddReplacementKeyAsync(login, oldKey, newKey, Token)).ShouldBe(new KeyReplacement(false, PlatformID.Unix, true));
        File.Exists(RemoteAuthorizedKeysPath).ShouldBeFalse();

        await File.WriteAllTextAsync(RemoteAuthorizedKeysPath, $"{oldKey.AuthorizedKey.Line}\n{newKey.AuthorizedKey.Line}\n", Token);
        (await _service.RemoveReplacedKeyAsync(login, oldKey, newKey, Token)).ShouldBe(KeyRemoval.StillAccepted);
    }

    [AvaloniaFact]
    public async Task ReplaceKey_BothFilesAreTheSameKey_IsRejected()
    {
        var (login, oldKey, _) = await PrepareReplacementAsync();
        var copy = Path.Combine(_directory.FullName, "copy");
        File.Copy(oldKey.AbsoluteFilePath!, copy);

        await Should.ThrowAsync<ArgumentException>(async () => await _service.RemoveReplacedKeyAsync(login, oldKey, await LoadKeyAsync(copy), Token));
    }

    /// <summary>GitHub writes its answer to the error output, offers no shell and ends the session with an error code.</summary>
    [AvaloniaFact]
    public async Task GetLoginMessage_ServerWithoutShell_ReturnsItsAnswer()
    {
        var address = await StartServerAsync(serverOptions: "PermitTTY no\nForceCommand printf 'Hi \\033[1muser! No shell access.\\r\\n' >&2; exit 1");

        (await _service.GetLoginMessageAsync(new KeyConnectionCredentials(address, Environment.UserName, await LoadKeyAsync(ClientKeyPath)), Token))
            .ShouldBe("Hi [1muser! No shell access.");

        _service.IsConnected.ShouldBeFalse();
        await _prompt.ReceivedWithAnyArgs(1).ConfirmUnknownHostKeyAsync(null!, null!);
    }

    [AvaloniaFact]
    public async Task GetLoginMessage_ServerKeepsTheSessionOpen_ReturnsItsAnswer()
    {
        var address = await StartServerAsync(serverOptions: "ForceCommand echo Welcome; exec sleep 60");

        (await _service.GetLoginMessageAsync(new KeyConnectionCredentials(address, Environment.UserName, await LoadKeyAsync(ClientKeyPath)), Token))
            .ShouldBe("Welcome");

        await _serverKeys.Received(1).SaveLoginTestAsync(Arg.Is<ServerKeyRecord>(record => record.IsGitHost && record.Keys.Count == 1), true, Arg.Any<CancellationToken>());
    }

    [AvaloniaFact]
    public async Task GetLoginMessage_KeyOrHostIsRejected_Throws()
    {
        var address = await StartServerAsync();
        var client = new KeyConnectionCredentials(address, Environment.UserName, await LoadKeyAsync(ClientKeyPath));
        var stranger = new KeyConnectionCredentials(address, Environment.UserName, await LoadKeyAsync(CreateKey("stranger")));

        await Should.ThrowAsync<SshAuthenticationException>(async () => await _service.GetLoginMessageAsync(stranger, Token));
        await _serverKeys.Received(1).SaveLoginTestAsync(
            Arg.Is<ServerKeyRecord>(record => record.IsGitHost && record.Contains(stranger.Keys[0].Fingerprint)), false, Arg.Any<CancellationToken>());

        await AddKnownHostAsync(address, CreateKey("other_host"));
        (await Should.ThrowAsync<HostKeyVerificationException>(async () => await _service.GetLoginMessageAsync(client, Token)))
            .Status.ShouldBe(HostKeyVerificationStatus.Mismatch);
        await _prompt.ReceivedWithAnyArgs(1).ConfirmUnknownHostKeyAsync(null!, null!);
    }

    [AvaloniaFact]
    public async Task AuthorizedKeys_AddAndRemove_KeepsOtherLines()
    {
        await ConnectAsync();
        var path = Path.Combine(RemoteSshDirectory, "authorized_keys");
        await File.WriteAllTextAsync(path, "# keep\nno-pty ssh-ed25519 AAAA old key\n", Token);
        var newKey = (await LoadKeyAsync(CreateKey("new"))).AuthorizedKey;

        var file = await _service.ServerConnection!.GetAuthorizedKeysFromServerAsync(Token);
        file.AuthorizedKeys.ShouldHaveSingleItem().MarkedForDeletion = true;
        file.Add(newKey).ShouldBeTrue();
        await _service.ServerConnection!.WriteAuthorizedKeysChangesToServerAsync(file, Token);

        (await File.ReadAllTextAsync(path, Token)).ShouldBe($"# keep\n{newKey.Line}\n");
    }

    [AvaloniaFact]
    public async Task AuthorizedKeys_AreRememberedAfterConnectingAndAfterEveryChange()
    {
        var saved = new List<ServerKeyRecord>();
        await _serverKeys.SaveAsync(Arg.Do<ServerKeyRecord>(saved.Add), Arg.Any<CancellationToken>());
        var path = Path.Combine(RemoteSshDirectory, "authorized_keys");
        Directory.CreateDirectory(RemoteSshDirectory);
        await File.WriteAllTextAsync(path, "no-pty ssh-ed25519 AAAA old key\n", Token);
        await ConnectAsync();

        saved.ShouldHaveSingleItem().Keys.ShouldHaveSingleItem().Comment.ShouldBe("old key");
        var key = await LoadKeyAsync(CreateKey("new"));
        await AddRemoteKeyAsync(key.AuthorizedKey);

        saved[^1].Name.ShouldBe(saved[0].Name);
        saved[^1].Contains(key.Fingerprint).ShouldBeTrue();
        saved[^1].Keys.Count.ShouldBe(2);
    }

    [AvaloniaFact]
    public async Task AuthorizedKeys_CannotBeRemembered_ConnectsAnyway()
    {
        _serverKeys.SaveAsync(Arg.Any<ServerKeyRecord>(), Arg.Any<CancellationToken>()).Returns(ValueTask.FromException(new IOException("The disk is full.")));

        await ConnectAsync();

        _service.IsConnected.ShouldBeTrue();
    }

    [AvaloniaFact]
    public async Task AuthorizedKeys_FileIsNotUtf8_KeepsTheOtherBytes()
    {
        await ConnectAsync();
        var path = Path.Combine(RemoteSshDirectory, "authorized_keys");
        await File.WriteAllBytesAsync(path, [.. "ssh-ed25519 AAAA M"u8, 0xFC, .. "ller\n"u8], Token);
        var newKey = (await LoadKeyAsync(CreateKey("new"))).AuthorizedKey;

        await AddRemoteKeyAsync(newKey);

        (await File.ReadAllBytesAsync(path, Token))
            .ShouldBe([.. "ssh-ed25519 AAAA M"u8, 0xFC, .. "ller\n"u8, .. Encoding.UTF8.GetBytes($"{newKey.Line}\n")]);
    }

    [AvaloniaFact]
    public async Task WouldLockOut_OnlyWhenTheKeyOfTheConnectionIsRemoved()
    {
        await ConnectAsync();
        var own = (await LoadKeyAsync(ClientKeyPath)).AuthorizedKey;
        await File.WriteAllTextAsync(
            Path.Combine(RemoteSshDirectory, "authorized_keys"), $"{own.Line}\nssh-ed25519 AAAA other\n", Token);
        var file = await _service.ServerConnection!.GetAuthorizedKeysFromServerAsync(Token);

        file.AuthorizedKeys[1].MarkedForDeletion = true;
        _service.ServerConnection!.WouldLockOut(file).ShouldBeFalse();
        file.AuthorizedKeys[0].MarkedForDeletion = true;
        _service.ServerConnection!.WouldLockOut(file).ShouldBeTrue();
    }

    [AvaloniaFact]
    public async Task AuthorizedKeys_WithoutFileOnServer_CreatesPrivateFile()
    {
        await ConnectAsync();
        Directory.Delete(RemoteSshDirectory, true);

        var file = await _service.ServerConnection!.GetAuthorizedKeysFromServerAsync(Token);
        file.Add((await LoadKeyAsync(ClientKeyPath)).AuthorizedKey);
        await _service.ServerConnection!.WriteAuthorizedKeysChangesToServerAsync(file, Token);

#pragma warning disable CA1416
        File.GetUnixFileMode(Path.Combine(RemoteSshDirectory, "authorized_keys")).ShouldBe(UnixFileMode.UserRead | UnixFileMode.UserWrite);
#pragma warning restore CA1416
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AuthorizedKeys_TransferIsInterrupted_KeepsTheOldContent(bool directoryIsReadOnly)
    {
        Assert.SkipWhen(directoryIsReadOnly && Environment.IsPrivilegedProcess, "Access rights do not apply to root.");
        const string content = "ssh-ed25519 AAAA only key\n";
        var address = await StartServerAsync();
        var path = Path.Combine(RemoteSshDirectory, "authorized_keys");
        await File.WriteAllTextAsync(path, content, Token);
        // The kernel ends the SFTP process as soon as it writes to a file.
        using (var limit = Process.Start("prlimit", ["--fsize=0", "--pid", $"{_server!.ProcessId}"]))
        {
            await limit.WaitForExitAsync(Token);
            limit.ExitCode.ShouldBe(0);
        }

        await ConnectAsync(address);
        var file = await _service.ServerConnection!.GetAuthorizedKeysFromServerAsync(Token);
        file.Add((await LoadKeyAsync(ClientKeyPath)).AuthorizedKey);
        await WithDirectoryAccessAsync(directoryIsReadOnly, async () =>
            await Should.ThrowAsync<Exception>(async () => await _service.ServerConnection!.WriteAuthorizedKeysChangesToServerAsync(file, Token)));

        (await File.ReadAllTextAsync(path, Token)).ShouldBe(content);
    }

    [AvaloniaFact]
    public async Task AuthorizedKeys_SymbolicLink_KeepsLinkAndAccessRights()
    {
#pragma warning disable CA1416
        const UnixFileMode mode = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead;
        await ConnectAsync();
        var target = Path.Combine(_directory.FullName, "dotfiles");
        await File.WriteAllTextAsync(target, "# keep\n", Token);
        File.SetUnixFileMode(target, mode);
        var link = Path.Combine(RemoteSshDirectory, "authorized_keys");
        File.CreateSymbolicLink(link, target);
        var newKey = (await LoadKeyAsync(ClientKeyPath)).AuthorizedKey;

        await AddRemoteKeyAsync(newKey);

        new FileInfo(link).LinkTarget.ShouldBe(target);
        (await File.ReadAllTextAsync(target, Token)).ShouldBe($"# keep\n{newKey.Line}\n");
        File.GetUnixFileMode(target).ShouldBe(mode);
#pragma warning restore CA1416
        Directory.GetFiles(_directory.FullName, "*.tmp", SearchOption.AllDirectories).ShouldBeEmpty();
    }

    [AvaloniaFact]
    public async Task AuthorizedKeys_ServerDoesNotRename_WritesIntoTheFile()
    {
        await ConnectAsync(await StartServerAsync("-P posix-rename,rename"));
        var path = Path.Combine(RemoteSshDirectory, "authorized_keys");
        await File.WriteAllTextAsync(path, "# keep\n", Token);
        var newKey = (await LoadKeyAsync(ClientKeyPath)).AuthorizedKey;

        await AddRemoteKeyAsync(newKey);

        (await File.ReadAllTextAsync(path, Token)).ShouldBe($"# keep\n{newKey.Line}\n");
        Directory.GetFiles(RemoteSshDirectory).ShouldHaveSingleItem();
    }

    [AvaloniaFact]
    public async Task AuthorizedKeys_DirectoryIsReadOnly_WritesIntoTheFile()
    {
        Assert.SkipWhen(Environment.IsPrivilegedProcess, "Access rights do not apply to root.");
        await ConnectAsync();
        var path = Path.Combine(RemoteSshDirectory, "authorized_keys");
        await File.WriteAllTextAsync(path, "ssh-ed25519 AAAA a comment that is longer than the new content of the file, so it has to be shortened, "
                                           + "because otherwise the rest of the old line would stay behind the new line\n", Token);
        var file = await _service.ServerConnection!.GetAuthorizedKeysFromServerAsync(Token);
        file.AuthorizedKeys.ShouldHaveSingleItem().MarkedForDeletion = true;
        var newKey = (await LoadKeyAsync(ClientKeyPath)).AuthorizedKey;
        file.Add(newKey);

        await WithDirectoryAccessAsync(true, async () => await _service.ServerConnection!.WriteAuthorizedKeysChangesToServerAsync(file, Token));

        (await File.ReadAllTextAsync(path, Token)).ShouldBe($"{newKey.Line}\n");
    }

    [AvaloniaFact]
    public async Task KnownHosts_RemoveHost_KeepsOtherLines()
    {
        await ConnectAsync();
        var path = Path.Combine(RemoteSshDirectory, "known_hosts");
        await File.WriteAllTextAsync(path, "# keep\na ssh-ed25519 AAAA\nb ssh-ed25519 AAAA\n", Token);

        var file = await _service.ServerConnection!.GetKnownHostsFromServerAsync(Token);
        file.KnownHosts[0].KeysDeletionSwitch();
        await _service.ServerConnection!.WriteKnownHostsToServerAsync(file, Token);

        (await File.ReadAllTextAsync(path, Token)).ShouldBe("# keep\nb ssh-ed25519 AAAA\n");
    }

    /// <summary>A server that has several host keys must show the one that can be compared with <c>known_hosts</c>.</summary>
    [AvaloniaFact]
    public async Task EstablishConnection_OtherKeyTypeIsKnown_AsksServerForTheKnownKey()
    {
        var ecdsa = CreateKey("host_ecdsa", type: SshKeyType.ECDSA);
        var address = await StartServerAsync(serverOptions: $"HostKey {ecdsa}");
        await AddKnownHostAsync(address, ecdsa);

        await ConnectAsync(address);

        await _prompt.DidNotReceiveWithAnyArgs().ConfirmUnknownHostKeyAsync(null!, null!);
    }

    [AvaloniaFact]
    public async Task EstablishConnection_ServerDoesNotHaveTheKnownKey_TellsTheKnownKeyType()
    {
        var address = await StartServerAsync();
        await AddKnownHostAsync(address, CreateKey("host_ecdsa", type: SshKeyType.ECDSA));

        await ConnectAsync(address);

        await _prompt.Received(1).ConfirmUnknownHostKeyAsync(
            Arg.Is<HostKeyInfo>(key => key.KeyType == "ssh-ed25519"),
            Arg.Is<IReadOnlyList<string>>(types => types.Single() == "ecdsa-sha2-nistp256"));
    }

    [AvaloniaTheory]
    [InlineData("KexAlgorithms diffie-hellman-group14-sha1", "diffie-hellman-group14-sha1")]
    [InlineData("Ciphers aes256-cbc", "aes256-cbc")]
    public async Task EstablishConnection_ServerOnlyHasOutdatedAlgorithm_FailsAndNamesIt(string serverOptions, string algorithm)
    {
        var address = await StartServerAsync(serverOptions: serverOptions);

        (await Should.ThrowAsync<Exception>(() => ConnectAsync(address))).Message.ShouldContain(algorithm);
    }

    [AvaloniaFact]
    public async Task IsConnected_ServerEndsTheConnection_BecomesFalse()
    {
        await ConnectAsync();
        var disconnected = WaitForDisconnectAsync();

        _server!.Kill();
        await disconnected.WaitAsync(TimeSpan.FromMinutes(1), Token);

        _service.IsConnected.ShouldBeFalse();
        _service.ServerConnection!.ConnectionString.ShouldBeEmpty();
    }

    [AvaloniaTheory]
    [InlineData(1)]
    [InlineData(2)]
    public async Task EstablishConnection_ThroughJumpHosts_VerifiesEveryServerByItsOwnName(int jumpHosts)
    {
        var credentials = await StartServerBehindJumpHostAsync();
        credentials.JumpHosts = [..Enumerable.Repeat(credentials.JumpHosts[0], jumpHosts)];

        (await _service.EstablishConnection(credentials, Token)).ShouldBeTrue();
        (await _service.EstablishConnection(credentials, Token)).ShouldBeTrue();

        (await _service.ServerConnection!.GetAuthorizedKeysFromServerAsync(Token)).AuthorizedKeys.ShouldBeEmpty();
        (await File.ReadAllLinesAsync(Path.Combine(_directory.FullName, "client_known_hosts"), Token)).Select(line => line.Split(' ')[0])
            .ShouldBe([GetKnownHostsName(_jumpServer!), GetKnownHostsName(_server!)]);
        await _prompt.ReceivedWithAnyArgs(2).ConfirmUnknownHostKeyAsync(null!, null!);
    }

    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task EstablishConnection_HostKeyOnTheWayChanged_IsRejectedWithoutQuestion(bool jumpHostChanged)
    {
        var credentials = await StartServerBehindJumpHostAsync();
        (await _service.EstablishConnection(credentials, Token)).ShouldBeTrue();
        _prompt.ClearReceivedCalls();
        var changed = jumpHostChanged ? _jumpServer! : _server!;
        var knownHosts = Path.Combine(_directory.FullName, "client_known_hosts");
        var otherKey = (await File.ReadAllTextAsync($"{CreateKey("other_host")}.pub", Token)).Split(' ')[1];
        var lines = (await File.ReadAllLinesAsync(knownHosts, Token))
            .Select(line => line.StartsWith(GetKnownHostsName(changed), StringComparison.Ordinal)
                ? $"{GetKnownHostsName(changed)} ssh-ed25519 {otherKey}"
                : line);
        await File.WriteAllLinesAsync(knownHosts, lines, Token);

        var exception = await Should.ThrowAsync<HostKeyVerificationException>(async () => await _service.EstablishConnection(credentials, Token));

        exception.Status.ShouldBe(HostKeyVerificationStatus.Mismatch);
        exception.HostKey.KnownHostsName.ShouldBe(GetKnownHostsName(changed));
        await _prompt.DidNotReceiveWithAnyArgs().ConfirmUnknownHostKeyAsync(null!, null!);
    }

    [AvaloniaFact]
    public async Task EstablishConnection_JumpHostForbidsForwarding_NamesBothServers()
    {
        var credentials = await StartServerBehindJumpHostAsync("AllowTcpForwarding no");

        var message = (await Should.ThrowAsync<SshConnectionException>(async () => await _service.EstablishConnection(credentials, Token))).Message;

        message.ShouldContain($"jump host {GetKnownHostsName(_jumpServer!)} did not connect to {GetKnownHostsName(_server!)}");
    }

    [AvaloniaFact]
    public async Task EstablishConnection_JumpHostRejectsTheKey_NamesTheJumpHost()
    {
        var credentials = await StartServerBehindJumpHostAsync("PubkeyAuthentication no");

        (await Should.ThrowAsync<SshConnectionException>(async () => await _service.EstablishConnection(credentials, Token)))
            .Message.ShouldContain($"jump host {GetKnownHostsName(_jumpServer!)} failed");
    }

    [AvaloniaFact]
    public async Task InstallPublicKey_ThroughJumpHost_TestsTheLoginAndKeepsTheConnection()
    {
        (await _service.EstablishConnection(await StartServerBehindJumpHostAsync(useHomeDirectory: true), Token)).ShouldBeTrue();

        (await _service.InstallPublicKeyAsync(await LoadKeyAsync(CreateKey("new")), Token)).ShouldBe(new KeyInstallation(true, PlatformID.Unix, true));

        (await _service.ServerConnection!.GetAuthorizedKeysFromServerAsync(Token)).AuthorizedKeys.ShouldHaveSingleItem();
    }

    [AvaloniaFact]
    public async Task IsConnected_JumpHostEndsTheConnection_BecomesFalse()
    {
        (await _service.EstablishConnection(await StartServerBehindJumpHostAsync(), Token)).ShouldBeTrue();
        var disconnected = WaitForDisconnectAsync();

        _jumpServer!.Kill();
        await disconnected.WaitAsync(TimeSpan.FromMinutes(1), Token);

        _service.IsConnected.ShouldBeFalse();
    }

    [AvaloniaFact]
    public async Task EstablishConnection_WithOnlyLockedKeys_FailsWithExplanation()
    {
        var credentials = new KeyConnectionCredentials("localhost", "user", [await LoadKeyAsync(CreateKey("locked", "secret"))]);

        (await Should.ThrowAsync<InvalidOperationException>(async () => await _service.EstablishConnection(credentials, Token)))
            .Message.ShouldContain("unlocked");
    }

    /// <summary>Only a real device can sign for a security key, so another key of the agent takes its place here.</summary>
    [AvaloniaFact]
    public async Task EstablishConnection_SecurityKey_SignsThroughTheAgent()
    {
        var address = await StartServerAsync();
        var key = await LoadKeyAsync(await SecurityKeyFiles.CopyAsync(SecurityKeyFiles.WithoutPassphrase, _directory.FullName));
        var socket = Path.Combine(_directory.FullName, "a");
        using var process = Process.Start(new ProcessStartInfo("ssh-agent", ["-D", "-a", socket]) { RedirectStandardOutput = true })!;
        try
        {
            for (var i = 0; i < 200 && !File.Exists(socket); i++) await Task.Delay(50, Token);
            var agent = new SshAgentService(NullLogger<SshAgentService>.Instance, socket);
            await agent.AddAsync((await LoadKeyAsync(ClientKeyPath)).PrivateKeyFile!, Token);
            var identity = (await agent.GetIdentitiesAsync(Token)).Single() with { Fingerprint = key.Fingerprint };
            _agent.GetIdentitiesAsync(Arg.Any<CancellationToken>()).Returns([identity]);

            (await _service.EstablishConnection(new KeyConnectionCredentials(address, Environment.UserName, key), Token)).ShouldBeTrue();
        }
        finally
        {
            process.Kill();
        }

        // The loss of this key is a lockout, as with a key from a file.
        var file = AuthorizedKeysFile.Parse(await File.ReadAllTextAsync($"{ClientKeyPath}.pub", Token));
        file.AuthorizedKeys.ShouldHaveSingleItem().MarkedForDeletion = true;
        _service.ServerConnection!.WouldLockOut(file).ShouldBeTrue();
    }

    /// <summary>The keys of smart cards are not in the key list, so only the agent knows them.</summary>
    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task EstablishConnection_KeyOnlyInTheAgent_IsUsedOnRequest(bool usesAgent)
    {
        var address = await StartServerAsync();
        var socket = Path.Combine(_directory.FullName, "a");
        using var process = Process.Start(new ProcessStartInfo("ssh-agent", ["-D", "-a", socket]) { RedirectStandardOutput = true })!;
        try
        {
            for (var i = 0; i < 200 && !File.Exists(socket); i++) await Task.Delay(50, Token);
            var agent = new SshAgentService(NullLogger<SshAgentService>.Instance, socket);
            await agent.AddAsync((await LoadKeyAsync(ClientKeyPath)).PrivateKeyFile!, Token);
            _agent.GetIdentitiesAsync(Arg.Any<CancellationToken>()).Returns(await agent.GetIdentitiesAsync(Token));
            var credentials = new KeyConnectionCredentials(address, Environment.UserName) { UsesAgent = usesAgent };

            if (usesAgent)
                (await _service.EstablishConnection(credentials, Token)).ShouldBeTrue();
            else
                await Should.ThrowAsync<InvalidOperationException>(async () => await _service.EstablishConnection(credentials, Token));
        }
        finally
        {
            process.Kill();
        }
    }

    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task EstablishConnection_SecurityKeyIsNotInTheAgent_UsesTheOtherKeysOrTellsIt(bool hasOtherKey)
    {
        var address = await StartServerAsync();
        _agent.GetIdentitiesAsync(Arg.Any<CancellationToken>()).Returns([]);
        List<SshKeyFile> keys = [await LoadKeyAsync(await SecurityKeyFiles.CopyAsync(SecurityKeyFiles.WithoutPassphrase, _directory.FullName))];
        if (hasOtherKey) keys.Add(await LoadKeyAsync(ClientKeyPath));
        var credentials = new KeyConnectionCredentials(address, Environment.UserName, [..keys]);

        if (hasOtherKey)
            (await _service.EstablishConnection(credentials, Token)).ShouldBeTrue();
        else
            (await Should.ThrowAsync<KeyOperationException>(async () => await _service.EstablishConnection(credentials, Token)))
                .Error.ShouldBe(KeyOperationError.NotInAgent);
    }

    [Theory]
    [InlineData("example.com", "example.com", 22)]
    [InlineData(" example.com:2222 ", "example.com", 2222)]
    [InlineData("::1", "::1", 22)]
    [InlineData("[::1]", "::1", 22)]
    [InlineData("[::1]:2222", "::1", 2222)]
    public void Credentials_ReadHostAndPort(string address, string host, int port)
    {
        var credentials = new PasswordConnectionCredentials(address, "user", "password");

        credentials.Hostname.ShouldBe(host);
        credentials.Port.ShouldBe(port);
    }

    [Theory]
    [InlineData("example.com:ssh")]
    [InlineData("example.com:70000")]
    public void Credentials_InvalidPort_Throws(string address) =>
        Should.Throw<ArgumentException>(() => new PasswordConnectionCredentials(address, "user", "password"));

    private string ClientKeyPath => Path.Combine(_directory.FullName, "client");

    private Task WaitForDisconnectAsync()
    {
        var disconnected = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _service.PropertyChanged += (_, _) =>
        {
            if (!_service.IsConnected) disconnected.TrySetResult();
        };
        return disconnected.Task;
    }

    private static string GetKnownHostsName(SshTestServer server) => $"[127.0.0.1]:{server.Address.Split(':')[1]}";

    /// <summary>Both servers have the same client key and different host keys.</summary>
    private async Task<KeyConnectionCredentials> StartServerBehindJumpHostAsync(string jumpServerOptions = "", bool useHomeDirectory = false)
    {
        var address = await StartServerAsync(useHomeDirectory: useHomeDirectory);
        _jumpServer = await SshTestServer.StartAsync(
            _directory.CreateSubdirectory("jump"), CreateKey("jump_host"), $"{ClientKeyPath}.pub", serverOptions: jumpServerOptions);
        var key = await LoadKeyAsync(ClientKeyPath);
        return new KeyConnectionCredentials(address, Environment.UserName, key)
        {
            JumpHosts = [new KeyConnectionCredentials(_jumpServer.Address, Environment.UserName, key)]
        };
    }

    /// <summary>Starts a server that reads <see cref="RemoteAuthorizedKeysPath" />. The login has both keys, like the one of the window.</summary>
    private async Task<(KeyConnectionCredentials Login, SshKeyFile OldKey, SshKeyFile NewKey)> PrepareReplacementAsync(string? otherKeysFile = null, bool throughJumpHost = false)
    {
        SshTestServer.SkipIfMissing();
        Directory.CreateDirectory(RemoteSshDirectory);
        var (oldKey, newKey) = (await LoadKeyAsync(CreateKey("old")), await LoadKeyAsync(CreateKey("new")));
        _server = await SshTestServer.StartAsync(_directory, CreateKey("host"), $"{RemoteAuthorizedKeysPath} {otherKeysFile}");
        var login = new KeyConnectionCredentials(_server.Address, Environment.UserName, oldKey, newKey);
        if (!throughJumpHost) return (login, oldKey, newKey);
        _jumpServer = await SshTestServer.StartAsync(_directory.CreateSubdirectory("jump"), CreateKey("jump_host"), $"{newKey.AbsoluteFilePath}.pub");
        login.JumpHosts = [new KeyConnectionCredentials(_jumpServer.Address, Environment.UserName, oldKey, newKey)];
        return (login, oldKey, newKey);
    }

    private async Task AddRemoteKeyAsync(AuthorizedKey key)
    {
        var file = await _service.ServerConnection!.GetAuthorizedKeysFromServerAsync(Token);
        file.Add(key).ShouldBeTrue();
        await _service.ServerConnection!.WriteAuthorizedKeysChangesToServerAsync(file, Token);
    }

    private async Task AddKnownHostAsync(string address, string hostKeyPath)
    {
        var entry = string.Join(' ', (await File.ReadAllTextAsync($"{hostKeyPath}.pub", Token)).Split(' ')[..2]);
        await File.WriteAllTextAsync(
            Path.Combine(_directory.FullName, "client_known_hosts"), $"[127.0.0.1]:{address.Split(':')[1]} {entry}\n", Token);
    }

    private async Task WithDirectoryAccessAsync(bool readOnly, Func<Task> action)
    {
#pragma warning disable CA1416
        const UnixFileMode readable = UnixFileMode.UserRead | UnixFileMode.UserExecute;
        if (readOnly) File.SetUnixFileMode(RemoteSshDirectory, readable);
        try
        {
            await action();
        }
        finally
        {
            File.SetUnixFileMode(RemoteSshDirectory, readable | UnixFileMode.UserWrite);
        }
#pragma warning restore CA1416
    }

    private async Task ConnectAsync(string? address = null)
    {
        address ??= await StartServerAsync();
        (await _service.EstablishConnection(new KeyConnectionCredentials(address, Environment.UserName, await LoadKeyAsync(ClientKeyPath)), Token))
            .ShouldBeTrue();
    }

    private string CreateKey(string name, string? passphrase = null, SshKeyType type = SshKeyType.ED25519)
    {
        var path = Path.Combine(_directory.FullName, name);
        var info = new SshKeyGenerateInfo(type) { Comment = $"{name} key" };
        if (passphrase is not null) info.Encryption = new SshKeyEncryptionAes256(passphrase);
        File.WriteAllText($"{path}.pub", SshKey.Generate(path, FileMode.CreateNew, info).ToOpenSshPublicFormat());
#pragma warning disable CA1416
        if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
#pragma warning restore CA1416
        return path;
    }

    private async Task<SshKeyFile> LoadKeyAsync(string path)
    {
        var key = _keyFactory.Create();
        await key.LoadAsync(SshKeyFileSource.FromDisk(path));
        return key;
    }

    private async Task<string> StartServerAsync(string sftpOptions = "", string serverOptions = "", bool useHomeDirectory = false)
    {
        SshTestServer.SkipIfMissing();
        Directory.CreateDirectory(RemoteSshDirectory);
        CreateKey("client");
        var authorizedKeys = $"{ClientKeyPath}.pub{(useHomeDirectory ? $" {Path.Combine(RemoteSshDirectory, "authorized_keys")}" : string.Empty)}";
        _server = await SshTestServer.StartAsync(_directory, CreateKey("host"), authorizedKeys, sftpOptions, serverOptions);
        return _server.Address;
    }
}
