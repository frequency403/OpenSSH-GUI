using System.Diagnostics;
using Shouldly;
using Xunit;

namespace OpenSSH_GUI.Tests.Packaging;

/// <summary>
///     Installs, upgrades and removes the application with the Windows installer. The path comes from the environment
///     variable <c>OPENSSH_GUI_SETUP</c>. The tests change the machine and need administrator rights, so they are
///     skipped without it.
/// </summary>
[Trait("Category", "Package")]
public sealed class WindowsInstallerTests : IDisposable
{
    private const string ShortcutPath = @"OpenSSH GUI\OpenSSH GUI.lnk";
    private static readonly TimeSpan SetupTimeout = TimeSpan.FromMinutes(2);

    private readonly string _installDirectory =
        Path.Combine(Path.GetTempPath(), $"openssh-gui-setup-{Guid.NewGuid():N}");

    private readonly string? _setup = Environment.GetEnvironmentVariable("OPENSSH_GUI_SETUP");

    private string Application => Path.Combine(_installDirectory, "OpenSSH-GUI.exe");
    private string Uninstaller => Path.Combine(_installDirectory, "uninstall.exe");

    public void Dispose()
    {
        if (File.Exists(Uninstaller)) Uninstall();
    }

    [Fact]
    public void Install_ThenUninstall_AddsAndRemovesAllFiles()
    {
        SkipWithoutSetup();

        RunSetup($"/S /D={_installDirectory}").ShouldBe(0);

        File.Exists(Application).ShouldBeTrue();
        File.Exists(CommonShortcut()).ShouldBeTrue("The shortcut must be available to all users.");

        Uninstall();

        Directory.Exists(_installDirectory).ShouldBeFalse();
        File.Exists(CommonShortcut()).ShouldBeFalse();
    }

    [Fact]
    public void Upgrade_WithoutDirectory_UsesTheExistingInstallation()
    {
        SkipWithoutSetup();
        RunSetup($"/S /D={_installDirectory}").ShouldBe(0);
        File.Delete(Application);

        RunSetup("/S").ShouldBe(0);

        File.Exists(Application).ShouldBeTrue();
    }

    [Fact]
    public void Upgrade_FromAnOldRelease_ReplacesEverything()
    {
        SkipWithoutSetup();
        var oldSetup = Environment.GetEnvironmentVariable("OPENSSH_GUI_OLD_SETUP");
        Assert.SkipWhen(string.IsNullOrEmpty(oldSetup), "OPENSSH_GUI_OLD_SETUP is not set.");
        RunSetup($"/S /D={_installDirectory}", oldSetup).ShouldBe(0);
        var oldVersion = FileVersionInfo.GetVersionInfo(Application).FileVersion;
        var oldShortcut = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), ShortcutPath);
        File.Exists(oldShortcut).ShouldBeTrue();

        RunSetup("/S").ShouldBe(0);

        FileVersionInfo.GetVersionInfo(Application).FileVersion.ShouldNotBe(oldVersion);
        File.Exists(CommonShortcut()).ShouldBeTrue();
        File.Exists(oldShortcut).ShouldBeFalse("The old shortcut would stay after uninstalling.");
    }

    [Fact]
    public void Upgrade_WhileApplicationIsRunning_ReportsFailure()
    {
        SkipWithoutSetup();
        RunSetup($"/S /D={_installDirectory}").ShouldBe(0);
        using var application = Process.Start(new ProcessStartInfo(Application) { UseShellExecute = false })!;
        try
        {
            application.WaitForExit(TimeSpan.FromSeconds(5)).ShouldBeFalse("The application must be running.");

            // Success would tell winget that the new version is installed, although the file was not replaced.
            RunSetup($"/S /D={_installDirectory}").ShouldNotBe(0);
        }
        finally
        {
            application.Kill(true);
            application.WaitForExit();
        }
    }

    private void SkipWithoutSetup()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows() && !string.IsNullOrEmpty(_setup), "OPENSSH_GUI_SETUP is not set.");
    }

    private static string CommonShortcut()
    {
        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms), ShortcutPath);
    }

    private int RunSetup(string arguments, string? setup = null)
    {
        using var process = Process.Start(new ProcessStartInfo(setup ?? _setup!, arguments) { UseShellExecute = false })!;
        if (process.WaitForExit(SetupTimeout)) return process.ExitCode;
        process.Kill(true);
        throw new TimeoutException($"The setup did not finish: {arguments}");
    }

    private void Uninstall()
    {
        using var process = Process.Start(new ProcessStartInfo(Uninstaller, "/S") { UseShellExecute = false })!;
        // The uninstaller continues in a copy of itself, so its own process ends early.
        SpinWait.SpinUntil(() => !Directory.Exists(_installDirectory), SetupTimeout)
            .ShouldBeTrue("The uninstaller did not remove the installation directory.");
    }
}
