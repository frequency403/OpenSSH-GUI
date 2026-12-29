using System.Diagnostics;
using Shouldly;
using Xunit;

namespace OpenSSH_GUI.Tests.Packaging;

/// <summary>
///     Starts the installed package for the Microsoft Store. The environment variable <c>OPENSSH_GUI_STORE_PACKAGE</c>
///     contains its name. The test uses the home directory of the current user, so it is skipped without it.
/// </summary>
[Trait("Category", "Package")]
public sealed class StorePackageTests
{
    [Fact]
    public void Start_UsesTheRealSshDirectory()
    {
        var name = Environment.GetEnvironmentVariable("OPENSSH_GUI_STORE_PACKAGE");
        Assert.SkipUnless(OperatingSystem.IsWindows() && !string.IsNullOrEmpty(name), "OPENSSH_GUI_STORE_PACKAGE is not set.");
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var knownHosts = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".ssh", "known_hosts");
        File.Exists(knownHosts).ShouldBeFalse("The application must create the file in this test.");

        using var process = Process.Start(
            new ProcessStartInfo(Path.Combine(local, "Microsoft", "WindowsApps", "openssh-gui.exe")) { UseShellExecute = false })!;
        try
        {
            process.WaitForExit(TimeSpan.FromSeconds(20)).ShouldBeFalse("The application must keep running.");

            process.Refresh();
            process.MainWindowTitle.ShouldStartWith("OpenSSH GUI");
            File.Exists(knownHosts).ShouldBeTrue();
            // The settings window opens this folder, see PackagedApplication.
            var package = Directory.GetDirectories(Path.Combine(local, "Packages"), $"{name}_*").ShouldHaveSingleItem();
            File.Exists(Path.Combine(package, "LocalCache", "Roaming", "OpenSSH_GUI", "openssh_gui.json")).ShouldBeTrue();
        }
        finally
        {
            process.Kill(true);
            process.WaitForExit();
        }
    }
}
