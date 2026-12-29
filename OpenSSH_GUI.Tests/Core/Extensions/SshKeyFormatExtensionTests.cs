using OpenSSH_GUI.Core.Extensions;
using Shouldly;
using SshNet.Keygen;
using Xunit;

namespace OpenSSH_GUI.Tests.Core.Extensions;

public sealed class SshKeyFormatExtensionTests
{
    [Theory]
    [InlineData(SshKeyFormat.OpenSSH, "test.key", true, "test.key.pub")]
    [InlineData(SshKeyFormat.OpenSSH, "test.key.ppk", false, "test.key")]
    [InlineData(SshKeyFormat.PuTTYv3, "test.key", false, "test.key.ppk")]
    [InlineData(SshKeyFormat.PuTTYv3, "test.ppk", false, "test.ppk")]
    public void ChangeExtension_ReplacesOnlyKeyExtensions(SshKeyFormat format, string path, bool isPublic, string expected) =>
        format.ChangeExtension(path, isPublic).ShouldBe(expected);
}
