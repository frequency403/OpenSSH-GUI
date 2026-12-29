using System.Runtime.InteropServices;

namespace OpenSSH_GUI.Core.Lib.Misc;

/// <summary>
///     Handles the package from the Microsoft Store. Windows redirects the files that it creates in the roaming
///     application data folder to a private folder, which other programs do not see under the original path.
/// </summary>
public static class PackagedApplication
{
    private const int MaximumFamilyNameLength = 65; // PACKAGE_FAMILY_NAME_MAX_LENGTH and the terminating null

    /// <summary>Whether the application runs from the package of the Microsoft Store.</summary>
    public static bool IsPackaged => OperatingSystem.IsWindows() && GetFamilyName() is not null;

    /// <summary>Returns the path under which other programs, such as the file manager, find a settings folder.</summary>
    /// <param name="path">A folder below the roaming application data folder, as this application sees it.</param>
    public static string GetPathForOtherPrograms(string path)
    {
        if (!OperatingSystem.IsWindows() || GetFamilyName() is not { } familyName) return path;
        var redirected = GetRedirectedPath(
            path, familyName,
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData));
        // Without the folder, an installed version created the files before, and Windows uses them in place.
        return Directory.Exists(redirected) ? redirected : path;
    }

    /// <summary>Returns the private folder of a package that belongs to a roaming application data folder.</summary>
    public static string GetRedirectedPath(string path, string familyName, string roaming, string local)
    {
        return Path.Combine(local, "Packages", familyName, "LocalCache", "Roaming", Path.GetRelativePath(roaming, path));
    }

    private static string? GetFamilyName()
    {
        var buffer = new char[MaximumFamilyNameLength];
        var length = (uint)buffer.Length;
        // Any other result than 0 means that the application does not run from a package.
        return GetCurrentPackageFamilyName(ref length, buffer) == 0 ? new string(buffer, 0, (int)length - 1) : null;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetCurrentPackageFamilyName(ref uint length, [Out] char[] familyName);
}
