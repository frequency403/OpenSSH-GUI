namespace OpenSSH_GUI.Core.Lib.Misc;

/// <summary>The result of setting up a public key on a server.</summary>
/// <param name="Added"><see langword="false" /> if the server already had the key.</param>
/// <param name="ServerOs">The operating system of the server.</param>
/// <param name="LoginTest">The result of the login with the key.</param>
public sealed record KeyInstallation(bool Added, PlatformID ServerOs, KeyLoginTest LoginTest);

/// <summary>The result of a login with a key that was set up.</summary>
public enum KeyLoginTest
{
    /// <summary>The server accepted the key.</summary>
    Succeeded,

    /// <summary>The server rejected the key, or the connection failed.</summary>
    Failed,

    /// <summary>The key is locked, so it was not tested.</summary>
    KeyIsLocked
}
