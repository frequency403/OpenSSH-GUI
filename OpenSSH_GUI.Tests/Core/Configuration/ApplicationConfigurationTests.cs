using System.Text.Json.Nodes;
using OpenSSH_GUI.Core.Configuration;
using OpenSSH_GUI.Core.Enums;
using Shouldly;
using Xunit;

namespace OpenSSH_GUI.Tests.Core.Configuration;

public sealed class ApplicationConfigurationTests : IDisposable
{
    private readonly DirectoryInfo _directory = Directory.CreateTempSubdirectory("osg-");
    private string FilePath => Path.Combine(_directory.FullName, "app", "settings.json");

    public void Dispose() => _directory.Delete(true);

    [Fact]
    public void LoadOrRepair_WithoutFile_WritesDefaults()
    {
        ApplicationConfiguration.LoadOrRepair(FilePath).FontSize.ShouldBe(14);

        File.Exists(FilePath).ShouldBeTrue();
    }

    [Theory]
    [InlineData("")]
    [InlineData("{ \"FontSize\": ")]
    [InlineData("[]")]
    [InlineData("{ \"PreferredTheme\": \"Purple\" }")]
    [InlineData("{ \"LookupPaths\": 5 }")]
    public void LoadOrRepair_UnreadableFile_IsReplacedAndKept(string content)
    {
        Write(content);

        ApplicationConfiguration.LoadOrRepair(FilePath).LookupPaths.ShouldNotBeEmpty();

        File.ReadAllText($"{FilePath}.invalid").ShouldBe(content);
        ApplicationConfiguration.LoadOrRepair(FilePath).FontSize.ShouldBe(14);
    }

    [Fact]
    public void LoadOrRepair_MissingSetting_KeepsTheOthers()
    {
        Write("{ \"PreferredTheme\": \"Light\", \"LookupPaths\": [ \"/keys\" ] }");

        var configuration = ApplicationConfiguration.LoadOrRepair(FilePath);

        configuration.PreferredTheme.ShouldBe(ThemeVariant.Light);
        configuration.LookupPaths.ShouldBe(["/keys"]);
        JsonNode.Parse(File.ReadAllText(FilePath))!["FontSize"]!.GetValue<double>().ShouldBe(14);
    }

    /// <summary>Settings of older versions have no Git hosts, and an entry edited by hand must not prevent the start.</summary>
    [Theory]
    [InlineData("{}", "GitHub", "GitLab")]
    [InlineData("{ \"GitHosts\": [] }")]
    [InlineData(
        """
        { "GitHosts": [
          { "Name": "No scheme", "HostName": "a.example.com", "KeyPage": "a.example.com/keys" },
          { "Name": "Program", "HostName": "a.example.com", "KeyPage": "file:///bin/sh" },
          { "Name": "Host", "HostName": "a.example.com -x", "KeyPage": "https://a.example.com/keys" },
          { "Name": "Port", "HostName": "a.example.com", "KeyPage": "https://a.example.com/keys", "Port": 70000 },
          { "Name": "Incomplete" },
          null,
          { "Name": "Valid", "HostName": "a.example.com", "KeyPage": "https://a.example.com/keys", "Provider": "Unknown" }
        ] }
        """, "Valid")]
    public void LoadOrRepair_GitHosts_OnlyKeepsUsableOnes(string content, params string[] expected)
    {
        Write(content);

        ApplicationConfiguration.LoadOrRepair(FilePath).GitHosts.Select(host => host.Name).ShouldBe(expected);
        ApplicationConfiguration.LoadOrRepair(FilePath).GitHosts.Select(host => host.Name).ShouldBe(expected);
    }

    [Theory]
    [InlineData(2, 8)]
    [InlineData(10, 10)]
    [InlineData(500, 48)]
    public void LoadOrRepair_FontSize_StaysReadable(double fontSize, double expected)
    {
        Write($"{{ \"FontSize\": {fontSize} }}");

        ApplicationConfiguration.LoadOrRepair(FilePath).FontSize.ShouldBe(expected);
    }

    private void Write(string content)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        File.WriteAllText(FilePath, content);
    }
}
