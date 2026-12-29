using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using OpenSSH_GUI.Core.Enums;

namespace OpenSSH_GUI.Core.Extensions;

/// <summary>
///     Provides extension methods for handling SSH configuration files.
/// </summary>
public static class SshConfigFilesExtension
{
    /// <summary>
    ///     Represents the path for SSH with variable on Linux.
    /// </summary>
    private const string SshPathWithVariableLinux = "%HOME%/.ssh";

    /// <summary>
    ///     Represents the SSH path with a variable for Windows operating system.
    /// </summary>
    private const string SshPathWithVariableWindows = "%USERPROFILE%\\.ssh";

    /// <summary>
    ///     Represents the root SSH path for Linux.
    /// </summary>
    private const string SshRootPathLinux = "/etc/ssh";

    /// <summary>
    ///     The SSH root path on Windows.
    /// </summary>
    private const string SshRootPathWin = "%PROGRAMDATA%\\ssh";

    public static void ValidateDirectories(ILogger? logger = null)
    {
        logger ??= NullLogger.Instance;
        try
        {
            if (!Directory.Exists(GetBaseSshPath()))
            {
                // OpenSSH expects the user's .ssh directory to be accessible by the owner only.
                if (OperatingSystem.IsWindows())
                    Directory.CreateDirectory(GetBaseSshPath());
                else
                    Directory.CreateDirectory(
                        GetBaseSshPath(),
                        UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            }
        }
        catch (Exception e)
        {
            logger.LogError(e, "Error creating config path");
        }
    }

    /// <summary>
    ///     Retrieves the root SSH path based on the platform.
    /// </summary>
    /// <param name="resolve">Indicates whether to resolve environment variables in the path. Defaults to true.</param>
    /// <param name="platformId">The platform ID. Defaults to the current operating system platform.</param>
    /// <returns>The root SSH path.</returns>
    public static string GetRootSshPath(bool resolve = true, PlatformID? platformId = null)
    {
        var path = (platformId ?? Environment.OSVersion.Platform) switch
        {
            PlatformID.Win32S or PlatformID.Win32Windows or PlatformID.Win32NT or PlatformID.WinCE => SshRootPathWin,
            PlatformID.Unix or PlatformID.MacOSX => SshRootPathLinux,
            _ => throw new NotSupportedException(
                $"Platform {Environment.OSVersion.Platform.ToString().ToLower()} is not supported!")
        };
        return resolve ? Environment.ExpandEnvironmentVariables(path) : path;
    }

    /// Gets the base path to the SSH directory.
    /// @param resolve Boolean value indicating whether to resolve environment variables in the path. Default is true.
    /// @param platformId (optional) The platform ID. Default is the platform of the current environment.
    /// @returns The base path to the SSH directory.
    /// /
    public static string GetBaseSshPath(bool resolve = true, PlatformID? platformId = null)
    {
        var path = (platformId ?? Environment.OSVersion.Platform) switch
        {
            PlatformID.Win32S or PlatformID.Win32Windows or PlatformID.Win32NT or PlatformID.WinCE =>
                SshPathWithVariableWindows,
            PlatformID.Unix or PlatformID.MacOSX => SshPathWithVariableLinux,
            _ => throw new NotSupportedException(
                $"Platform {Environment.OSVersion.Platform.ToString().ToLower()} is not supported!")
        };
        return resolve ? Environment.ExpandEnvironmentVariables(path) : path;
    }

    /// <summary>
    ///     Gets a path in the notation for ssh_config: relative to the home directory if it is in the SSH directory, and with
    ///     slashes on every system.
    /// </summary>
    public static string GetConfigPath(string path)
    {
        var relative = Path.GetRelativePath(GetBaseSshPath(), path);
        var isInSshDirectory = !Path.IsPathRooted(relative) && !relative.StartsWith("..", StringComparison.Ordinal);
        var result = isInSshDirectory ? $"~/.ssh/{relative}" : path;
        return OperatingSystem.IsWindows() ? result.Replace('\\', '/') : result;
    }

    /// <summary>
    ///     Retrieves the file path corresponding to the specified <see cref="SshConfigFiles" /> enum value.
    /// </summary>
    /// <param name="files">The <see cref="SshConfigFiles" /> enum value representing the SSH config file.</param>
    /// <param name="resolve">
    ///     A boolean value indicating whether to resolve the file path using <see cref="GetBaseSshPath" />
    ///     or <see cref="GetRootSshPath" />.
    /// </param>
    /// <param name="platform">The target platform identifier to determine the file path format.</param>
    /// <returns>The file path as a <see cref="string" />.</returns>
    public static string GetPathOfFile(this SshConfigFiles files, bool resolve = true, PlatformID? platform = null)
    {
        var path = Path.Combine(
            files switch
            {
                SshConfigFiles.Authorized_Keys or
                    SshConfigFiles.Known_Hosts or
                    SshConfigFiles.Config => GetBaseSshPath(resolve, platform),
                SshConfigFiles.Sshd_Config => GetRootSshPath(resolve, platform),
                _ => throw new ArgumentException("Invalid value for \"files\"")
            }, Enum.GetName(files)!.ToLower());
        platform ??= Environment.OSVersion.Platform;
        path = platform is PlatformID.Unix ? path.Replace('\\', '/') : path.Replace('/', '\\');
        return path;
    }
}