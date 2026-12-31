using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using OpenSSH_GUI.Core.Configuration;
using OpenSSH_GUI.Core.Interfaces;
using OpenSSH_GUI.Core.Lib.Keys;
using OpenSSH_GUI.Core.Lib.Misc;
using OpenSSH_GUI.SshConfig.Extensions;
using Shouldly;
using Xunit;

namespace OpenSSH_GUI.Tests.Core.Lib.Misc;

/// <summary>Checks how keys of the SSH configuration and keys of the lookup paths are combined.</summary>
[Collection(HomeDirectoryCollection.Name)]
public sealed class DirectoryCrawlerTests : IDisposable
{
    private readonly DirectoryInfo _home = Directory.CreateTempSubdirectory("osg-");
    private readonly string? _originalHome = Environment.GetEnvironmentVariable("HOME");

    public DirectoryCrawlerTests()
    {
        Environment.SetEnvironmentVariable("HOME", _home.FullName);
        Directory.CreateDirectory(LookupPath);
    }

    private string LookupPath => Path.Combine(_home.FullName, ".ssh");

    public void Dispose()
    {
        Environment.SetEnvironmentVariable("HOME", _originalHome);
        _home.Delete(true);
    }

    [Fact]
    public async Task Search_KeyOfTheSshConfig_IsFoundOnceAndMarked()
    {
        var shared = CreateKey(LookupPath, "id_shared");
        var other = CreateKey(LookupPath, "id_other");
        var outside = CreateKey(_home.CreateSubdirectory("my keys").FullName, "id_outside");
        var missing = Path.Combine(_home.FullName, "missing");

        var sources = await SearchAsync(
            $"IdentityFile \"{outside}\"\nHost a\n  IdentityFile \"{shared}\"\n  IdentityFile \"{missing}\"\nMatch user b\n  IdentityFile \"{shared}\"\n");

        sources.ShouldBe(
            [SshKeyFileSource.FromConfig(shared), SshKeyFileSource.FromConfig(outside), SshKeyFileSource.FromDisk(other)],
            ignoreOrder: true);
    }

    [Fact]
    public async Task Search_IdentityFileWithTilde_IsFoundInTheHomeDirectory()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows does not read the home directory from a variable.");
        var key = CreateKey(_home.CreateSubdirectory("keys").FullName, "id_work");

        (await SearchAsync("Host a\n  IdentityFile ~/keys/id_work\n")).ShouldBe([SshKeyFileSource.FromConfig(key)]);
    }

    [Fact]
    public async Task Search_InTheSandbox_ReportsKeysThatThePackageCannotAccess()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows does not read the home directory from a variable.");
        CreateKey(LookupPath, "id_visible");
        var invisible = Path.Combine(_home.FullName, "keys", "id_work");
        var crawler = await CreateCrawlerAsync(
            $"IdentityFile {invisible}\nHost a\n  IdentityFile {invisible}\n  IdentityFile {Path.Combine(LookupPath, "id_deleted")}\n  IdentityFile {Path.Combine(_home.FullName, "keys", "%h")}\n",
            true);

        await SearchAsync(crawler);
        await SearchAsync(crawler);

        crawler.UnreachableKeyFiles.ShouldBe([invisible]);
    }

    private static string CreateKey(string directory, string name)
    {
        var path = Path.Combine(directory, name);
        File.WriteAllText(path, "-----BEGIN OPENSSH PRIVATE KEY-----\n");
        return path;
    }

    private async Task<SshKeyFileSource[]> SearchAsync(string sshConfig) => await SearchAsync(await CreateCrawlerAsync(sshConfig, false));

    private static ValueTask<SshKeyFileSource[]> SearchAsync(DirectoryCrawler crawler) =>
        crawler.GetPossibleKeyFilesOnDiskAsyncEnumerable(TestContext.Current.CancellationToken).ToArrayAsync(TestContext.Current.CancellationToken);

    private async Task<DirectoryCrawler> CreateCrawlerAsync(string sshConfig, bool isSandboxed)
    {
        var configPath = Path.Combine(_home.FullName, "ssh_config");
        await File.WriteAllTextAsync(configPath, sshConfig, TestContext.Current.CancellationToken);
        var configuration = Substitute.For<IMutableConfiguration<ApplicationConfiguration>>();
        configuration.Current.Returns(new ApplicationConfiguration
        {
            LookupPaths = [LookupPath],
            PreferredTheme = default,
            LogLevel = default,
            FontSize = 14,
            LoggerConfiguration = LoggerConfiguration.Default,
            GitHosts = []
        });
        return new DirectoryCrawler(
            NullLogger<DirectoryCrawler>.Instance, new ConfigurationBuilder().AddSshConfig(configPath).Build(), configuration)
        {
            IsSandboxed = isSandboxed
        };
    }
}
