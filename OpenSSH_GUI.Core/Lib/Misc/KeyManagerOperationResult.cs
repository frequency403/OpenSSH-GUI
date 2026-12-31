using System.Runtime.ExceptionServices;
using OpenSSH_GUI.Core.Enums;
using OpenSSH_GUI.Core.Lib.Keys;

namespace OpenSSH_GUI.Core.Lib.Misc;

/// <summary>How an operation of the key manager ended.</summary>
public closed record KeyManagerOperationResult
{
    public bool IsSuccess => this is Success or KeyAdded;

    public static KeyManagerOperationResult FromException(Exception exception) =>
        exception is OperationCanceledException canceled ? new Cancelled(canceled) : new Failure(exception);

    /// <summary>Throws the exception that describes the result, unless the operation was successful.</summary>
    public void ThrowIfFailure()
    {
        switch (this)
        {
            case Success or KeyAdded:
                break;
            case Conflict conflict:
                throw new KeyOperationException(KeyOperationError.FileExists, conflict.FilePath);
            case Cancelled cancelled:
                ExceptionDispatchInfo.Throw(cancelled.Error);
                break;
            case Failure failure:
                ExceptionDispatchInfo.Throw(failure.Error);
                break;
        }
    }

    public sealed record Success : KeyManagerOperationResult;

    /// <param name="Key">The key in the collection. It can have been there before.</param>
    public sealed record KeyAdded(SshKeyFile Key) : KeyManagerOperationResult;

    /// <summary>Nothing was changed, because the name is not available. The caller can ask for another one.</summary>
    public sealed record Conflict(string FilePath) : KeyManagerOperationResult;

    public sealed record Cancelled(OperationCanceledException Error) : KeyManagerOperationResult;

    public sealed record Failure(Exception Error) : KeyManagerOperationResult;
}
