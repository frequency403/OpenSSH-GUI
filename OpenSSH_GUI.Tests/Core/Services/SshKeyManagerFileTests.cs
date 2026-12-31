using System.Text;
using OpenSSH_GUI.Tests.Headless;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using OpenSSH_GUI.Core.Configuration;
using OpenSSH_GUI.Core.Interfaces;
using OpenSSH_GUI.Core.Lib.Keys;
using OpenSSH_GUI.Core.Lib.Misc;
using OpenSSH_GUI.Core.Services;
using Renci.SshNet;
using Shouldly;
using SshNet.Keygen;
using SshNet.Keygen.Extensions;
using SshNet.Keygen.SshKeyEncryption;
using Xunit;

namespace OpenSSH_GUI.Tests.Core.Services;

/// <summary>Checks which files the key operations create, change and keep. Uses the real services.</summary>
[Collection(HomeDirectoryCollection.Name)]
public sealed class SshKeyManagerFileTests : IDisposable
{
    private static readonly string HomeVariable = OperatingSystem.IsWindows() ? "USERPROFILE" : "HOME";
    private readonly DirectoryInfo _home = Directory.CreateTempSubdirectory("osg-");
    private readonly SshKeyFactory _keyFactory = new(NullLogger<SshKeyFactory>.Instance, NullLoggerFactory.Instance);
    private readonly KeyFileBackupService _backupService = new();
    private readonly SshKeyManager _manager;
    private readonly string? _originalHome = Environment.GetEnvironmentVariable(HomeVariable);

    public SshKeyManagerFileTests()
    {
        Environment.SetEnvironmentVariable(HomeVariable, _home.FullName);
        Directory.CreateDirectory(SshDirectory);
        var configuration = Substitute.For<IMutableConfiguration<ApplicationConfiguration>>();
        configuration.Current.Returns(new ApplicationConfiguration
        {
            LookupPaths = [Path.Combine(_home.FullName, "missing"), SshDirectory],
            PreferredTheme = default,
            LogLevel = default,
            FontSize = 14,
            LoggerConfiguration = LoggerConfiguration.Default,
            GitHosts = []
        });
        var writer = new KeyFileWriterService(NullLogger<KeyFileWriterService>.Instance);
        _manager = new SshKeyManager(
            NullLogger<SshKeyManager>.Instance,
            new DirectoryCrawler(NullLogger<DirectoryCrawler>.Instance, new ConfigurationBuilder().Build(), configuration),
            _keyFactory,
            new SshKeyGenerator(NullLogger<SshKeyGenerator>.Instance, _keyFactory, writer),
            writer,
            _backupService,
            Substitute.For<IFileOwnershipService>());
    }

    private string SshDirectory => Path.Combine(_home.FullName, ".ssh");
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public void Dispose()
    {
        _manager.Dispose();
        _backupService.Dispose();
        Environment.SetEnvironmentVariable(HomeVariable, _originalHome);
        _home.Delete(true);
    }

    [AvaloniaTheory]
    [InlineData(SshKeyFormat.OpenSSH, new[] { "server.example.com", "server.example.com.pub" })]
    [InlineData(SshKeyFormat.PuTTYv3, new[] { "server.example.com.ppk" })]
    public async Task Generate_NameWithDots_KeepsTheName(SshKeyFormat format, string[] expected)
    {
        await CreateAsync("server.example.com", format);

        Files().ShouldBe(expected);
    }

    [AvaloniaFact]
    public async Task Search_FindsKeysWithDotsAndSkipsOtherFiles()
    {
        await CreateAsync("server.example.com");
        await CreateAsync("id_ed25519");
        await CreateAsync("putty", SshKeyFormat.PuTTYv3);
        File.Copy(FilePath("id_ed25519"), FilePath("id_ed25519.bak"));
        foreach (var name in (string[])["config", "notes.txt", "empty", "config.d.example"])
            await File.WriteAllTextAsync(FilePath(name), name == "empty" ? string.Empty : "Host a\n", Token);

        (await _manager.RerunSearchAsync(Token)).ThrowIfFailure();

        _manager.SshKeys.Select(key => key.FileName).Order(StringComparer.Ordinal).ShouldBe(["id_ed25519", "putty.ppk", "server.example.com"]);
    }

    [AvaloniaTheory]
    [InlineData(SshKeyFormat.OpenSSH, "my.key", new[] { "my.key", "my.key.pub" })]
    [InlineData(SshKeyFormat.OpenSSH, "my.key.pub", new[] { "my.key", "my.key.pub" })]
    [InlineData(SshKeyFormat.PuTTYv3, "my.key", new[] { "my.key.ppk" })]
    [InlineData(SshKeyFormat.OpenSSH, "id_old", new[] { "id_old", "id_old.pub" })]
    public async Task Rename_MovesAllFiles(SshKeyFormat format, string newName, string[] expected)
    {
        var key = await CreateAsync("id_old", format, "secret");

        (await _manager.RenameKeyAsync(key, newName, token: Token)).ThrowIfFailure();

        Files().ShouldBe(expected);
        key.FileName.ShouldBe(expected[0]);
        key.NeedsPassword.ShouldBeFalse();
    }

    [AvaloniaTheory]
    [InlineData("../id_new")]
    [InlineData("sub/id_new")]
    public async Task Rename_ToOtherDirectory_IsRejected(string newName)
    {
        var key = await CreateAsync("id_old");

        (await _manager.RenameKeyAsync(key, newName, token: Token)).ShouldBeOfType<KeyManagerOperationResult.Failure>();

        Files().ShouldBe(["id_old", "id_old.pub"]);
    }

    [AvaloniaFact]
    public async Task Rename_OverExistingKey_NeedsConfirmationAndLeavesNoForeignPublicKey()
    {
        await CreateAsync("id_target");
        var key = await CreateAsync("id_old");
        File.Delete(FilePath("id_old.pub"));
        var content = await File.ReadAllTextAsync(FilePath("id_old"), Token);

        (await _manager.RenameKeyAsync(key, "id_target", token: Token)).ShouldBeOfType<KeyManagerOperationResult.Conflict>();
        Files().ShouldBe(["id_old", "id_target", "id_target.pub"]);

        (await _manager.RenameKeyAsync(key, "id_target", true, Token)).ThrowIfFailure();
        Files().ShouldBe(["id_target"]);
        (await File.ReadAllTextAsync(FilePath("id_target"), Token)).ShouldBe(content);
    }

    [AvaloniaFact]
    public async Task Rename_OverExistingKeyFailsHalfway_RestoresBothKeys()
    {
        await CreateAsync("id_target");
        var key = await CreateAsync("id_old");
        var files = new[] { "id_old", "id_old.pub", "id_target" };
        var contents = files.Select(name => File.ReadAllText(FilePath(name))).ToArray();
        // The private key can be moved, but a file cannot replace a directory.
        File.Delete(FilePath("id_target.pub"));
        Directory.CreateDirectory(FilePath("id_target.pub"));

        (await _manager.RenameKeyAsync(key, "id_target", true, Token)).IsSuccess.ShouldBeFalse();

        Files().ShouldBe(files);
        files.Select(name => File.ReadAllText(FilePath(name))).ShouldBe(contents);
    }

    [AvaloniaFact]
    public async Task Rename_FailsHalfway_LeavesNoCopy()
    {
        var key = await CreateAsync("id_old");
        Directory.CreateDirectory(FilePath("id_new.pub"));

        (await _manager.RenameKeyAsync(key, "id_new", token: Token)).IsSuccess.ShouldBeFalse();

        Files().ShouldBe(["id_old", "id_old.pub"]);
    }

    [AvaloniaFact]
    public async Task Delete_FailsHalfway_RestoresTheKey()
    {
        var key = await CreateAsync("id_test");
        var content = await File.ReadAllTextAsync(FilePath("id_test"), Token);
        // The private key can be deleted, but not a directory as a file.
        File.Delete(FilePath("id_test.pub"));
        Directory.CreateDirectory(FilePath("id_test.pub"));

        (await _manager.TryDeleteKeyAsync(key, Token)).IsSuccess.ShouldBeFalse();

        (await File.ReadAllTextAsync(FilePath("id_test"), Token)).ShouldBe(content);
        _manager.SshKeys.ShouldContain(key);
    }

    [AvaloniaFact]
    public async Task ChangeFormat_FailsHalfway_LeavesNoCopy()
    {
        var key = await CreateAsync("id_test", SshKeyFormat.PuTTYv3);
        Directory.CreateDirectory(FilePath("id_test.pub"));

        (await _manager.ChangeFormatOfKeyAsync(key, SshKeyFormat.OpenSSH, Token)).IsSuccess.ShouldBeFalse();

        Files().ShouldBe(["id_test.ppk"]);
    }

    [AvaloniaTheory]
    [InlineData("passphrase", new[] { "id_test" })]
    [InlineData("rename", new[] { "id_new" })]
    [InlineData("convert", new[] { "id_test.ppk" })]
    [InlineData("delete", new string[0])]
    public async Task AnyOperation_KeyWithoutPublicKeyFile_Succeeds(string operation, string[] expected)
    {
        await CreateAsync("id_test");
        File.Delete(FilePath("id_test.pub"));
        var key = _keyFactory.Create();
        await key.LoadAsync(SshKeyFileSource.FromDisk(FilePath("id_test")));

        var result = operation switch
        {
            "passphrase" => await _manager.ChangePasswordOfKeyAsync(key, Encoding.UTF8.GetBytes("secret"), token: Token),
            "rename" => await _manager.RenameKeyAsync(key, "id_new", token: Token),
            "convert" => await _manager.ChangeFormatOfKeyAsync(key, SshKeyFormat.PuTTYv3, Token),
            _ => await _manager.TryDeleteKeyAsync(key, Token)
        };

        result.ThrowIfFailure();
        Files().ShouldBe(expected);
    }

    [AvaloniaFact]
    public async Task ChangePassword_AfterAnInterruptedOperation_KeepsTheOldBackup()
    {
        var key = await CreateAsync("id_test");
        _backupService.BeginOperationLog();
        var backup = _backupService.BackupFiles(key.KeyFiles).First().BackupFile;
        var oldContent = await File.ReadAllTextAsync(key.AbsoluteFilePath!, Token);
        _backupService.EndOperationLog(true);

        (await _manager.ChangePasswordOfKeyAsync(key, Encoding.UTF8.GetBytes("secret"), token: Token)).ThrowIfFailure();

        (await File.ReadAllTextAsync(backup.FullName, Token)).ShouldBe(oldContent);
        backup.Directory!.Parent!.GetDirectories().ShouldHaveSingleItem();
    }

    [AvaloniaFact]
    public async Task AnyOperation_Succeeds_LeavesNoBackup()
    {
        var key = await CreateAsync("id_test");

        (await _manager.ChangePasswordOfKeyAsync(key, Encoding.UTF8.GetBytes("secret"), token: Token)).ThrowIfFailure();

        Directory.GetDirectories(SshDirectory).ShouldBeEmpty();
    }

    [AvaloniaFact]
    public async Task ChangeFormat_WhileAnotherKeyIsRenamed_KeepsBothKeys()
    {
        var renamed = await CreateAsync("id_a");
        var converted = await CreateAsync("id_b");

        var rename = _manager.RenameKeyAsync(renamed, "id_c", token: Token).AsTask();
        var convert = _manager.ChangeFormatOfKeyAsync(converted, SshKeyFormat.PuTTYv3, Token).AsTask();

        (await rename).ThrowIfFailure();
        (await convert).ThrowIfFailure();
        Files().ShouldBe(["id_b.ppk", "id_c", "id_c.pub"]);
        Directory.GetDirectories(SshDirectory).ShouldBeEmpty();
    }

    [AvaloniaFact]
    public async Task ChangePassword_PuttyVersion2_KeepsTheVersion()
    {
        var key = await CreateAsync("id_test", SshKeyFormat.PuTTYv2, "old");
        key.Format.ShouldBe(SshKeyFormat.PuTTYv2);

        (await _manager.ChangePasswordOfKeyAsync(key, Encoding.UTF8.GetBytes("new"), token: Token)).ThrowIfFailure();

        (await File.ReadAllTextAsync(FilePath("id_test.ppk"), Token)).ShouldStartWith("PuTTY-User-Key-File-2");
    }

    [AvaloniaTheory]
    [InlineData(SshKeyFormat.OpenSSH, SshKeyFormat.PuTTYv2)]
    [InlineData(SshKeyFormat.OpenSSH, SshKeyFormat.PuTTYv3)]
    [InlineData(SshKeyFormat.PuTTYv2, SshKeyFormat.OpenSSH)]
    [InlineData(SshKeyFormat.PuTTYv2, SshKeyFormat.PuTTYv3)]
    [InlineData(SshKeyFormat.PuTTYv3, SshKeyFormat.OpenSSH)]
    [InlineData(SshKeyFormat.PuTTYv3, SshKeyFormat.PuTTYv2)]
    public async Task ChangeFormat_KeepsPassphraseAndName(SshKeyFormat source, SshKeyFormat target)
    {
        var key = await CreateAsync("my.key", source, "secret");
        var fingerprint = key.Fingerprint;

        (await _manager.ChangeFormatOfKeyAsync(key, target, Token)).ThrowIfFailure();

        Files().ShouldBe(target is SshKeyFormat.OpenSSH ? ["my.key", "my.key.pub"] : ["my.key.ppk"]);
        key.Format.ShouldBe(target);
        key.Fingerprint.ShouldBe(fingerprint);
        Should.Throw<Exception>(() => new PrivateKeyFile(key.AbsoluteFilePath!));
        using var reloaded = new PrivateKeyFile(key.AbsoluteFilePath!, "secret");
    }

    [AvaloniaFact]
    public async Task Fingerprint_OldPemKeyWithoutPublicKeyFile_IsShown()
    {
        using var rsa = System.Security.Cryptography.RSA.Create(2048);
        await File.WriteAllTextAsync(FilePath("old.pem"), rsa.ExportRSAPrivateKeyPem(), Token);

        (await _manager.RerunSearchAsync(Token)).ThrowIfFailure();

        _manager.SshKeys.ShouldHaveSingleItem().Fingerprint.Length.ShouldBe(43);
    }

    [AvaloniaTheory]
    [InlineData("generate")]
    [InlineData("passphrase")]
    [InlineData("convert")]
    [InlineData("unlock")]
    [InlineData("search")]
    public async Task LongOperation_DoesNotBlockTheUiThread(string operation)
    {
        var key = await CreateAsync("id_test", passphrase: "secret");
        if (operation is "unlock") key.Reset();

        Task running = operation switch
        {
            "generate" => _manager.GenerateNewKey(FilePath("id_new"), new SshKeyGenerateInfo(SshKeyType.ED25519)).AsTask(),
            "passphrase" => _manager.ChangePasswordOfKeyAsync(key, Encoding.UTF8.GetBytes("new"), token: Token).AsTask(),
            "convert" => _manager.ChangeFormatOfKeyAsync(key, SshKeyFormat.PuTTYv3, Token).AsTask(),
            "unlock" => key.SetPasswordAsync(Encoding.UTF8.GetBytes("secret")),
            _ => _manager.RerunSearchAsync(Token).AsTask()
        };

        // The end of the operation needs the UI thread, so it cannot be over here unless the thread was blocked.
        running.IsCompleted.ShouldBeFalse();
        await running;
    }

    [AvaloniaFact]
    public async Task Unlock_WrongPassphrase_KeepsTheKeyLocked()
    {
        var key = await CreateAsync("id_test", passphrase: "secret");
        key.Reset();

        (await key.SetPasswordAsync(Encoding.UTF8.GetBytes("wrong"))).ShouldBeFalse();
        key.NeedsPassword.ShouldBeTrue();
        key.Password.IsValid.ShouldBeFalse();

        (await key.SetPasswordAsync(Encoding.UTF8.GetBytes("secret"))).ShouldBeTrue();
        key.NeedsPassword.ShouldBeFalse();
        key.Password.GetPasswordString().ShouldBe("secret");
    }

    [AvaloniaFact]
    public async Task Search_RemovesPassphrasesAndDecryptedKeysOfTheOldList()
    {
        var key = await CreateAsync("id_test", passphrase: "secret");
        var passphrase = key.Password.WrittenMemory;

        (await _manager.RerunSearchAsync(Token)).ThrowIfFailure();

        key.PrivateKeyFile.ShouldBeNull();
        passphrase.ToArray().ShouldAllBe(value => value == 0);
        _manager.SshKeys.ShouldHaveSingleItem().NeedsPassword.ShouldBeTrue();
    }

    [AvaloniaFact]
    public async Task Unlock_KeyIsRemovedMeanwhile_KeepsNoSecret()
    {
        var key = await CreateAsync("id_test", passphrase: "secret");
        key.Reset();

        var unlock = key.SetPasswordAsync(Encoding.UTF8.GetBytes("secret"));
        key.Dispose();

        (await unlock).ShouldBeFalse();
        key.PrivateKeyFile.ShouldBeNull();
        key.Password.WrittenSpan.Length.ShouldBe(0);
    }

    [AvaloniaFact]
    public async Task Search_EncryptedPkcs8Key_IsLockedAndCanBeUnlocked()
    {
        using var rsa = System.Security.Cryptography.RSA.Create(2048);
        var parameters = new System.Security.Cryptography.PbeParameters(
            System.Security.Cryptography.PbeEncryptionAlgorithm.Aes256Cbc, System.Security.Cryptography.HashAlgorithmName.SHA256, 2048);
        await File.WriteAllTextAsync(FilePath("pkcs8.pem"), rsa.ExportEncryptedPkcs8PrivateKeyPem("secret", parameters), Token);

        (await _manager.RerunSearchAsync(Token)).ThrowIfFailure();
        var key = _manager.SshKeys.ShouldHaveSingleItem();
        key.NeedsPassword.ShouldBeTrue();

        (await key.SetPasswordAsync(Encoding.UTF8.GetBytes("secret"))).ShouldBeTrue();
        key.NeedsPassword.ShouldBeFalse();
        key.Reset();
        key.NeedsPassword.ShouldBeTrue();
    }

    [AvaloniaTheory]
    [InlineData(SshKeyFormat.OpenSSH, "server.example.com", new[] { "server.example.com", "server.example.com.pub" })]
    [InlineData(SshKeyFormat.PuTTYv2, "server.ppk", new[] { "server.ppk" })]
    [InlineData(SshKeyFormat.PuTTYv3, "server.txt", new[] { "server.txt.ppk" })]
    public async Task Import_LockedKey_CopiesTheFilesUnchangedForTheOwnerOnly(SshKeyFormat format, string sourceName, string[] expected)
    {
        var source = await CreateSourceAsync(sourceName, format, "secret");
        var content = await File.ReadAllBytesAsync(source, Token);

        var result = await _manager.ImportKeyAsync(source, SshDirectory, token: Token);

        result.ThrowIfFailure();
        Files().ShouldBe(expected);
        (await File.ReadAllBytesAsync(FilePath(expected[0]), Token)).ShouldBe(content);
        (await File.ReadAllBytesAsync(source, Token)).ShouldBe(content);
        _manager.SshKeys.ShouldHaveSingleItem().ShouldBeSameAs(result.ShouldBeOfType<KeyManagerOperationResult.KeyAdded>().Key);
        (await _manager.SshKeys[0].SetPasswordAsync(Encoding.UTF8.GetBytes("secret"))).ShouldBeTrue();
        Directory.GetDirectories(SshDirectory).ShouldBeEmpty();
        if (!OperatingSystem.IsWindows()) File.GetUnixFileMode(FilePath(expected[0])).ShouldBe(UnixFileMode.UserRead | UnixFileMode.UserWrite);

        (await _manager.RerunSearchAsync(Token)).ThrowIfFailure();
        _manager.SshKeys.ShouldHaveSingleItem().FileName.ShouldBe(expected[0]);
    }

    [AvaloniaTheory]
    [InlineData("id_test")]
    [InlineData("config")]
    [InlineData("id_new.bak")]
    public async Task Import_NameIsNotAvailable_ChangesNothingUntilAnotherNameIsGiven(string name)
    {
        await CreateAsync("id_test");
        var content = await File.ReadAllBytesAsync(FilePath("id_test"), Token);
        var source = await CreateSourceAsync(name);

        (await _manager.ImportKeyAsync(source, SshDirectory, token: Token)).ShouldBeOfType<KeyManagerOperationResult.Conflict>();
        Files().ShouldBe(["id_test", "id_test.pub"]);

        (await _manager.ImportKeyAsync(source, SshDirectory, "id_other", Token)).ThrowIfFailure();
        Files().ShouldBe(["id_other", "id_other.pub", "id_test", "id_test.pub"]);
        (await File.ReadAllBytesAsync(FilePath("id_test"), Token)).ShouldBe(content);
    }

    [AvaloniaFact]
    public async Task Import_ForeignPublicKeyHasTheName_IsNotOverwritten()
    {
        await File.WriteAllTextAsync(FilePath("id_test.pub"), "foreign", Token);
        var source = await CreateSourceAsync("id_test");

        (await _manager.ImportKeyAsync(source, SshDirectory, token: Token)).ShouldBeOfType<KeyManagerOperationResult.Conflict>();

        Files().ShouldBe(["id_test.pub"]);
        (await File.ReadAllTextAsync(FilePath("id_test.pub"), Token)).ShouldBe("foreign");
    }

    [AvaloniaFact]
    public async Task Import_SameKeyAgain_ReturnsTheListedKey()
    {
        var source = await CreateSourceAsync("id_test");
        var first = await _manager.ImportKeyAsync(source, SshDirectory, token: Token);

        var copy = await _manager.ImportKeyAsync(source, SshDirectory, token: Token);
        var listed = await _manager.ImportKeyAsync(FilePath("id_test"), SshDirectory, token: Token);

        var key = first.ShouldBeOfType<KeyManagerOperationResult.KeyAdded>().Key;
        copy.ShouldBeOfType<KeyManagerOperationResult.KeyAdded>().Key.ShouldBeSameAs(key);
        listed.ShouldBeOfType<KeyManagerOperationResult.KeyAdded>().Key.ShouldBeSameAs(key);
        _manager.SshKeys.ShouldHaveSingleItem();
        Files().ShouldBe(["id_test", "id_test.pub"]);
    }

    [AvaloniaTheory]
    [InlineData("notes.txt", "some text")]
    [InlineData("damaged", "-----BEGIN OPENSSH PRIVATE KEY-----\nAAAA\n-----END OPENSSH PRIVATE KEY-----\n")]
    public async Task Import_NoUsableKey_LeavesNoFiles(string name, string content)
    {
        var source = Path.Combine(_home.FullName, name);
        await File.WriteAllTextAsync(source, content, Token);
        await File.WriteAllTextAsync($"{source}.pub", "ssh-ed25519 AAAA", Token);

        (await _manager.ImportKeyAsync(source, SshDirectory, token: Token)).ShouldBeOfType<KeyManagerOperationResult.Failure>();

        Files().ShouldBeEmpty();
        Directory.GetDirectories(SshDirectory).ShouldBeEmpty();
        _manager.SshKeys.ShouldBeEmpty();
    }

    private string FilePath(string name) => Path.Combine(SshDirectory, name);

    private string[] Files() => [..new DirectoryInfo(SshDirectory).GetFiles().Select(file => file.Name).Order(StringComparer.Ordinal)];

    private async Task<SshKeyFile> CreateAsync(string name, SshKeyFormat format = SshKeyFormat.OpenSSH, string? passphrase = null)
    {
        var info = new SshKeyGenerateInfo(SshKeyType.ED25519) { KeyFormat = format };
        if (passphrase is not null)
            info.Encryption = new SshKeyEncryptionAes256(passphrase, Aes256Mode.CBC, format is SshKeyFormat.PuTTYv3 ? new PuttyV3Encryption() : null);
        (await _manager.GenerateNewKey(FilePath(name), info)).ThrowIfFailure();
        return _manager.SshKeys[^1];
    }

    /// <summary>Creates a key outside of the directories that are searched, under exactly this name.</summary>
    private async Task<string> CreateSourceAsync(string name, SshKeyFormat format = SshKeyFormat.OpenSSH, string? passphrase = null)
    {
        var directory = _home.CreateSubdirectory("Downloads").FullName;
        var info = new SshKeyGenerateInfo(SshKeyType.ED25519) { KeyFormat = format };
        if (passphrase is not null)
            info.Encryption = new SshKeyEncryptionAes256(passphrase, Aes256Mode.CBC, format is SshKeyFormat.PuTTYv3 ? new PuttyV3Encryption() : null);
        using var stream = new MemoryStream();
        var key = SshKey.Generate(stream, info);
        var path = Path.Combine(directory, name);
        await File.WriteAllTextAsync(path, format is SshKeyFormat.OpenSSH ? key.ToOpenSshFormat(info.Encryption) : key.ToPuttyFormat(info.Encryption, format), Token);
        if (format is SshKeyFormat.OpenSSH) await File.WriteAllTextAsync($"{path}.pub", key.ToOpenSshPublicFormat(), Token);
        return path;
    }
}
