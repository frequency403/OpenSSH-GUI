using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.FileProviders;
using OpenSSH_GUI.SshConfig.Extensions;
using OpenSSH_GUI.SshConfig.Models;
using Shouldly;
using Xunit;

namespace OpenSSH_GUI.Tests.SshConfig;

/// <summary>Reads files in the way the application does: through the configuration provider into <see cref="SshConfiguration" />.</summary>
public sealed class SshConfigurationTests : IDisposable
{
    private readonly DirectoryInfo _directory = Directory.CreateTempSubdirectory("osg-");

    public void Dispose() => _directory.Delete(true);

    [Fact]
    public void AddSshConfig_BindsGlobalHostsAndBlocksInFileOrder()
    {
        var configuration = Bind("""
                                 User everyone

                                 Host web web.example.com
                                     HostName 10.0.0.1
                                     Port 2222
                                     IdentityFile ~/.ssh/first
                                     IdentityFile ~/.ssh/second
                                     ProxyJump bastion
                                     LocalForward 8080 localhost:80
                                     Compression yes

                                 Match user root
                                     IdentityFile ~/.ssh/root

                                 Host nas
                                 """);

        configuration.Global.User.ShouldBe("everyone");
        configuration.Hosts.Select(host => host.Patterns).ShouldBe([["web", "web.example.com"], ["nas"]]);
        configuration.Blocks.Count.ShouldBe(3);
        configuration.Blocks[1].IdentityFiles.ShouldBe(["~/.ssh/root"]);
        var web = configuration.Hosts[0];
        web.HostName.ShouldBe("10.0.0.1");
        web.User.ShouldBeNull();
        web.Port.ShouldBe(2222);
        web.IdentityFiles.ShouldBe(["~/.ssh/first", "~/.ssh/second"]);
        web.ProxyJump.ShouldBe("bastion");
        web.LocalForwards.ShouldBe(["8080 localhost:80"]);
    }

    [Fact]
    public void AddSshConfig_RepeatedKeyword_UsesTheFirstValueAsOpenSsh()
    {
        var host = Bind("Host web\n  HostName first\n  HostName second\n  User first\n  User second\n  Port 1\n  Port 2\n").Hosts.ShouldHaveSingleItem();

        host.HostName.ShouldBe("first");
        host.User.ShouldBe("first");
        host.Port.ShouldBe(1);
    }

    [Fact]
    public void AddSshConfig_InvalidPort_KeepsTheOtherSettings()
    {
        var host = Bind("Host web\n  Port invalid\n  User alice\n").Hosts.ShouldHaveSingleItem();

        host.Port.ShouldBeNull();
        host.User.ShouldBe("alice");
    }

    [Fact]
    public void AddSshConfig_ExtensiveUserConfig_FindsHostsAndKeys()
    {
        var files = new EmbeddedFileProvider(typeof(SshConfigurationTests).Assembly, "OpenSSH_GUI.Tests.Assets.Testfiles");

        var configuration = Bind(new ConfigurationBuilder().AddSshConfig(files, "ssh_config_personal", false, false));

        configuration.Hosts.Single(host => host.Patterns.Contains("prod-web-01")).HostName.ShouldBe("10.10.1.11");
        configuration.Hosts.Single(host => host.Patterns.Contains("github.com")).IdentityFiles.ShouldBe(["~/.ssh/keys/github_ed25519"]);
        configuration.Hosts.Single(host => host.Patterns.Contains("192.168.*")).Patterns.ShouldBe(["10.*", "172.16.*", "192.168.*"]);
    }

    [Fact]
    public void AddSshConfig_MissingOptionalFile_IsEmpty() =>
        new ConfigurationBuilder().AddSshConfig(Path.Combine(_directory.FullName, "missing"), true).Build()
            .GetSection("SshConfig").Exists().ShouldBeFalse();

    private SshConfiguration Bind(string content)
    {
        var path = Path.Combine(_directory.FullName, "config");
        File.WriteAllText(path, content);
        return Bind(new ConfigurationBuilder().AddSshConfig(path));
    }

    private static SshConfiguration Bind(IConfigurationBuilder builder) =>
        builder.Build().GetSection("SshConfig").Get<SshConfiguration>().ShouldNotBeNull();
}
