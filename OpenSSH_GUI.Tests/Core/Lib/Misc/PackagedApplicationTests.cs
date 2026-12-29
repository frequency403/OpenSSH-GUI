using OpenSSH_GUI.Core.Lib.Misc;
using Shouldly;
using Xunit;

namespace OpenSSH_GUI.Tests.Core.Lib.Misc;

public sealed class PackagedApplicationTests
{
    [Fact]
    public void GetPathForOtherPrograms_WithoutPackage_KeepsThePath()
    {
        var path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "OpenSSH_GUI");

        PackagedApplication.GetPathForOtherPrograms(path).ShouldBe(path);
    }

    [Fact]
    public void GetRedirectedPath_ReturnsTheFolderOfThePackage()
    {
        var root = Path.GetTempPath();
        var roaming = Path.Combine(root, "Roaming");
        var local = Path.Combine(root, "Local");

        PackagedApplication.GetRedirectedPath(Path.Combine(roaming, "OpenSSH_GUI"), "name_id", roaming, local)
            .ShouldBe(Path.Combine(local, "Packages", "name_id", "LocalCache", "Roaming", "OpenSSH_GUI"));
    }
}
