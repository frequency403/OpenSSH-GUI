using OpenSSH_GUI.Core.Enums;
using OpenSSH_GUI.Core.Extensions;
using Shouldly;
using Xunit;

namespace OpenSSH_GUI.Tests.Core.Extensions;

public sealed class SshConfigFilesExtensionTests
{
    [Theory]
    [InlineData(SshConfigFiles.Config, PlatformID.Win32NT, @"%USERPROFILE%\.ssh\config")]
    [InlineData(SshConfigFiles.Config, PlatformID.Unix, "%HOME%/.ssh/config")]
    [InlineData(SshConfigFiles.Sshd_Config, PlatformID.Win32NT, @"%PROGRAMDATA%\ssh\sshd_config")]
    [InlineData(SshConfigFiles.Sshd_Config, PlatformID.Unix, "/etc/ssh/sshd_config")]
    public void GetPathOfFile_Unresolved_UsesTheDirectoryOfThePlatform(SshConfigFiles file, PlatformID platform, string expected) =>
        file.GetPathOfFile(false, platform).ShouldBe(expected);
}
