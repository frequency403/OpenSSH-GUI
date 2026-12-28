using OpenSSH_GUI.SshConfig.Editing;
using OpenSSH_GUI.SshConfig.Exceptions;
using OpenSSH_GUI.SshConfig.Parsers;
using Shouldly;
using Xunit;

namespace OpenSSH_GUI.Tests.SshConfig;

public sealed class SshConfigTextEditorTests
{
    [Fact]
    public void AddHost_WithWildcardBlock_InsertsBeforeItAndKeepsEverythingElse()
    {
        const string text = "Include conf.d/*\n\nHost a # first\n  User x\n\n# defaults\nHost *\n  User fallback\n";

        var result = SshConfigTextEditor.AddHost(text, new SshHostEntry("b", "b.example.com", "root", 2222, "~/.ssh/id_b"));

        result.ShouldBe(
            "Include conf.d/*\n\nHost a # first\n  User x\n\n"
            + "Host b\n    HostName b.example.com\n    User root\n    Port 2222\n    IdentityFile ~/.ssh/id_b\n\n"
            + "# defaults\nHost *\n  User fallback\n");
    }

    [Theory]
    [InlineData("Match user x\n  Port 1\n", "Host b\n\nMatch user x\n  Port 1\n")]
    [InlineData("Host a\n  Port 1\n", "Host a\n  Port 1\n\nHost b\n")]
    [InlineData("Host a\r\n  Port 1\r\n", "Host a\r\n  Port 1\r\n\r\nHost b\r\n")]
    [InlineData("Host=*.lan\n  Port 1", "Host b\n\nHost=*.lan\n  Port 1")]
    public void AddHost_PlacesBlockByPrecedenceAndKeepsLineEndings(string text, string expected) =>
        SshConfigTextEditor.AddHost(text, new SshHostEntry("b")).ShouldBe(expected);

    [Fact]
    public void AddHost_WithSpaceInIdentityFile_CanBeParsed()
    {
        var text = SshConfigTextEditor.AddHost(string.Empty, new SshHostEntry("b", IdentityFile: "/home/my user/id"));

        SshConfigParser.Parse(text).HostBlocks.Single().GetEntry("IdentityFile")!.Value.ShouldBe("/home/my user/id");
    }

    [Theory]
    [InlineData("")]
    [InlineData("a b")]
    [InlineData("a\nProxyCommand evil")]
    [InlineData("a#b")]
    [InlineData("a\"b")]
    public void AddHost_WithInvalidAlias_Throws(string alias) =>
        Should.Throw<ArgumentException>(() => SshConfigTextEditor.AddHost(string.Empty, new SshHostEntry(alias)));

    [Fact]
    public void AddHost_WithLineBreakInHostName_Throws() =>
        Should.Throw<ArgumentException>(() => SshConfigTextEditor.AddHost(string.Empty, new SshHostEntry("a", "h\nProxyCommand x")));

    [Theory]
    [InlineData("b", true)]
    [InlineData("comment", false)]
    [InlineData("User", false)]
    public void ContainsHost_OnlyMatchesDeclaredPatterns(string alias, bool expected) =>
        SshConfigTextEditor.ContainsHost("Host a \"b\" # comment\n  User x\n", alias).ShouldBe(expected);

    [Fact]
    public void Validate_WithUnterminatedQuote_ReportsLine() =>
        Should.Throw<SshConfigParseException>(() => SshConfigTextEditor.Validate("Host a\n  User \"x\n")).Line.ShouldBe(2);
}
