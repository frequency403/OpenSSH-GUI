namespace OpenSSH_GUI.Core.Lib.Sshd;

/// <summary>The reason why the server configuration could not be read or changed.</summary>
public enum SshdConfigError
{
    /// <summary>There is no <c>sshd</c> on the computer.</summary>
    NoServer,

    /// <summary>The configuration file does not exist.</summary>
    NoFile,

    /// <summary>The server does not run on Linux, macOS or another Unix.</summary>
    NotSupported,

    /// <summary>The elevated rights were not granted, for example because of a wrong password.</summary>
    NotPermitted,

    /// <summary>Another program changed the file in the meantime. Nothing was changed.</summary>
    Conflict,

    /// <summary><c>sshd</c> does not accept the configuration. The previous files are active.</summary>
    Rejected,

    /// <summary>The service could not load the configuration. The previous files are active.</summary>
    NotReloaded,

    /// <summary>The login test failed. The previous files are active.</summary>
    LockedOut,

    /// <summary>The login test failed, and the previous files could not be restored.</summary>
    NotRestored,

    /// <summary>Something else failed.</summary>
    Failed
}

/// <summary>Reading or changing the server configuration failed.</summary>
/// <param name="error">The reason.</param>
/// <param name="details">The message of the program that failed. It can be empty.</param>
public sealed class SshdConfigException(SshdConfigError error, string details = "") : Exception($"{error}: {details}")
{
    /// <summary>The reason.</summary>
    public SshdConfigError Error { get; } = error;

    /// <summary>The message of the program that failed. It can be empty.</summary>
    public string Details { get; } = details;
}
