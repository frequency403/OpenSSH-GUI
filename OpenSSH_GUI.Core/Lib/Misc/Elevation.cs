using System.ComponentModel;
using System.Diagnostics;

namespace OpenSSH_GUI.Core.Lib.Misc;

/// <summary>
///     Starts one program with elevated rights. The operating system asks the user for them, the application itself is never
///     elevated.
/// </summary>
internal static class Elevation
{
    private const int WindowsPromptDismissed = 1223; // ERROR_CANCELLED
    private const int PkexecPromptDismissed = 126;
    private const string MacPromptDismissed = "(-128)"; // userCanceledErr

    /// <remarks>The output of an elevated process cannot be read.</remarks>
    public static ProcessStartInfo CreateForWindows(string program, params IEnumerable<string> arguments) => new(program, arguments)
    {
        UseShellExecute = true,
        Verb = "runas",
        WindowStyle = ProcessWindowStyle.Hidden
    };

    /// <remarks>Without a polkit agent, pkexec would ask in a terminal that the user may not see.</remarks>
    public static ProcessStartInfo CreateForLinux(params IEnumerable<string> command) => new("pkexec", ["--disable-internal-agent", ..command])
    {
        RedirectStandardError = true
    };

    /// <param name="command">
    ///     An AppleScript expression for the shell command. It takes the arguments as <c>quoted form of item 1 of argv</c>, so they are
    ///     never part of the script text.
    /// </param>
    /// <param name="options">Further parameters of <c>do shell script</c>.</param>
    /// <param name="arguments">The arguments of the script.</param>
    public static ProcessStartInfo CreateForMac(string command, string options, params IEnumerable<string> arguments) => new(
        "/usr/bin/osascript",
        ["-e", "on run argv", "-e", $"do shell script {command} with administrator privileges {options}".TrimEnd(), "-e", "end run", ..arguments])
    {
        RedirectStandardError = true
    };

    /// <summary>Starts a program of <see cref="CreateForWindows" />, <see cref="CreateForLinux" /> or <see cref="CreateForMac" />.</summary>
    /// <exception cref="OperationCanceledException">The user dismissed the prompt of Windows.</exception>
    /// <exception cref="Win32Exception">The program could not be started.</exception>
    public static Process Start(ProcessStartInfo startInfo)
    {
        try
        {
            return Process.Start(startInfo)!;
        }
        catch (Win32Exception e) when (OperatingSystem.IsWindows() && e.NativeErrorCode is WindowsPromptDismissed)
        {
            throw new OperationCanceledException("The prompt for elevated rights was dismissed.", e);
        }
    }

    /// <summary>On Linux and macOS, a dismissed prompt is only visible in the result of the program.</summary>
    /// <exception cref="OperationCanceledException">The user dismissed the prompt.</exception>
    public static void ThrowIfDismissed(int exitCode, string error)
    {
        if (OperatingSystem.IsLinux() && exitCode is PkexecPromptDismissed ||
            OperatingSystem.IsMacOS() && exitCode is not 0 && error.Contains(MacPromptDismissed, StringComparison.Ordinal))
            throw new OperationCanceledException("The prompt for elevated rights was dismissed.");
    }
}
