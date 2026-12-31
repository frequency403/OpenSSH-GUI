namespace OpenSSH_GUI.Dialogs.Enums;

/// <summary>The result of an action that the user can repeat, and of one attempt.</summary>
public enum RetryResult
{
    Succeeded,

    /// <summary>The attempt failed, or all attempts did.</summary>
    Failed,

    /// <summary>The user gave up.</summary>
    Cancelled
}
