namespace OpenSSH_GUI.Core.Enums;

/// <summary>Why the key manager did not change a key. The application shows a translated text for each value.</summary>
public enum KeyOperationError
{
    /// <summary>Another operation did not end in time.</summary>
    Busy,

    /// <summary>A file of another key has the name.</summary>
    FileExists,

    /// <summary>The name cannot be used for a file.</summary>
    InvalidFileName,

    /// <summary>The key is locked, or its file was not loaded.</summary>
    NotLoaded,

    /// <summary>The file contains no private key.</summary>
    NotAPrivateKey,

    /// <summary>The programs of OpenSSH are not installed.</summary>
    OpenSshMissing,

    /// <summary>No security key is connected.</summary>
    SecurityKeyNotFound,

    /// <summary>The security key or the installed OpenSSH does not support the function.</summary>
    SecurityKeyNotSupported,

    /// <summary>The PIN of the security key was wrong several times.</summary>
    SecurityKeyWrongPin,

    /// <summary>The login needs a key that only the SSH agent can use, and the agent does not hold it.</summary>
    NotInAgent,

    /// <summary>OpenSSH cannot use the driver of the smart card.</summary>
    SmartcardDriverFailed,

    /// <summary>The SSH agent did not accept the smart card. It does not tell the reason.</summary>
    SmartcardRefused
}
