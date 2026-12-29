using OpenSSH_GUI.Core.Extensions;
using Shouldly;
using Xunit;

namespace OpenSSH_GUI.Tests.Core.Extensions;

/// <summary>Checks the paths of <c>IdentityFile</c> that start with a tilde.</summary>
public sealed class ResolvePathTests
{
    private static string OwnHome => Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

    [Fact]
    public void ResolvePath_Tilde_IsTheOwnHomeDirectory()
    {
        "~".ResolvePath().ShouldBe(OwnHome);
        "~/.ssh/id".ResolvePath().ShouldBe(Path.Combine(OwnHome, ".ssh", "id"));
        "~//id".ResolvePath().ShouldBe(Path.Combine(OwnHome, "id"));
    }

    [Fact]
    public void ResolvePath_OtherUser_IsTheHomeDirectoryOfThatUser()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows has no user root.");
        var home = OperatingSystem.IsMacOS() ? "/var/root" : "/root";

        "~root".ResolvePath().ShouldBe(home);
        "~root/.ssh/id".ResolvePath().ShouldBe($"{home}/.ssh/id");
    }

    [Fact]
    public void ResolvePath_UserNameOnWindows_IsTheProfileOfThatUser()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Unix is tested with the user root.");

        $@"~{Environment.UserName}\.ssh\id".ResolvePath().ShouldBe(Path.Combine(OwnHome, ".ssh", "id"), StringCompareShould.IgnoreCase);
    }

    [Fact]
    public void ResolvePath_UnknownUser_KeepsTheName() =>
        "~no-such-user/id".ResolvePath().ShouldBe(Path.Combine(Environment.CurrentDirectory, "~no-such-user", "id"));
}
