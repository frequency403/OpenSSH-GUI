using OpenSSH_GUI.SshConfig.Editing;
using Shouldly;
using Xunit;

namespace OpenSSH_GUI.Tests.SshConfig;

public sealed class SshdConfigTextEditorTests
{
    private const string Main = "/etc/ssh/sshd_config";
    private const string DropIn = "/etc/ssh/sshd_config.d/50-cloud-init.conf";

    [Theory]
    // The first line counts, everything else in the file stays.
    [InlineData("port 22 # default\n  PermitRootLogin = yes\t# later\nPermitRootLogin no\n", "PermitRootLogin", "no",
        "port 22 # default\n  PermitRootLogin = no\t# later\nPermitRootLogin no\n")]
    // A new line goes below its commented default.
    [InlineData("#Port 22\n#PasswordAuthentication yes\n\nFutureKeyword abc\n", "PasswordAuthentication", "no",
        "#Port 22\n#PasswordAuthentication yes\nPasswordAuthentication no\n\nFutureKeyword abc\n")]
    // A Match block applies to some connections only.
    [InlineData("UsePAM yes\n\n# guests\nMatch User guest\n  X11Forwarding no\n", "X11Forwarding", "yes",
        "UsePAM yes\nX11Forwarding yes\n\n# guests\nMatch User guest\n  X11Forwarding no\n")]
    [InlineData("UsePAM yes", "MaxAuthTries", "3", "UsePAM yes\nMaxAuthTries 3\n")]
    [InlineData("Port 22\r\nUsePAM yes\r\n", "MaxAuthTries", "3", "Port 22\r\nUsePAM yes\r\nMaxAuthTries 3\r\n")]
    // An empty value brings the default back, also if later lines set it.
    [InlineData("MaxAuthTries 3\nUsePAM yes\nMaxAuthTries 5\n", "MaxAuthTries", "", "UsePAM yes\n")]
    // sshd adds the lines of these keywords up.
    [InlineData("Port 22\nUsePAM yes\nPort 2222\n", "Port", "22 443", "Port 22\nPort 443\nUsePAM yes\n")]
    [InlineData("AllowUsers a b\nAllowUsers c\n", "AllowUsers", "a c", "AllowUsers a c\n")]
    [InlineData("ChallengeResponseAuthentication yes\n", "KbdInteractiveAuthentication", "no", "ChallengeResponseAuthentication no\n")]
    public void Set_ChangesOnlyTheLineThatCounts(string text, string keyword, string value, string expected)
    {
        var files = SshdConfigTextEditor.Set([new SshdConfigFile(Main, text)], keyword, value);

        files.ShouldHaveSingleItem().Text.ShouldBe(expected);
        SshdConfigTextEditor.Find(files, keyword)?.Text.ShouldBe(value);
    }

    [Theory]
    [InlineData("Include /etc/ssh/sshd_config.d/*.conf\nPasswordAuthentication no\n", true)]
    [InlineData("Include sshd_config.d/*.conf\nPasswordAuthentication no\n", true)]
    [InlineData("PasswordAuthentication no\nInclude /etc/ssh/sshd_config.d/*.conf\n", false)]
    [InlineData("Include /etc/ssh/other.d/*.conf\nPasswordAuthentication no\n", false)]
    public void Set_WithInclude_ChangesTheFileThatSshdReadsFirst(string main, bool isDropIn)
    {
        SshdConfigFile[] files = [new(Main, main), new(DropIn, "PasswordAuthentication yes\n")];
        SshdConfigTextEditor.Find(files, "passwordauthentication")!.Path.ShouldBe(isDropIn ? DropIn : Main);

        var changed = SshdConfigTextEditor.Set(files, "PasswordAuthentication", "prohibited");

        changed[0].Text.ShouldBe(isDropIn ? main : main.Replace("PasswordAuthentication no", "PasswordAuthentication prohibited"));
        changed[1].Text.ShouldBe(isDropIn ? "PasswordAuthentication prohibited\n" : "PasswordAuthentication yes\n");
    }

    [Theory]
    [InlineData("no\nPermitRootLogin yes")]
    [InlineData("no # comment")]
    public void Set_ValueThatIsMoreThanAValue_Throws(string value) =>
        Should.Throw<ArgumentException>(() => SshdConfigTextEditor.Set([new SshdConfigFile(Main, string.Empty)], "MaxAuthTries", value));
}
