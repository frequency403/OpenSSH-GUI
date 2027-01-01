using Microsoft.Extensions.Logging.Abstractions;
using OpenSSH_GUI.Core.Lib.ServerKeys;
using OpenSSH_GUI.Core.Services;
using Shouldly;
using Xunit;

namespace OpenSSH_GUI.Tests.Core.Services;

public sealed class ServerKeyStoreTests : IDisposable
{
    private static readonly DateTimeOffset Yesterday = DateTimeOffset.Now.AddDays(-1);
    private static readonly ServerKey Laptop = new("fingerprint1", "ED25519", "me@laptop");
    private static readonly ServerKey Backup = new("fingerprint2", "RSA", string.Empty);

    private readonly DirectoryInfo _directory = Directory.CreateTempSubdirectory("osg-");

    private string FilePath => Path.Combine(_directory.FullName, "settings", "server-keys.json");
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public void Dispose() => _directory.Delete(true);

    [Fact]
    public async Task Save_ReplacesOnlyTheSameAccount_AndSurvivesARestart()
    {
        var store = CreateStore();
        await store.SaveAsync(new ServerKeyRecord("web", 22, "root", Yesterday, [Laptop, Backup]), Token);
        await store.SaveAsync(new ServerKeyRecord("web", 22, "deploy", Yesterday, [Laptop]), Token);
        await store.SaveAsync(new ServerKeyRecord("web", 2222, "root", Yesterday, [Laptop]), Token);

        await store.SaveAsync(new ServerKeyRecord("web", 22, "root", DateTimeOffset.Now, [Backup]), Token);

        var records = await CreateStore().GetAllAsync(Token);
        records.Select(record => record.Name).ShouldBe(["deploy@web", "root@web", "root@[web]:2222"]);
        records[1].SeenAt.ShouldBeGreaterThan(Yesterday);
        records[1].Keys.ShouldBe([Backup]);
        records[1].Contains(Laptop.Fingerprint).ShouldBeFalse();
    }

    [Fact]
    public async Task SaveLoginTest_ChangesOnlyTheTestedKey()
    {
        var store = CreateStore();
        var now = DateTimeOffset.Now;
        await store.SaveLoginTestAsync(Login(Laptop, Yesterday), true, Token);
        await store.SaveLoginTestAsync(Login(Backup, now), true, Token);

        var record = (await store.GetAllAsync(Token)).ShouldHaveSingleItem();
        record.GetSeenAt(Laptop.Fingerprint).ShouldBe(Yesterday);
        record.GetSeenAt(Backup.Fingerprint).ShouldBe(now);

        await store.SaveLoginTestAsync(Login(Backup, now), false, Token);
        record = (await store.GetAllAsync(Token)).ShouldHaveSingleItem();
        record.Keys.ShouldHaveSingleItem().Fingerprint.ShouldBe(Laptop.Fingerprint);
        record.SeenAt.ShouldBe(Yesterday);

        await store.SaveLoginTestAsync(Login(Laptop, now), false, Token);
        (await store.GetAllAsync(Token)).ShouldBeEmpty();

        static ServerKeyRecord Login(ServerKey key, DateTimeOffset seenAt) => new("github.com", 22, "git", seenAt, [key], true);
    }

    [Fact]
    public async Task Remove_KeepsTheOtherAccounts()
    {
        var store = CreateStore();
        var gone = new ServerKeyRecord("old", 22, "root", Yesterday, [Laptop]);
        await store.SaveAsync(gone, Token);
        await store.SaveAsync(new ServerKeyRecord("web", 22, "root", Yesterday, [Laptop]), Token);

        await store.RemoveAsync(gone, Token);

        (await store.GetAllAsync(Token)).ShouldHaveSingleItem().Host.ShouldBe("web");
    }

    [Theory]
    [InlineData("")]
    [InlineData("{ broken")]
    [InlineData("[null, {\"Host\": \"web\"}]")]
    public async Task DamagedFile_CountsAsEmptyAndIsReplaced(string content)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        await File.WriteAllTextAsync(FilePath, content, Token);
        var store = CreateStore();

        (await store.GetAllAsync(Token)).ShouldBeEmpty();
        await store.SaveAsync(new ServerKeyRecord("web", 22, "root", Yesterday, [Laptop]), Token);

        (await store.GetAllAsync(Token)).ShouldHaveSingleItem();
    }

    [Fact]
    public async Task File_IsOnlyReadableByTheUser()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows has no file mode.");
        await CreateStore().SaveAsync(new ServerKeyRecord("web", 22, "root", Yesterday, [Laptop]), Token);

#pragma warning disable CA1416
        File.GetUnixFileMode(FilePath).ShouldBe(UnixFileMode.UserRead | UnixFileMode.UserWrite);
#pragma warning restore CA1416
    }

    private ServerKeyStore CreateStore() =>
        new(NullLogger<ServerKeyStore>.Instance, new KeyFileWriterService(NullLogger<KeyFileWriterService>.Instance), FilePath);
}
