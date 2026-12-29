using OpenSSH_GUI.Core.Lib.KnownHosts;
using Shouldly;
using Xunit;

namespace OpenSSH_GUI.Tests.Core.Lib.KnownHosts;

public sealed class KnownHostsFileTests
{
    private const string Key = "AAAAC3NzaC1lZDI1NTE5AAAAIOMqqnkVzrm0SdG6UOoqKLsabgH5C9okWi0dh2l9GKJl";
    private const string OtherKey = "AAAAC3NzaC1lZDI1NTE5AAAAIJ7Zq4V9vJ0q0X2tQ0v0Zr3m8o8J5t2n4s6u8w0y2A4C";

    [Fact]
    public void ApplyTo_MarkedKey_RemovesOnlyThatLine()
    {
        const string content = $"# my servers\n\na ssh-ed25519 {Key} note\r\n@revoked a ssh-ed25519 {Key}\nb ssh-ed25519 {Key}";
        var file = KnownHostsFile.Parse(content);
        file.ChangesMade.ShouldBeFalse();

        Host(file, "a").Keys.ShouldHaveSingleItem().MarkedForDeletion = true;

        file.ChangesMade.ShouldBeTrue();
        file.ApplyTo(content).ShouldBe($"# my servers\n\n@revoked a ssh-ed25519 {Key}\nb ssh-ed25519 {Key}");
    }

    [Fact]
    public void ApplyTo_OneHostOfAList_KeepsTheOthers()
    {
        const string content = $"a,b,[c]:2222 ssh-ed25519 {Key} note\n";
        var file = KnownHostsFile.Parse(content);

        Host(file, "b").KeysDeletionSwitch();

        file.ApplyTo(content).ShouldBe($"a,[c]:2222 ssh-ed25519 {Key} note\n");
    }

    [Fact]
    public void ApplyTo_KeyAddedByAnotherProgram_IsKept()
    {
        var file = KnownHostsFile.Parse($"a ssh-ed25519 {Key}\n");
        Host(file, "a").KeysDeletionSwitch();

        file.ApplyTo($"a ssh-ed25519 {Key}\na ssh-ed25519 {OtherKey}\n").ShouldBe($"a ssh-ed25519 {OtherKey}\n");
    }

    [Theory]
    [InlineData("|1|F1E1KeoE/eEWhi10WpGv4OdiO6Y=|3988QV0VE8wmZL7suNrYQLITLCg=")]
    [InlineData("[example.com]:2222")]
    [InlineData("::1")]
    [InlineData("*.example.com")]
    [InlineData("a:x")]
    public void Parse_AnyHostNotation_ListsHostUnchanged(string host)
    {
        KnownHostsFile.Parse($"{host} ssh-ed25519 {Key}\n").KnownHosts.ShouldHaveSingleItem().Host.ShouldBe(host);
    }

    [Theory]
    [InlineData("ssh-ed25519", "ED25519")]
    [InlineData("ecdsa-sha2-nistp256", "ECDSA")]
    [InlineData("sk-ssh-ed25519@openssh.com", "ED25519 (FIDO2)")]
    [InlineData("ssh-dss", "DSA")]
    [InlineData("future-key", "future-key")]
    public void Parse_AnyKeyType_ListsKey(string algorithm, string expected)
    {
        KnownHostsFile.Parse($"a {algorithm} {Key}\n").KnownHosts[0].Keys[0].KeyType.ShouldBe(expected);
    }

    [Theory]
    [InlineData("")]
    [InlineData("# a comment with words\n")]
    [InlineData("@cert-authority *.example.com ssh-ed25519 " + Key)]
    [InlineData("incomplete ssh-ed25519\n")]
    public void Parse_LineWithoutHostKey_IsNotListed(string content) => KnownHostsFile.Parse(content).KnownHosts.ShouldBeEmpty();

    [Fact]
    public void Fingerprint_MatchesSshKeygen()
    {
        // ssh-keygen -lf for this key
        KnownHostsFile.Parse($"github.com ssh-ed25519 {Key}").KnownHosts[0].Keys[0].Fingerprint
            .ShouldBe("+DiY3wvvV6TuJJhbpZisF/zLDA0zPMSvHdkr4UvCOqU");
    }

    private static KnownHost Host(KnownHostsFile file, string name) => file.KnownHosts.Single(host => host.Host == name);
}
