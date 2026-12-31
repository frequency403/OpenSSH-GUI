using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.Versioning;
using System.Security.Authentication;
using System.Security.Principal;
using Microsoft.Extensions.Logging;
using OpenSSH_GUI.Core.Interfaces;
using OpenSSH_GUI.Core.Lib.Keys;
using OpenSSH_GUI.Core.Lib.Misc;

namespace OpenSSH_GUI.Core.Services;

/// <summary>
///     Runs one program of the operating system with elevated rights. The application itself is never elevated: as the new
///     owner, the current account can change the permissions without them.
/// </summary>
public sealed class FileOwnershipService(ILogger<FileOwnershipService> logger) : IFileOwnershipService
{
    private const string PkexecNotAuthorized = "Not authorized"; // Not translated by pkexec

    /// <inheritdoc />
    public bool IsAvailable => !FlatpakSandbox.IsActive;

    /// <inheritdoc />
    public async Task TakeOwnershipAsync(string path, CancellationToken token = default)
    {
        var target = KeyFilePermissions.ResolveTarget(path);
        var startInfo = OperatingSystem.IsWindows() ? CreateForWindows(target)
            : OperatingSystem.IsMacOS() ? CreateForMac(target)
            : CreateForLinux(target);
        logger.LogInformation("Requesting elevated rights to take the ownership of {path}", target);

        using var process = Start(startInfo);
        // The output of an elevated process on Windows cannot be read.
        var error = startInfo.RedirectStandardError ? (await process.StandardError.ReadToEndAsync(token)).Trim() : string.Empty;
        await process.WaitForExitAsync(token);
        if (process.ExitCode is 0) return;

        Elevation.ThrowIfDismissed(process.ExitCode, error);
        // The polkit agent of KDE reports a dismissed prompt like a wrong password.
        if (OperatingSystem.IsLinux() && error.Contains(PkexecNotAuthorized, StringComparison.Ordinal))
            throw new AuthenticationException($"The elevated rights to change the owner of {target} were not granted.");
        throw new IOException($"The owner of {target} was not changed ({Path.GetFileName(startInfo.FileName)}: {process.ExitCode}). {error}".TrimEnd());
    }

    private static Process Start(ProcessStartInfo startInfo)
    {
        try
        {
            return Elevation.Start(startInfo);
        }
        catch (Win32Exception e)
        {
            throw new IOException($"{startInfo.FileName} could not be started: {e.Message}", e);
        }
    }

    /// <remarks>The security identifier names this account, even if the prompt is confirmed with another one.</remarks>
    [SupportedOSPlatform("windows")]
    private static ProcessStartInfo CreateForWindows(string path)
    {
        using var identity = WindowsIdentity.GetCurrent();
        return Elevation.CreateForWindows(
            Path.Combine(Environment.SystemDirectory, "icacls.exe"), path, "/setowner", $"*{identity.User}", "/L");
    }

    private static ProcessStartInfo CreateForLinux(string path) => Elevation.CreateForLinux("/usr/bin/chown", "-h", "--", Environment.UserName, path);

    private static ProcessStartInfo CreateForMac(string path) => Elevation.CreateForMac(
        "\"/usr/sbin/chown -h -- \" & quoted form of item 1 of argv & \" \" & quoted form of item 2 of argv", string.Empty, Environment.UserName, path);
}
