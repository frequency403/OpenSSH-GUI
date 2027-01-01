using System.Diagnostics;
using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using OpenSSH_GUI.Core.Interfaces;
using OpenSSH_GUI.Core.Lib.Agent;
using OpenSSH_GUI.Core.Lib.Keys;
using OpenSSH_GUI.Core.Services;
using OpenSSH_GUI.Dialogs.Models;
using OpenSSH_GUI.Tests.Core.Lib.OpenSsh;
using OpenSSH_GUI.Tests.Headless;
using Renci.SshNet;
using Shouldly;
using SshNet.Keygen;
using SshNet.Keygen.SshKeyEncryption;
using Xunit;

namespace OpenSSH_GUI.Tests.Core.Services;

/// <summary>
///     Runs against a real <c>ssh-agent</c> process that belongs to the test. Windows has one agent for the whole machine,
///     so the tests only use and empty it when <c>OPENSSH_GUI_WINDOWS_AGENT</c> allows it.
/// </summary>
public sealed class SshAgentServiceTests : IDisposable
{
    // Unix limits socket paths to about 100 characters, so the name is short.
    private readonly DirectoryInfo _directory = Directory.CreateTempSubdirectory("osg-");
    private const string SocketVariable = "SSH_AUTH_SOCK";
    private Process? _agent;

    private string SocketPath => Path.Combine(_directory.FullName, "a");
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public void Dispose()
    {
        if (_agent is not null)
        {
            _agent.Kill();
            _agent.WaitForExit();
            _agent.Dispose();
        }

        _directory.Delete(true);
    }

    [Theory]
    [InlineData(SshKeyType.ED25519, "ED25519")]
    [InlineData(SshKeyType.ECDSA, "ECDSA")]
    [InlineData(SshKeyType.RSA, "RSA")]
    public async Task AddAsync_ThenGetIdentities_ReturnsKeyWithTheFingerprintOfTheKeyList(SshKeyType type, string displayType)
    {
        var service = await StartAgentAsync();
        var path = CreateKey("id_test", type, "work laptop");
        using var key = new PrivateKeyFile(path);

        await service.AddAsync(key, Token);

        var identity = (await service.GetIdentitiesAsync(Token)).ShouldHaveSingleItem();
        identity.DisplayType.ShouldBe(displayType);
        identity.Comment.ShouldBe("work laptop");
        identity.Fingerprint.ShouldBe(BasicSshKeyFileInformation
            .FromKeyFileInfo(new SshKeyFileInformation(SshKeyFileSource.FromDisk(path))).FingerPrint);
    }

    [Fact]
    public async Task AddAsync_KeyWithPassphrase_AddsDecryptedKey()
    {
        var service = await StartAgentAsync();
        using var key = new PrivateKeyFile(CreateKey("id_test", SshKeyType.ED25519, "locked", "secret"), "secret");

        await service.AddAsync(key, Token);

        (await service.GetIdentitiesAsync(Token)).ShouldHaveSingleItem().Comment.ShouldBe("locked");
    }

    [Fact]
    public async Task RemoveAsync_RemovesOnlyThatKeyAndKeepsTheFile()
    {
        var service = await StartAgentAsync();
        var firstPath = CreateKey("id_first", SshKeyType.ED25519, "first");
        using var first = new PrivateKeyFile(firstPath);
        using var second = new PrivateKeyFile(CreateKey("id_second", SshKeyType.RSA, "second"));
        await service.AddAsync(first, Token);
        await service.AddAsync(second, Token);

        await service.RemoveAsync((await service.GetIdentitiesAsync(Token)).Single(i => i.Comment == "first"), Token);

        (await service.GetIdentitiesAsync(Token)).ShouldHaveSingleItem().Comment.ShouldBe("second");
        File.Exists(firstPath).ShouldBeTrue();
    }

    [Fact]
    public async Task RemoveAllAsync_LeavesEmptyAgent()
    {
        var service = await StartAgentAsync();
        using var key = new PrivateKeyFile(CreateKey("id_test", SshKeyType.ED25519, "test"));
        await service.AddAsync(key, Token);

        await service.RemoveAllAsync(Token);

        (await service.GetIdentitiesAsync(Token)).ShouldBeEmpty();
    }

    [AvaloniaFact]
    public async Task AddToAgent_SecurityKeyWithPassphrase_AsksUntilItIsRight()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "The OpenSSH of macOS has no support for security keys, and Windows has only one agent.");
        var service = await StartAgentAsync();
        var prompt = Substitute.For<ISecurityKeyPrompt>();
        prompt.RequestPassphraseAsync(SecurityKeyFiles.WithPassphrase, false).Returns(_ => new SecureInputResult("wrong"u8.ToArray()));
        prompt.RequestPassphraseAsync(SecurityKeyFiles.WithPassphrase, true).Returns(_ => new SecureInputResult(Encoding.UTF8.GetBytes(SecurityKeyFiles.Passphrase)));
        var securityKeys = new SecurityKeyService(NullLogger<SecurityKeyService>.Instance, prompt) { AskPassProgram = AskPassTests.Application };
        using var key = new SshKeyFile(NullLogger<SshKeyFile>.Instance);
        await key.LoadAsync(SshKeyFileSource.FromDisk(await SecurityKeyFiles.CopyAsync(SecurityKeyFiles.WithPassphrase, _directory.FullName)));
        var originalSocket = Environment.GetEnvironmentVariable(SocketVariable);
        Environment.SetEnvironmentVariable(SocketVariable, SocketPath);
        try
        {
            await securityKeys.AddToAgentAsync(key, Token);
        }
        finally
        {
            Environment.SetEnvironmentVariable(SocketVariable, originalSocket);
        }

        (await service.GetIdentitiesAsync(Token)).ShouldHaveSingleItem().Fingerprint.ShouldBe(key.Fingerprint);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("missing")]
    public async Task GetIdentitiesAsync_WithoutAgent_ThrowsUnavailable(string? name)
    {
        var path = name is null || OperatingSystem.IsWindows() ? name : Path.Combine(_directory.FullName, name);
        var service = new SshAgentService(NullLogger<SshAgentService>.Instance, path);

        await Should.ThrowAsync<SshAgentUnavailableException>(() => service.GetIdentitiesAsync(Token));
    }

    [Theory]
    [InlineData("sk-ssh-ed25519@openssh.com", "ED25519 (FIDO2)")]
    [InlineData("sk-ecdsa-sha2-nistp256@openssh.com", "ECDSA (FIDO2)")]
    [InlineData("ssh-rsa-cert-v01@openssh.com", "RSA (CERT)")]
    [InlineData("ssh-unknown", "ssh-unknown")]
    public void DisplayType_NamesSecurityKeysAndCertificates(string algorithm, string expected)
    {
        new SshAgentIdentity { Algorithm = algorithm, Comment = string.Empty, Fingerprint = string.Empty }
            .DisplayType.ShouldBe(expected);
    }

    private string CreateKey(string name, SshKeyType type, string comment, string? passphrase = null)
    {
        var path = Path.Combine(_directory.FullName, name);
        var info = new SshKeyGenerateInfo(type) { Comment = comment };
        if (passphrase is not null) info.Encryption = new SshKeyEncryptionAes256(passphrase);
        _ = SshKey.Generate(path, FileMode.CreateNew, info);
        return path;
    }

    private async Task<SshAgentService> StartAgentAsync()
    {
        if (OperatingSystem.IsWindows())
        {
            Assert.SkipWhen(Environment.GetEnvironmentVariable("OPENSSH_GUI_WINDOWS_AGENT") is null, "OPENSSH_GUI_WINDOWS_AGENT is not set.");
            var service = new SshAgentService(NullLogger<SshAgentService>.Instance);
            await service.RemoveAllAsync(Token);
            return service;
        }

        _agent = Process.Start(new ProcessStartInfo("ssh-agent", ["-D", "-a", SocketPath]) { RedirectStandardOutput = true })!;
        for (var i = 0; i < 200 && !File.Exists(SocketPath); i++) await Task.Delay(50, Token);
        File.Exists(SocketPath).ShouldBeTrue("ssh-agent did not start.");
        return new SshAgentService(NullLogger<SshAgentService>.Instance, SocketPath);
    }
}
