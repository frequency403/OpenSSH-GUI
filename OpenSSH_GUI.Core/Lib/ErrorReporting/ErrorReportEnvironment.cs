using System.Runtime.InteropServices;
using OpenSSH_GUI.Core.Lib.Misc;

namespace OpenSSH_GUI.Core.Lib.ErrorReporting;

/// <summary>Describes the system in an <see cref="ErrorReport" />. It holds nothing that identifies a user or a computer.</summary>
/// <param name="ApplicationVersion">The version of this application.</param>
/// <param name="Platform">The operating system, as an option of the field "platform" in bug-report.yml.</param>
/// <param name="OperatingSystemVersion">Name and version of the operating system.</param>
/// <param name="Architecture">The processor architecture.</param>
/// <param name="Installation">How the application was installed.</param>
public sealed record ErrorReportEnvironment(
    string ApplicationVersion,
    string Platform,
    string OperatingSystemVersion,
    string Architecture,
    InstallationType Installation)
{
    /// <summary>Describes the system that this process runs on.</summary>
    public static ErrorReportEnvironment GetCurrent(string applicationVersion) => new(
        applicationVersion, GetPlatform(), GetOperatingSystemVersion(), GetArchitecture(), GetInstallation());

    private static string GetPlatform()
    {
        if (OperatingSystem.IsWindows()) return "Windows 10/11";
        if (OperatingSystem.IsMacOS()) return "macOS";
        return OperatingSystem.IsLinux() ? "Linux (Ubuntu, Fedora, etc.)" : "Other (specify below)";
    }

    private static string GetOperatingSystemVersion()
    {
        if (OperatingSystem.IsWindows()) return $"Windows {Environment.OSVersion.Version}";
        if (OperatingSystem.IsMacOS()) return $"macOS {Environment.OSVersion.Version}";
        // The name of the distribution from os-release.
        return RuntimeInformation.OSDescription;
    }

    private static string GetArchitecture()
    {
        var system = RuntimeInformation.OSArchitecture;
        var process = RuntimeInformation.ProcessArchitecture;
        return system == process ? $"{system}" : $"{process} on {system}";
    }

    private static InstallationType GetInstallation()
    {
        if (OperatingSystem.IsWindows())
        {
            if (PackagedApplication.IsPackaged) return InstallationType.MicrosoftStore;
            return File.Exists(Path.Combine(AppContext.BaseDirectory, "uninstall.exe")) ? InstallationType.WindowsSetup : InstallationType.Unknown;
        }

        if (!OperatingSystem.IsLinux()) return InstallationType.Unknown;
        if (!string.IsNullOrEmpty(Environment.GetEnvironmentVariable("APPIMAGE"))) return InstallationType.AppImage;
        return Environment.ProcessPath == "/usr/bin/openssh-gui" && File.Exists("/etc/arch-release") ? InstallationType.Aur : InstallationType.Unknown;
    }
}
