using System.Security.Authentication;

namespace OpenSSH_GUI.Core.Interfaces;

/// <summary>Transfers files of other accounts to the current account.</summary>
public interface IFileOwnershipService
{
    /// <summary>Whether elevated rights can be requested. A Flatpak cannot do that.</summary>
    bool IsAvailable { get; }

    /// <summary>
    ///     Makes the current account the owner of the file. The operating system asks for the consent or the password of
    ///     an administrator.
    /// </summary>
    /// <param name="path">The file. If it is a link, the final target is changed.</param>
    /// <param name="token">A cancellation token.</param>
    /// <exception cref="OperationCanceledException">The prompt was dismissed.</exception>
    /// <exception cref="AuthenticationException">The elevated rights were not granted.</exception>
    /// <exception cref="IOException">The owner was not changed.</exception>
    Task TakeOwnershipAsync(string path, CancellationToken token = default);
}
