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
    private SshBackupArchive? _archive;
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

    [Fact]
    public async Task Backup_ContainsIncludedFilesBelowTheSshDirectory()
    {
        // The patterns of ssh_config(5): wildcards in directories, nested files, and relative paths that always belong to ~/.ssh.
        await WriteSshFileAsync("config", "Host a\n  Include=\"with space\" # comment\nInclude conf.d/*/[ab]? missing\nInclude config\n");
        await WriteSshFileAsync("with space", "User space\n");
        await WriteSshFileAsync("conf.d/one/a1", "Include nested\n");
        await WriteSshFileAsync("conf.d/two/b2", "User b\n");
        await WriteSshFileAsync("conf.d/two/c3", "User c\n");
        await WriteSshFileAsync("conf.d/.hidden/a1", "User hidden\n");
        await WriteSshFileAsync("nested", "User nested\n");

        var password = await SaveAsync();
        using var backup = await ReadAsync(password);

        backup.Files.Select(file => file.FileName).ShouldBe(["config", "with space", "conf.d/one/a1", "conf.d/two/b2", "nested"]);
        backup.Files[2].TargetPath.ShouldBe(HomePath(".ssh", "conf.d", "one", "a1"));
        backup.Files[2].Content.ShouldBe("Include nested\n"u8.ToArray());
        _archive!.MissingIncludes.ShouldBeEmpty();
    }

    [Fact]
    public async Task Create_IncludesThatAreNotSaved_AreNamed()
    {
        await File.WriteAllTextAsync(HomePath("work", "ssh"), "User work\nInclude inside\n", Token);
        await WriteSshFileAsync("inside", "User inside\n");
        await WriteSshFileAsync("rc", "touch x\n");
        await WriteSshFileAsync("config", $"Include inside ../work/ssh\nInclude rc host-%h ${{WORK}}/ssh\nInclude \"{HomePath("missing", "ssh")}\"\n");

        var password = await SaveAsync();
        using var backup = await ReadAsync(password);

        backup.Files.Select(file => file.FileName).ShouldBe(["config", "inside"]);
        _archive!.MissingIncludes.ShouldBe(["../work/ssh", "rc", "host-%h", "${WORK}/ssh"]);

        // In a sandbox, a file outside of ~/.ssh can exist although it is not visible.
        var sandboxed = new SshBackupService(NullLogger<SshBackupService>.Instance, _writer) { IsSandboxed = true };
        (await sandboxed.CreateAsync([], "password", Token))!.MissingIncludes.ShouldBe([.._archive.MissingIncludes, HomePath("missing", "ssh")]);
    }

    [AvaloniaFact]
    public async Task Backup_ContainsTheCertificateOfEachKey()
    {
        var certificate = "ssh-ed25519-cert-v01@openssh.com AAAA user\n"u8.ToArray();
        await CreateKeyAsync(HomePath(".ssh", "id_test"));
        await CreateKeyAsync(HomePath("work", "id_test"));
        await CreateKeyAsync(HomePath(".ssh", "id_other"));
        await CreateKeyAsync(HomePath(".ssh", "id_other-cert"));
        await File.WriteAllBytesAsync(HomePath("work", "id_test-cert.pub"), certificate, Token);

        using var backup = await ReadAsync(await SaveAsync());

        backup.Keys.Select(key => key.FileName).ShouldBe(["id_test", "id_test", "id_other", "id_other-cert"]);
        // "id_other-cert.pub" is the public key of another key.
        backup.Keys.Select(key => key.Certificate).ShouldBe([null, certificate, null, null]);
        backup.Keys[3].PublicKey.ShouldNotBeNull();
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

    [Theory]
    [InlineData("include/../rc")]
    [InlineData("include/a/../../../.profile")]
    [InlineData("include//etc/ssh/ssh_config")]
    [InlineData("include/")]
    [InlineData("include/rc")]
    [InlineData("include/RC")]
    [InlineData("include/authorized_keys")]
    [InlineData("other/file")]
    public async Task Read_IncludedFileWithForbiddenPath_IsIgnored(string entryName)
    {
        await WriteArchiveAsync("touch x", (entryName, ZipEncryptionMethod.Aes256), ("include/conf.d/work", ZipEncryptionMethod.Aes256));

        using var backup = await ReadAsync("password");

        backup.Files.ShouldHaveSingleItem().TargetPath.ShouldBe(HomePath(".ssh", "conf.d", "work"));
    }

    [Theory]
    [InlineData(@"include/..\..\x")]
    [InlineData("include/rc.")]
    [InlineData("include/rc ")]
    [InlineData("include/C:/x")]
    [InlineData("include/rc::$DATA")]
    public async Task Read_IncludedFileWithForbiddenPathOnWindows_IsIgnored(string entryName)
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows treats these characters differently.");
        await WriteArchiveAsync("touch x", (entryName, ZipEncryptionMethod.Aes256));

        using var backup = await ReadAsync("password");

        backup.Files.ShouldBeEmpty();
    }

    [Fact]
    public async Task Restore_IncludedFile_CreatesPrivateDirectories()
    {
        var path = HomePath(".ssh", "conf.d", "work", "hosts");

        await _service.RestoreAsync(new SshBackupFile("conf.d/work/hosts", path, "User x\n"u8.ToArray()));

        (await File.ReadAllTextAsync(path, Token)).ShouldBe("User x\n");
        if (OperatingSystem.IsWindows()) return;
        const UnixFileMode ownerOnly = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;
        File.GetUnixFileMode(HomePath(".ssh", "conf.d")).ShouldBe(ownerOnly);
        File.GetUnixFileMode(HomePath(".ssh", "conf.d", "work")).ShouldBe(ownerOnly);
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
        await File.WriteAllBytesAsync(BackupPath, (_archive = (await _service.CreateAsync(_keys, password, Token)).ShouldNotBeNull()).Content, Token);
        return password;
    }

    private Task<SshBackup> ReadAsync(string password) => _service.ReadAsync(BackupPath, Encoding.UTF8.GetBytes(password), Token);

    private async Task WriteSshFileAsync(string name, string content)
    {
        var file = new FileInfo(HomePath([".ssh", ..name.Split('/')]));
        file.Directory!.Create();
        await File.WriteAllTextAsync(file.FullName, content, Token);
    }

    private Task WriteArchiveAsync(params (string Name, ZipEncryptionMethod Method)[] entries) =>
        WriteArchiveAsync("-----BEGIN OPENSSH PRIVATE KEY-----\n", entries);

    private async Task WriteArchiveAsync(string content, params (string Name, ZipEncryptionMethod Method)[] entries)
    {
        await using var stream = File.Create(BackupPath);
        await using var archive = new ZipArchive(stream, ZipArchiveMode.Create);
        foreach (var (name, method) in entries)
        {
            var entry = method is ZipEncryptionMethod.None ? archive.CreateEntry(name) : archive.CreateEntry(name, "password", method);
            await using var writer = new StreamWriter(await entry.OpenAsync(Token));
            await writer.WriteAsync(content);
        }
    }
}
