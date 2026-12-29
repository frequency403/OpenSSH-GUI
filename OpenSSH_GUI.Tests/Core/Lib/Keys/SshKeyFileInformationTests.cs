using OpenSSH_GUI.Core.Lib.Keys;
using Shouldly;
using SshNet.Keygen;
using Xunit;

namespace OpenSSH_GUI.Tests.Core.Lib.Keys;

public sealed class SshKeyFileInformationTests : IDisposable
{
    private readonly DirectoryInfo _directory = Directory.CreateTempSubdirectory("osg-");

    public void Dispose() => _directory.Delete(true);

    [Fact]
    public void OpenSshKey_BelongsToItsPublicKeyFile()
    {
        var path = CreateFile("id_rsa");

        var info = new SshKeyFileInformation(SshKeyFileSource.FromDisk(path));

        info.Exists.ShouldBeTrue();
        info.CurrentFormat.ShouldBe(SshKeyFormat.OpenSSH);
        info.PublicKeyFileName.ShouldBe($"{path}.pub");
        info.Files.Select(file => file.FullName).ShouldBe([path, $"{path}.pub"]);
        info.AvailableFormatsForConversion.ShouldBe([SshKeyFormat.PuTTYv2, SshKeyFormat.PuTTYv3], ignoreOrder: true);
        info.AvailableFormatsForConversion.ShouldContain(info.DefaultConversionFormat);
    }

    [Theory]
    [InlineData("PuTTY-User-Key-File-2: ssh-ed25519", SshKeyFormat.PuTTYv2, SshKeyFormat.PuTTYv3)]
    [InlineData("PuTTY-User-Key-File-3: ssh-ed25519", SshKeyFormat.PuTTYv3, SshKeyFormat.PuTTYv2)]
    public void PuttyKey_IsOneFileAndReadsItsVersion(string firstLine, SshKeyFormat format, SshKeyFormat otherVersion)
    {
        var path = CreateFile("id.ppk", $"{firstLine}\nEncryption: none\n");

        var info = new SshKeyFileInformation(SshKeyFileSource.FromDisk(path));

        info.CurrentFormat.ShouldBe(format);
        info.PublicKeyFileName.ShouldBeNull();
        info.Files.ShouldHaveSingleItem().FullName.ShouldBe(path);
        info.AvailableFormatsForConversion.ShouldBe([SshKeyFormat.OpenSSH, otherVersion], ignoreOrder: true);
        info.DefaultConversionFormat.ShouldBe(SshKeyFormat.OpenSSH);
    }

    [Fact]
    public void MissingFile_DoesNotExist() =>
        new SshKeyFileInformation(SshKeyFileSource.FromDisk(Path.Combine(_directory.FullName, "missing"))).Exists.ShouldBeFalse();

    [Fact]
    public void FileName_OfAKeyFromTheSshConfig_CannotBeChanged()
    {
        var path = CreateFile("id_cfg");

        new SshKeyFileInformation(SshKeyFileSource.FromConfig(path)).CanChangeFileName.ShouldBeFalse();
        new SshKeyFileInformation(SshKeyFileSource.FromDisk(path)).CanChangeFileName.ShouldBeTrue();
    }

    private string CreateFile(string name, string content = "dummy")
    {
        var path = Path.Combine(_directory.FullName, name);
        File.WriteAllText(path, content);
        return path;
    }
}
