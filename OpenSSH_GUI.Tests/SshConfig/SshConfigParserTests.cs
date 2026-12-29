using OpenSSH_GUI.SshConfig.Exceptions;
using OpenSSH_GUI.SshConfig.Models;
using OpenSSH_GUI.SshConfig.Options;
using OpenSSH_GUI.SshConfig.Parsers;
using Shouldly;
using Xunit;

namespace OpenSSH_GUI.Tests.SshConfig;

public sealed class SshConfigParserTests : IDisposable
{
    private readonly DirectoryInfo _directory = Directory.CreateTempSubdirectory("osg-");

    public void Dispose() => _directory.Delete(true);

    [Fact]
    public void Parse_SystemWideClientConfig_ReadsTheDefaultsOfAllHosts()
    {
        var document = SshConfigParser.Parse(ReadTestFile("ssh_config_global"));

        document.HostBlocks.ShouldContain(block => block.Patterns.Contains("*") && block.GetEntry("ConnectTimeout")!.Value == "20");
    }

    [Fact]
    public void Parse_ServerConfig_ReadsGlobalAndMatchEntries()
    {
        var document = SshConfigParser.Parse(ReadTestFile("sshd_config_server"));

        document.GetGlobalEntries("Port").Select(entry => entry.Value).ShouldBe(["22", "2222"]);
        document.MatchBlocks
            .Single(block => block.Criteria.Any(criterion => criterion is { Kind: SshMatchCriterionKind.User, Pattern: "deploy" }))
            .GetEntry("AllowTcpForwarding")!.Value.ShouldBe("no");
    }

    [Theory]
    [InlineData("User alice")]
    [InlineData("  \tUSER   alice  ")]
    [InlineData("user=alice")]
    [InlineData("User = alice")]
    [InlineData("User \"alice\"")]
    [InlineData("User alice # not bob")]
    [InlineData("# User bob\n\nUser alice\n")]
    public void Parse_AnyNotation_ReadsTheSameEntry(string line)
    {
        var entry = SshConfigParser.Parse(line).GetGlobalEntries().ShouldHaveSingleItem();

        entry.Key.ShouldBe("User");
        entry.Values.ShouldBe(["alice"]);
    }

    [Fact]
    public void Parse_Blocks_OwnTheEntriesUpToTheNextHeader()
    {
        var document = SshConfigParser.Parse("ForwardAgent no\nHost a \"b c\" # comment\n  User x\n\n  Port 1\nHost d\n  User y\n");

        document.GetGlobalEntries().ShouldHaveSingleItem().Key.ShouldBe("ForwardAgent");
        var blocks = document.HostBlocks.ToArray();
        blocks.Length.ShouldBe(2);
        blocks[0].Patterns.ShouldBe(["a", "b c"]);
        blocks[0].GetEntries().Select(entry => $"{entry.Key} {entry.Value}").ShouldBe(["User x", "Port 1"]);
        blocks[1].Patterns.ShouldBe(["d"]);
        blocks[1].GetEntries().Select(entry => $"{entry.Key} {entry.Value}").ShouldBe(["User y"]);
    }

    [Fact]
    public void Parse_EmptyContent_HasNoEntries()
    {
        var document = SshConfigParser.Parse(string.Empty);

        document.GetGlobalEntries().ShouldBeEmpty();
        document.Blocks.ShouldBeEmpty();
    }

    [Fact]
    public void Parse_Include_InsertsTheFilesInNameOrder()
    {
        var files = _directory.CreateSubdirectory("conf.d").FullName;
        File.WriteAllText(Path.Combine(files, "20-b"), "Host b\n");
        File.WriteAllText(Path.Combine(files, "10-a"), "User included\nHost a\n");
        var options = new SshConfigParserOptions { IncludeBasePath = _directory.FullName };

        var document = SshConfigParser.Parse("Include conf.d/*\nHost c\n", options);

        document.GetGlobalEntries("User").ShouldHaveSingleItem().Value.ShouldBe("included");
        document.HostBlocks.Select(block => block.Patterns.Single()).ShouldBe(["a", "b", "c"]);
    }

    [Fact]
    public void Parse_FileThatIncludesItself_Throws()
    {
        File.WriteAllText(Path.Combine(_directory.FullName, "recursive"), "Include recursive");
        var options = new SshConfigParserOptions { IncludeBasePath = _directory.FullName };

        Should.Throw<SshConfigParseException>(() => SshConfigParser.Parse("Include recursive", options));
    }

    [Theory]
    [InlineData("host example.com", SshMatchCriterionKind.Host, "example.com", false)]
    [InlineData("!host example.com", SshMatchCriterionKind.Host, "example.com", true)]
    [InlineData("host=example.com", SshMatchCriterionKind.Host, "example.com", false)]
    [InlineData("localuser bob", SshMatchCriterionKind.LocalUser, "bob", false)]
    [InlineData("address 10.0.0.0/8", SshMatchCriterionKind.Address, "10.0.0.0/8", false)]
    [InlineData("sessiontype shell", SshMatchCriterionKind.SessionType, "shell", false)]
    [InlineData("command \"scp *\"", SshMatchCriterionKind.Command, "scp *", false)]
    [InlineData("version OpenSSH_10*", SshMatchCriterionKind.Version, "OpenSSH_10*", false)]
    [InlineData("invalid-user", SshMatchCriterionKind.InvalidUser, null, false)]
    [InlineData("all", SshMatchCriterionKind.All, null, false)]
    public void Parse_MatchCriterion_FollowsOpenSsh(string text, SshMatchCriterionKind kind, string? pattern, bool negated)
    {
        var criterion = SshConfigParser.Parse($"Match {text}\n  User x\n").MatchBlocks.ShouldHaveSingleItem().Criteria.ShouldHaveSingleItem();

        criterion.Kind.ShouldBe(kind);
        criterion.Pattern.ShouldBe(pattern);
        criterion.IsNegated.ShouldBe(negated);
    }

    [Fact]
    public void Parse_SeveralMatchCriteria_KeepsTheirOrder() =>
        SshConfigParser.Parse("Match host example.com user root port 22").MatchBlocks.ShouldHaveSingleItem().Criteria
            .Select(criterion => (criterion.Kind, criterion.Pattern))
            .ShouldBe([(SshMatchCriterionKind.Host, "example.com"), (SshMatchCriterionKind.User, "root"), (SshMatchCriterionKind.Port, "22")]);

    [Theory]
    [InlineData("Match")]
    [InlineData("Match unknown criteria")]
    [InlineData("Match host")]
    [InlineData("User \"alice")]
    public void Parse_InvalidLine_ReportsItsNumber(string line) =>
        Should.Throw<SshConfigParseException>(() => SshConfigParser.Parse($"# comment\n{line}\n")).Line.ShouldBe(2);

    private static string ReadTestFile(string name)
    {
        using var stream = typeof(SshConfigParserTests).Assembly.GetManifestResourceStream($"OpenSSH_GUI.Tests.Assets.Testfiles.{name}").ShouldNotBeNull();
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
