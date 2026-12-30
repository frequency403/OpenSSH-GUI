using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;

namespace OpenSSH_GUI.Core.Lib.Keys;

/// <summary>
///     Checks and restricts the access to a private key file by the rules of OpenSSH, which ignores a key that other
///     accounts can access (<c>sshkey_perm_ok</c>, on Windows <c>check_secure_file_permission</c>).
/// </summary>
public static class KeyFilePermissions
{
    private const UnixFileMode GroupAndOthers =
        UnixFileMode.GroupRead | UnixFileMode.GroupWrite | UnixFileMode.GroupExecute |
        UnixFileMode.OtherRead | UnixFileMode.OtherWrite | UnixFileMode.OtherExecute;

    /// <summary>Checks whether other accounts can access the file. On Windows, the system and administrators do not count.</summary>
    /// <remarks>
    ///     OpenSSH on Unix accepts every mode if the file belongs to another account. .NET cannot read the owner there, so
    ///     this method reports such a file as well.
    /// </remarks>
    public static bool IsAccessibleByOthers(string path) => OperatingSystem.IsWindows()
        ? IsAccessibleByOthersOnWindows(path)
        : (File.GetUnixFileMode(path) & GroupAndOthers) != 0;

    /// <summary>Removes the access of all other accounts. The target of a link is changed, not the link.</summary>
    /// <exception cref="UnauthorizedAccessException">The file belongs to another account.</exception>
    /// <exception cref="IOException">The file system ignored the change.</exception>
    public static void RestrictToOwner(string path)
    {
        if (OperatingSystem.IsWindows()) RestrictToOwnerOnWindows(path);
        else RestrictToOwnerOnUnix(path);

        // FAT, network drives and Windows drives in WSL can accept the change without applying it.
        if (IsAccessibleByOthers(path))
            throw new IOException($"The file system did not apply the new permissions to {path}.");
    }

    /// <summary>The file itself, or the final target if the path is a link.</summary>
    public static string ResolveTarget(string path)
    {
        var file = new FileInfo(path);
        return (file.LinkTarget is null ? null : file.ResolveLinkTarget(true)?.FullName) ?? file.FullName;
    }

    [UnsupportedOSPlatform("windows")]
    private static void RestrictToOwnerOnUnix(string path)
    {
        // With the handle, the mode is read from and written to the same file, even if the path changes in between.
        using var file = File.OpenHandle(path);
        File.SetUnixFileMode(file, File.GetUnixFileMode(file) & ~GroupAndOthers);
    }

    [SupportedOSPlatform("windows")]
    private static bool IsAccessibleByOthersOnWindows(string path)
    {
        var security = new FileInfo(ResolveTarget(path)).GetAccessControl(AccessControlSections.Access | AccessControlSections.Owner);
        var trusted = GetTrustedAccounts();
        return !trusted.Contains(security.GetOwner(typeof(SecurityIdentifier))) ||
               security.GetAccessRules(true, true, typeof(SecurityIdentifier))
                   .Cast<FileSystemAccessRule>()
                   .Any(rule => rule.AccessControlType is AccessControlType.Allow && !trusted.Contains(rule.IdentityReference));
    }

    [SupportedOSPlatform("windows")]
    private static void RestrictToOwnerOnWindows(string path)
    {
        var file = new FileInfo(ResolveTarget(path));
        var trusted = GetTrustedAccounts();
        var security = new FileSecurity();
        security.SetAccessRuleProtection(true, false);
        foreach (var account in trusted)
            security.AddAccessRule(new FileSystemAccessRule(account, FileSystemRights.FullControl, AccessControlType.Allow));
        if (!trusted.Contains(file.GetAccessControl(AccessControlSections.Owner).GetOwner(typeof(SecurityIdentifier))))
            security.SetOwner(trusted[0]);
        file.SetAccessControl(security);
    }

    /// <summary>The current account, the system and the administrators. Security identifiers do not depend on the language of Windows.</summary>
    [SupportedOSPlatform("windows")]
    private static IdentityReference[] GetTrustedAccounts()
    {
        using var identity = WindowsIdentity.GetCurrent();
        return
        [
            identity.User!,
            new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null),
            new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null)
        ];
    }
}
