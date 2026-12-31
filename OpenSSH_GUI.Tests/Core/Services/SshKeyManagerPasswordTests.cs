using System.Text;
using OpenSSH_GUI.Tests.Headless;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using OpenSSH_GUI.Core.Interfaces;
using OpenSSH_GUI.Core.Lib.Keys;
using OpenSSH_GUI.Core.Lib.Misc;
using OpenSSH_GUI.Core.Services;
using Renci.SshNet;
using Renci.SshNet.Common;
using Shouldly;
using SshNet.Keygen;
using SshNet.Keygen.Extensions;
using SshNet.Keygen.SshKeyEncryption;
using Xunit;

namespace OpenSSH_GUI.Tests.Core.Services;

public sealed class SshKeyManagerPasswordTests : IDisposable
{
    private readonly string _directory = Directory.CreateTempSubdirectory("keymanager").FullName;

    public void Dispose() { Directory.Delete(_directory, true); }

    private static SshKeyManager CreateManager(IDirectoryCrawler? crawler = null)
    {
        var backupService = Substitute.For<IKeyFileBackupService>();
        backupService.BackupFiles(Arg.Any<FileInfo[]>()).Returns([]);
        return new SshKeyManager(
            NullLogger<SshKeyManager>.Instance,
            crawler ?? Substitute.For<IDirectoryCrawler>(),
            Substitute.For<ISshKeyFactory>(),
            Substitute.For<ISshKeyGenerator>(),
            new KeyFileWriterService(NullLogger<KeyFileWriterService>.Instance),
            backupService,
            Substitute.For<IFileOwnershipService>());
    }

    private async Task<(SshKeyFile Key, string Path)> LoadKeyAsync(string? passphrase)
    {
        var path = Path.Combine(_directory, "id_test");
        var info = new SshKeyGenerateInfo(SshKeyType.ED25519) { Comment = "test" };
        if (passphrase is not null) info.Encryption = new SshKeyEncryptionAes256(passphrase);
        var generated = SshKey.Generate(path, FileMode.Create, info);
        File.WriteAllText(path + ".pub", generated.ToOpenSshPublicFormat());

        var key = new SshKeyFile(Substitute.For<ILogger<SshKeyFile>>());
        await key.LoadAsync(SshKeyFileSource.FromDisk(path), Encoding.UTF8.GetBytes(passphrase ?? string.Empty));
        return (key, path);
    }

    [AvaloniaFact]
    public async Task RerunSearchAsync_WhileASearchIsRunning_FailsInsteadOfWaiting()
    {
        var crawler = Substitute.For<IDirectoryCrawler>();
        crawler.IsSearching.Returns(true);
        using var manager = CreateManager(crawler);

        (await manager.RerunSearchAsync(TestContext.Current.CancellationToken)).ShouldBeOfType<KeyManagerOperationResult.Failure>();

        crawler.DidNotReceive().GetPossibleKeyFilesOnDiskAsyncEnumerable(Arg.Any<CancellationToken>());
    }

    [AvaloniaTheory]
    [InlineData("new-passphrase")]
    [InlineData("with \"quotes\" -N and spaces")]
    public async Task ChangePasswordOfKeyAsync_EncryptsKeyWithNewPassphrase(string newPassphrase)
    {
        using var manager = CreateManager();
        var (key, path) = await LoadKeyAsync(null);
        key.PrivateKeyFile.ShouldNotBeNull();

        var result = await manager.ChangePasswordOfKeyAsync(key, Encoding.UTF8.GetBytes(newPassphrase));

        result.IsSuccess.ShouldBeTrue();
        Should.Throw<SshPassPhraseNullOrEmptyException>(() => new PrivateKeyFile(path));
        Should.NotThrow(() => new PrivateKeyFile(path, newPassphrase));
    }

    [AvaloniaTheory]
    [InlineData("id_test.ppk", SshKeyFormat.PuTTYv3)]
    [InlineData("id_test.ppk", SshKeyFormat.PuTTYv2)]
    public async Task ChangeFormatOfKeyAsync_WhenTargetExists_KeepsBothKeys(string existingFile, SshKeyFormat format)
    {
        using var manager = CreateManager();
        var (key, path) = await LoadKeyAsync(null);
        var source = await File.ReadAllTextAsync(path, TestContext.Current.CancellationToken);
        var existing = Path.Combine(_directory, existingFile);
        await File.WriteAllTextAsync(existing, "another key", TestContext.Current.CancellationToken);

        var result = await manager.ChangeFormatOfKeyAsync(key, format, TestContext.Current.CancellationToken);

        result.IsSuccess.ShouldBeFalse();
        (await File.ReadAllTextAsync(existing, TestContext.Current.CancellationToken)).ShouldBe("another key");
        (await File.ReadAllTextAsync(path, TestContext.Current.CancellationToken)).ShouldBe(source);
        File.Exists(path + ".pub").ShouldBeTrue();
    }

    [AvaloniaTheory]
    [InlineData("id_test")]
    [InlineData("id_test.pub")]
    public async Task ChangeFormatOfKeyAsync_FromPuttyWhenTargetExists_KeepsBothKeys(string existingFile)
    {
        using var manager = CreateManager();
        var (key, _) = await LoadKeyAsync(null);
        (await manager.ChangeFormatOfKeyAsync(key, SshKeyFormat.PuTTYv3, TestContext.Current.CancellationToken)).ThrowIfFailure();
        File.Delete(Path.Combine(_directory, "id_test"));
        File.Delete(Path.Combine(_directory, "id_test.pub"));
        var existing = Path.Combine(_directory, existingFile);
        await File.WriteAllTextAsync(existing, "another key", TestContext.Current.CancellationToken);

        var result = await manager.ChangeFormatOfKeyAsync(key, SshKeyFormat.OpenSSH, TestContext.Current.CancellationToken);

        result.IsSuccess.ShouldBeFalse();
        (await File.ReadAllTextAsync(existing, TestContext.Current.CancellationToken)).ShouldBe("another key");
        File.Exists(Path.Combine(_directory, "id_test.ppk")).ShouldBeTrue();
    }

    [AvaloniaFact]
    public async Task ChangeFormatOfKeyAsync_BetweenPuttyVersions_ReplacesOwnFile()
    {
        using var manager = CreateManager();
        var (key, _) = await LoadKeyAsync(null);
        (await manager.ChangeFormatOfKeyAsync(key, SshKeyFormat.PuTTYv3, TestContext.Current.CancellationToken)).ThrowIfFailure();

        var result = await manager.ChangeFormatOfKeyAsync(key, SshKeyFormat.PuTTYv2, TestContext.Current.CancellationToken);

        result.IsSuccess.ShouldBeTrue();
        (await File.ReadAllTextAsync(Path.Combine(_directory, "id_test.ppk"), TestContext.Current.CancellationToken))
            .ShouldStartWith("PuTTY-User-Key-File-2");
    }

    [AvaloniaFact]
    public async Task ChangePasswordOfKeyAsync_EmptyPassword_RemovesEncryption()
    {
        using var manager = CreateManager();
        var (key, path) = await LoadKeyAsync("old-passphrase");
        key.PrivateKeyFile.ShouldNotBeNull();

        var result = await manager.ChangePasswordOfKeyAsync(key, ReadOnlyMemory<byte>.Empty);

        result.IsSuccess.ShouldBeTrue();

        Should.NotThrow(() => new PrivateKeyFile(path));
    }
}
