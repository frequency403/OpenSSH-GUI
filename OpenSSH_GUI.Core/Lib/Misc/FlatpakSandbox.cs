namespace OpenSSH_GUI.Core.Lib.Misc;

/// <summary>
///     Detects the sandbox of Flatpak. Programs of the system, such as <c>git</c> and <c>pkexec</c>, cannot be started in
///     it, and files are only visible if the package has the permission for their folder.
/// </summary>
public static class FlatpakSandbox
{
    /// <summary>Whether the application runs from a Flatpak.</summary>
    public static bool IsActive { get; } = OperatingSystem.IsLinux() && File.Exists("/.flatpak-info");
}
