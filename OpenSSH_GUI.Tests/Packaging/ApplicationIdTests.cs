using System.Reflection;
using System.Runtime.CompilerServices;
using Shouldly;
using Xunit;

namespace OpenSSH_GUI.Tests.Packaging;

/// <summary>
///     Some packaging files cannot read the <c>ApplicationId</c> of Directory.Build.props. With another id, the window has
///     no icon on Wayland and is not assigned to its launcher.
/// </summary>
public sealed class ApplicationIdTests
{
    [Theory]
    [InlineData("packaging/openssh-gui.pupnet.conf", "AppId = {0}\n")]
    [InlineData("packaging/openssh-gui.metainfo.xml", "\n    <id>{0}</id>")]
    [InlineData("packaging/openssh-gui.metainfo.xml", "<launchable type=\"desktop-id\">{0}.desktop</launchable>")]
    [InlineData("openssh-gui-bin/PKGBUILD", "/usr/share/applications/{0}.desktop\"")]
    public void PackagingFile_UsesTheIdOfTheApplication(string file, string expected)
    {
        var id = typeof(App).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>().Single(attribute => attribute.Key == "ApplicationId").Value;
        var content = File.ReadAllText(Path.Combine(Path.GetDirectoryName(GetSourceFile())!, "..", "..", file)).ReplaceLineEndings("\n");

        content.ShouldContain(string.Format(expected, id), Case.Sensitive);
    }

    private static string GetSourceFile([CallerFilePath] string path = "") => path;
}
