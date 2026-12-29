using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security;
using System.Security.Principal;
using Microsoft.Win32;

namespace OpenSSH_GUI.Core.Lib.Misc;

/// <summary>
///     Finds the home directory of any user of this computer. .NET only knows the one of the current user.
/// </summary>
internal static class UserHomeDirectory
{
    private const string ProfileListKey = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\ProfileList";
    private const int PasswdSize = 256;
    private const int MaximumBufferSize = 1 << 20;

    /// <summary><c>ERANGE</c>, the same value on Linux and macOS: the buffer is too small.</summary>
    private const int BufferTooSmall = 34;

    /// <summary>
    ///     Gets the home directory of the user, or <c>null</c> when the system does not know the user.
    /// </summary>
    /// <param name="userName">The name of the user.</param>
    public static string? Find(string userName) => OperatingSystem.IsWindows() ? FindOnWindows(userName) : FindOnUnix(userName);

    [SupportedOSPlatform("windows")]
    private static string? FindOnWindows(string userName)
    {
        try
        {
            var sid = new NTAccount(userName).Translate(typeof(SecurityIdentifier)).Value;
            using var profile = Registry.LocalMachine.OpenSubKey($@"{ProfileListKey}\{sid}");
            return profile?.GetValue("ProfileImagePath") as string;
        }
        catch (Exception e) when (e is IdentityNotMappedException or Win32Exception or SecurityException or UnauthorizedAccessException or IOException)
        {
            return null;
        }
    }

    private static string? FindOnUnix(string userName)
    {
        // Position of pw_dir in struct passwd. macOS has the additional fields pw_change and pw_class before it.
        var directoryOffset = OperatingSystem.IsMacOS() ? 48 : 32;
        var passwd = Marshal.AllocHGlobal(PasswdSize);
        try
        {
            for (var size = 4096; size <= MaximumBufferSize; size *= 4)
            {
                var buffer = Marshal.AllocHGlobal(size);
                try
                {
                    var error = GetUserByName(userName, passwd, buffer, (nuint)size, out var result);
                    if (error == BufferTooSmall) continue;
                    if (error != 0 || result == IntPtr.Zero) return null;
                    var directory = Marshal.PtrToStringUTF8(Marshal.ReadIntPtr(result, directoryOffset));
                    return string.IsNullOrEmpty(directory) ? null : directory;
                }
                finally
                {
                    Marshal.FreeHGlobal(buffer);
                }
            }

            return null;
        }
        finally
        {
            Marshal.FreeHGlobal(passwd);
        }
    }

    [DllImport("libc", EntryPoint = "getpwnam_r")]
    private static extern int GetUserByName([MarshalAs(UnmanagedType.LPUTF8Str)] string name, IntPtr passwd, IntPtr buffer, nuint bufferSize, out IntPtr result);
}
