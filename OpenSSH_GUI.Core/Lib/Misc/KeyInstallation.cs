namespace OpenSSH_GUI.Core.Lib.Misc;

/// <summary>The result of setting up a public key on a server.</summary>
/// <param name="Added">Whether the key was added. It is <c>false</c> if the server already had the key.</param>
/// <param name="ServerOs">The operating system of the server.</param>
/// <param name="LoginWorks">Whether the login with the key works.</param>
public sealed record KeyInstallation(bool Added, PlatformID ServerOs, bool LoginWorks);
