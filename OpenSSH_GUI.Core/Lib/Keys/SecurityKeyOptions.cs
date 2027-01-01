using SshNet.Keygen;

namespace OpenSSH_GUI.Core.Lib.Keys;

/// <summary>The settings for a new key on a security key.</summary>
/// <param name="Type"><see cref="SshKeyType.ED25519" /> or <see cref="SshKeyType.ECDSA" />, which older devices need.</param>
/// <param name="Comment">The comment of the public key.</param>
/// <param name="Passphrase">The passphrase of the key file. Empty for none.</param>
/// <param name="IsResident">Stores the key completely on the device, so that other computers can load it from there.</param>
/// <param name="RequiresPin">Every login needs the PIN in addition to the touch.</param>
public sealed record SecurityKeyOptions(SshKeyType Type, string Comment, string Passphrase, bool IsResident, bool RequiresPin)
{
    /// <summary>The generated text would contain the passphrase.</summary>
    public override string ToString() => $"{Type}, {nameof(IsResident)}: {IsResident}, {nameof(RequiresPin)}: {RequiresPin}";
}
