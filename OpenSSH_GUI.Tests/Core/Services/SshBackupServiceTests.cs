using System.IO.Compression;
using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using OpenSSH_GUI.Core.Lib.Backup;
using OpenSSH_GUI.Core.Lib.Keys;
using OpenSSH_GUI.Core.Services;
using OpenSSH_GUI.Tests.Headless;
using Shouldly;
using SshNet.Keygen;
using SshNet.Keygen.SshKeyEncryption;
using Xunit;

namespace OpenSSH_GUI.Tests.Core.Services;

/// <summary>Creates real backups and reads them again.</summary>
[Collection(HomeDirectoryCollection.Name)]
public sealed class SshBackupServiceTests : IDisposable
{
    private const string KnownHosts = "example.com ssh-ed25519 AAAA M\u00fcller\n";
    private static readonly string HomeVariable = OperatingSystem.IsWindows() ? "USERPROFILE" : "HOME";
    private readonly DirectoryInfo _home = Directory.CreateTempSubdirectory("osg-");
    private readonly List<SshKeyFile> _keys = [];
    private readonly SshKeyFactory _keyFactory = new(NullLogger<SshKeyFactory>.Instance, NullLoggerFactory.Instance);
    private readonly string? _originalHome = Environment.GetEnvironmentVariable(HomeVariable);
    private readonly SshBackupService _service;
    private readonly KeyFileWriterService _writer = new(NullLogger<KeyFileWriterService>.Instance);

    public SshBackupServiceTests()
    {
        Environment.SetEnvironmentVariable(HomeVariable, _home.FullName);
        _home.CreateSubdirectory(".ssh");
        _home.CreateSubdirectory("work");
        _service = new SshBackupService(NullLogger<SshBackupService>.Instance, _writer);
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;
    private string BackupPath => HomePath("backup.zip");

    public void Dispose()
    {
        foreach (var key in _keys) key.Dispose();
        Environment.SetEnvironmentVariable(HomeVariable, _originalHome);
        _home.Delete(true);
    }

    [AvaloniaFact]
    public async Task Backup_ContainsAllFilesUnchanged()
    {
        await CreateKeyAsync(HomePath(".ssh", "id_test"));
        await CreateKeyAsync(HomePath("work", "id_test"), "secret");
        await CreateKeyAsync(HomePath(".ssh", "putty.ppk"), format: SshKeyFormat.PuTTYv3);
        // Old files contain bytes that are not UTF-8.
        await File.WriteAllBytesAsync(HomePath(".ssh", "known_hosts"), Encoding.Latin1.GetBytes(KnownHosts), Token);
        await File.WriteAllTextAsync(HomePath(".ssh", "config"), string.Empty, Token);

        using var backup = await ReadAsync(await SaveAsync());

        backup.Keys.Select(key => key.FileName).ShouldBe(["id_test", "id_test", "putty.ppk"]);
        backup.Keys[0].PrivateKey.ShouldBe(await File.ReadAllBytesAsync(HomePath(".ssh", "id_test"), Token));
        backup.Keys[0].PublicKey.ShouldBe(await File.ReadAllBytesAsync(HomePath(".ssh", "id_test.pub"), Token));
        backup.Keys[1].PrivateKey.ShouldBe(await File.ReadAllBytesAsync(HomePath("work", "id_test"), Token));
        backup.Keys[1].PublicKey.ShouldBe(await File.ReadAllBytesAsync(HomePath("work", "id_test.pub"), Token));
        backup.Keys[2].PrivateKey.ShouldBe(await File.ReadAllBytesAsync(HomePath(".ssh", "putty.ppk"), Token));
        backup.Keys[2].PublicKey.ShouldBeNull();
        var file = backup.Files.ShouldHaveSingleItem();
        file.TargetPath.ShouldBe(HomePath(".ssh", "known_hosts"));
        file.Content.ShouldBe(Encoding.Latin1.GetBytes(KnownHosts));
    }

    [AvaloniaFact]
    public async Task Backup_IsEncryptedWithAes256()
    {
        await CreateKeyAsync(HomePath(".ssh", "id_test"));
        await SaveAsync();

        await using var archive = await ZipFile.OpenReadAsync(BackupPath, Token);

        archive.Entries.Select(entry => entry.FullName).ShouldBe(["id_test", "id_test.pub"], true);
        archive.Entries.ShouldAllBe(entry => entry.EncryptionMethod == ZipEncryptionMethod.Aes256);
        _service.IsBackup(BackupPath).ShouldBeTrue();
    }

    [AvaloniaFact]
    public async Task Create_NothingToSave_ReturnsNull()
    {
        await File.WriteAllTextAsync(HomePath(".ssh", "known_hosts"), string.Empty, Token);

        (await _service.CreateAsync([], "password", Token)).ShouldBeNull();
    }

    [AvaloniaFact]
    public async Task Read_WrongPasswordOrChangedFile_IsRejected()
    {
        await CreateKeyAsync(HomePath(".ssh", "id_test"));
        var password = await SaveAsync();

        await Should.ThrowAsync<InvalidDataException>(() => ReadAsync("wrong"));

        long position;
        await using (var archive = await ZipFile.OpenReadAsync(BackupPath, Token)) position = archive.Entries[0].CompressedLength / 2 + 64;
        var bytes = await File.ReadAllBytesAsync(BackupPath, Token);
        bytes[position] ^= 1;
        await File.WriteAllBytesAsync(BackupPath, bytes, Token);
        await Should.ThrowAsync<InvalidDataException>(() => ReadAsync(password));
    }

    [Theory]
    [InlineData(ZipEncryptionMethod.None)]
    [InlineData(ZipEncryptionMethod.ZipCrypto)]
    public async Task IsBackup_EntryWithoutAes_IsRejected(ZipEncryptionMethod method)
    {
        await WriteArchiveAsync(("id_a", ZipEncryptionMethod.Aes256), ("id_b", method));

        _service.IsBackup(BackupPath).ShouldBeFalse();
        await Should.ThrowAsync<InvalidDataException>(() => ReadAsync("password"));
    }

    [Fact]
    public async Task IsBackup_OtherFile_IsRejected()
    {
        await File.WriteAllTextAsync(BackupPath, "text", Token);

        _service.IsBackup(BackupPath).ShouldBeFalse();
    }

    [Theory]
    [InlineData("../../id_test")]
    [InlineData(@"..\..\id_test")]
    [InlineData("/etc/id_test")]
    public async Task Read_EntryWithDirectory_KeepsOnlyTheFileName(string entryName)
    {
        await WriteArchiveAsync((entryName, ZipEncryptionMethod.Aes256));

        using var backup = await ReadAsync("password");

        backup.Keys.ShouldHaveSingleItem().FileName.ShouldBe("id_test");
    }

    [Fact]
    public async Task Restore_ReplacesEmptyFilesOnly()
    {
        var path = HomePath(".ssh", "known_hosts");
        var file = new SshBackupFile("known_hosts", path, Encoding.Latin1.GetBytes(KnownHosts));
        await File.WriteAllTextAsync(path, string.Empty, Token);

        await _service.RestoreAsync(file);
        (await File.ReadAllBytesAsync(path, Token)).ShouldBe(Encoding.Latin1.GetBytes(KnownHosts));
        if (!OperatingSystem.IsWindows()) File.GetUnixFileMode(path).ShouldBe(UnixFileMode.UserRead | UnixFileMode.UserWrite);

        await File.WriteAllTextAsync(path, "other", Token);
        await Should.ThrowAsync<IOException>(() => _service.RestoreAsync(file));
        (await File.ReadAllTextAsync(path, Token)).ShouldBe("other");

        File.Delete(path);
        await _service.RestoreAsync(file);
        (await File.ReadAllBytesAsync(path, Token)).ShouldBe(Encoding.Latin1.GetBytes(KnownHosts));
    }

    private string HomePath(params string[] parts) => Path.Combine([_home.FullName, ..parts]);

    private async Task CreateKeyAsync(string path, string? passphrase = null, SshKeyFormat format = SshKeyFormat.OpenSSH)
    {
        var info = new SshKeyGenerateInfo(SshKeyType.ED25519)
        {
            KeyFormat = format,
            Encryption = passphrase is null ? new SshKeyEncryptionNone() : new SshKeyEncryptionAes256(passphrase)
        };
        (await new SshKeyGenerator(NullLogger<SshKeyGenerator>.Instance, _keyFactory, _writer).Generate(path, info)).Dispose();
        var key = _keyFactory.Create();
        _keys.Add(key);
        await key.LoadAsync(SshKeyFileSource.FromDisk(path));
    }

    /// <returns>The password.</returns>
    private async Task<string> SaveAsync()
    {
        var password = _service.CreatePassword();
        await File.WriteAllBytesAsync(BackupPath, (await _service.CreateAsync(_keys, password, Token)).ShouldNotBeNull(), Token);
        return password;
    }

    private Task<SshBackup> ReadAsync(string password) => _service.ReadAsync(BackupPath, Encoding.UTF8.GetBytes(password), Token);

    private async Task WriteArchiveAsync(params (string Name, ZipEncryptionMethod Method)[] entries)
    {
        await using var stream = File.Create(BackupPath);
        await using var archive = new ZipArchive(stream, ZipArchiveMode.Create);
        foreach (var (name, method) in entries)
        {
            var entry = method is ZipEncryptionMethod.None ? archive.CreateEntry(name) : archive.CreateEntry(name, "password", method);
            await using var writer = new StreamWriter(await entry.OpenAsync(Token));
            await writer.WriteAsync("-----BEGIN OPENSSH PRIVATE KEY-----\n");
        }
    }
}
