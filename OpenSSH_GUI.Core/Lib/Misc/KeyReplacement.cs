namespace OpenSSH_GUI.Core.Lib.Misc;

/// <summary>The result of adding a key to a server next to the one that it replaces.</summary>
/// <param name="OldKeyFound">Whether <c>authorized_keys</c> still had the old key. Otherwise nothing was changed.</param>
/// <param name="ServerOs">The operating system of the server.</param>
/// <param name="LoginWorks">Whether the login with the new key works, or with the old one if it was not found.</param>
public sealed record KeyReplacement(bool OldKeyFound, PlatformID ServerOs, bool LoginWorks);

/// <summary>The result of removing a replaced key from a server.</summary>
public enum KeyRemoval
{
    Removed,

    /// <summary>
    ///     <c>authorized_keys</c> does not contain the old key any more, but the server still accepts it. It knows the key from
    ///     another place, for example <c>administrators_authorized_keys</c> on Windows.
    /// </summary>
    StillAccepted,

    /// <summary>The login with the new key failed after the change, so the old key is there again.</summary>
    Restored
}
