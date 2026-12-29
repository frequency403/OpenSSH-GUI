using OpenSSH_GUI.Core.Extensions;
using Shouldly;
using Xunit;

namespace OpenSSH_GUI.Tests.Core.Extensions;

public sealed class PathExtensionsTests
{
    [Theory]
    [InlineData("file.json", true)]
    [InlineData("file.JSON", true)]
    [InlineData("file.txt", false)]
    public void IsJson_IgnoresCase(string path, bool expected) => Path.IsJson(path).ShouldBe(expected);

    [Theory]
    [InlineData("key.ppk", true)]
    [InlineData("key.PPK", true)]
    [InlineData("key.pub", false)]
    [InlineData("backupppk", false)]
    public void IsPuTTYKey_IgnoresCase(string path, bool expected) => Path.IsPuTTYKey(path).ShouldBe(expected);
}
