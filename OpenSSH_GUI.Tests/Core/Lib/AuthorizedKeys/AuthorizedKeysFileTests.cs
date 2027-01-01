using OpenSSH_GUI.Core.Lib.AuthorizedKeys;
using Shouldly;
using Xunit;

namespace OpenSSH_GUI.Tests.Core.Lib.AuthorizedKeys;

public sealed class AuthorizedKeysFileTests
{
    private const string Key = "AAAAC3NzaC1lZDI1NTE5AAAAIOMqqnkVzrm0SdG6UOoqKLsabgH5C9okWi0dh2l9GKJl";
    private const string OtherKey = "AAAAC3NzaC1lZDI1NTE5AAAAIJ7Zq4V9vJ0q0X2tQ0v0Zr3m8o8J5t2n4s6u8w0y2A4C";

    [Theory]
    [InlineData("ssh-ed25519 " + Key, "ED25519", "")]
    [InlineData("ssh-rsa " + Key + " Max on Laptop", "RSA", "Max on Laptop")]
    [InlineData("no-pty,command=\"echo \\\"a b\\\" ssh-rsa\" ssh-ed25519 " + Key + " backup", "ED25519", "backup")]
    [InlineData("  sk-ecdsa-sha2-nistp256@openssh.com   " + Key + "  key  ", "ECDSA (FIDO2)", "key")]
    public void Parse_AnyValidEntry_ListsKey(string line, string type, string comment)
    {
        var key = AuthorizedKeysFile.Parse(line).AuthorizedKeys.ShouldHaveSingleItem();

        key.KeyType.ShouldBe(type);
        key.Comment.ShouldBe(comment);
        key.Blob.ShouldBe(Key);
    }

    [Fact]
    public void ApplyTo_MarkedKey_RemovesOnlyThatLine()
    {
        const string content = $"# admins\nssh-ed25519 {Key} a\n\nno-pty ssh-ed25519 {OtherKey} b\nnot a key\n";
        var file = AuthorizedKeysFile.Parse(content);
        file.ChangesMade.ShouldBeFalse();

        file.AuthorizedKeys[0].MarkedForDeletion = true;

        file.ChangesMade.ShouldBeTrue();
        file.ApplyTo(content).ShouldBe($"# admins\n\nno-pty ssh-ed25519 {OtherKey} b\nnot a key\n");
    }

    [Theory]
    [InlineData("", "ssh-ed25519 " + Key + " new\n")]
    [InlineData("# admins", "# admins\nssh-ed25519 " + Key + " new\n")]
    [InlineData("# admins\r\n", "# admins\r\nssh-ed25519 " + Key + " new\r\n")]
    public void ApplyTo_AddedKey_AppendsLine(string content, string expected)
    {
        var file = AuthorizedKeysFile.Parse(content);

        file.Add(AuthorizedKey.TryParse($"ssh-ed25519 {Key} new")!).ShouldBeTrue();

        file.ChangesMade.ShouldBeTrue();
        file.ApplyTo(content).ShouldBe(expected);
    }

    [Fact]
    public void Add_KeyWithOtherComment_IsRejected()
    {
        var file = AuthorizedKeysFile.Parse($"ssh-ed25519 {Key} a");

        file.Add(AuthorizedKey.TryParse($"ssh-ed25519 {Key} b")!).ShouldBeFalse();

        file.ChangesMade.ShouldBeFalse();
    }

    [Fact]
    public void ApplyTo_AddedKeyMarkedForDeletion_ChangesNothing()
    {
        var file = AuthorizedKeysFile.Parse(string.Empty);
        file.Add(AuthorizedKey.TryParse($"ssh-ed25519 {Key}")!);

        file.AuthorizedKeys[0].MarkedForDeletion = true;

        file.ChangesMade.ShouldBeFalse();
        file.ApplyTo(string.Empty).ShouldBeEmpty();
    }

    /// <summary>Without the options, the new key would be allowed to do more than the old one.</summary>
    [Fact]
    public void AddReplacement_OldKeyHasOptions_TakesThemOver()
    {
        var content = $"from=\"10.0.0.0/8,!10.0.0.1\",command=\"echo \\\"cert-authority\\\"\" ssh-ed25519 {Key} old\n";
        var file = AuthorizedKeysFile.Parse(content);

        file.AddReplacement(AuthorizedKey.TryParse($"ssh-ed25519 {Key}")!, AuthorizedKey.TryParse($"ssh-ed25519 {OtherKey} new")!).ShouldBeTrue();

        file.ApplyTo(content).ShouldBe($"{content}from=\"10.0.0.0/8,!10.0.0.1\",command=\"echo \\\"cert-authority\\\"\" ssh-ed25519 {OtherKey} new\n");
    }

    [Theory]
    [InlineData("")]
    [InlineData("cert-authority,principals=\"admin\" ssh-ed25519 " + Key + " ca\n")]
    public void AddReplacement_OldKeyCannotLogIn_AddsNothing(string content)
    {
        var file = AuthorizedKeysFile.Parse(content);

        file.AddReplacement(AuthorizedKey.TryParse($"ssh-ed25519 {Key}")!, AuthorizedKey.TryParse($"ssh-ed25519 {OtherKey}")!).ShouldBeFalse();

        file.ApplyTo(content).ShouldBe(content);
    }

    [Fact]
    public void MarkForDeletion_KeyIsAlsoACertificateAuthority_KeepsThatEntry()
    {
        var authority = $"cert-authority ssh-ed25519 {Key} ca\n";
        var content = $"{authority}ssh-ed25519 {Key} a\nno-pty ssh-ed25519 {Key} b\n";
        var file = AuthorizedKeysFile.Parse(content);

        file.MarkForDeletion(AuthorizedKey.TryParse($"ssh-ed25519 {Key}")!).Count.ShouldBe(2);

        file.ApplyTo(content).ShouldBe(authority);
    }
}
