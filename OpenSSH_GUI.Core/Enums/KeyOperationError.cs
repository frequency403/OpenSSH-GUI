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
    NotAPrivateKey
}
