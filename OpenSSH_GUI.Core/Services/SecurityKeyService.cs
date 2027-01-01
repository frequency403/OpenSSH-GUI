using System.Text;
using Microsoft.Extensions.Logging;
using OpenSSH_GUI.Core.Enums;
using OpenSSH_GUI.Core.Extensions;
using OpenSSH_GUI.Core.Interfaces;
using OpenSSH_GUI.Core.Lib.Keys;
using OpenSSH_GUI.Core.Lib.Misc;
using OpenSSH_GUI.Core.Lib.OpenSsh;
using OpenSSH_GUI.Dialogs.Models;
using SshNet.Keygen;

namespace OpenSSH_GUI.Core.Services;

/// <inheritdoc />
public sealed class SecurityKeyService(ILogger<SecurityKeyService> logger, ISecurityKeyPrompt prompt) : ISecurityKeyService
{
    /// <summary>OpenSSH requires this start for the name under which a device stores a key.</summary>
    private const string ApplicationPrefix = "ssh:";

    /// <summary>The program for the questions of OpenSSH. Tests run in another process than the application.</summary>
    public string AskPassProgram { get; init; } = Environment.ProcessPath ?? string.Empty;

    /// <inheritdoc />
    public bool IsAvailable => !FlatpakSandbox.IsActive;

    /// <inheritdoc />
    public async Task CreateAsync(string path, SecurityKeyOptions options, CancellationToken cancellationToken = default)
    {
        List<string> arguments = ["-t", options.Type is SshKeyType.ECDSA ? "ecdsa-sk" : "ed25519-sk", "-f", path, "-C", options.Comment];
        // A device holds only one key per name. Older versions of OpenSSH replace it without a question, so every key gets its own.
        if (options.IsResident) arguments.AddRange(["-O", "resident", "-O", $"application={ApplicationPrefix}{Path.GetFileName(path)}"]);
        if (options.RequiresPin) arguments.AddRange(["-O", "verify-required"]);
        if (options.Passphrase.Length == 0) arguments.AddRange(["-N", string.Empty]);

        var isRetry = false;
        var passphraseQuestions = 0;
        var error = await RunAsync(
            "ssh-keygen", arguments, question =>
            {
                if (!IsPinQuestion(question))
                {
                    passphraseQuestions++;
                    return Task.FromResult<SecureInputResult?>(new SecureInputResult(Encoding.UTF8.GetBytes(options.Passphrase)));
                }

                var result = prompt.RequestPinAsync(isRetry);
                isRetry = true;
                return result;
            }, cancellationToken);
        if (error is null && File.Exists(path))
        {
            // Without an answer, ssh-keygen saves the file without a passphrase. It asks for the passphrase twice.
            if (options.Passphrase.Length > 0 && passphraseQuestions < 2)
            {
                foreach (var file in SshKeyFormat.OpenSSH.GetKeyFilePaths(path)) File.Delete(file);
                throw new IOException("ssh-keygen did not get the passphrase.");
            }

            logger.LogInformation("Created a key on a security key");
            return;
        }

        throw CreateException(error ?? string.Empty);
    }

    /// <inheritdoc />
    public async Task AddToAgentAsync(SshKeyFile key, CancellationToken cancellationToken = default)
    {
        var isRetry = false;
        var error = await RunAsync(
            "ssh-add", [key.AbsoluteFilePath!], question =>
            {
                if (IsPinQuestion(question)) return prompt.RequestPinAsync(false);
                var result = prompt.RequestPassphraseAsync(key.FileName!, isRetry);
                isRetry = true;
                return result;
            }, cancellationToken);
        if (error is not null) throw CreateException(error);
        logger.LogInformation("Added a security key to the SSH agent");
    }

    private static bool IsPinQuestion(string question) => question.StartsWith("Enter PIN", StringComparison.Ordinal);

    /// <returns>The error output, or <see langword="null" /> after a success.</returns>
    private async Task<string?> RunAsync(string program, IEnumerable<string> arguments, Func<string, Task<SecureInputResult?>> answer, CancellationToken cancellationToken)
    {
        await using var askPass = new AskPass(answer);
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, askPass.Cancelled);
        var (exitCode, _, error) = await OpenSshProgram.RunAsync(program, arguments, askPass.GetEnvironment(AskPassProgram), cancellation.Token);
        if (exitCode == 0) return null;
        logger.LogWarning("{program} ended with {exitCode}: {error}", program, exitCode, error);
        return error;
    }

    /// <remarks>The messages of OpenSSH are not translated.</remarks>
    private static Exception CreateException(string error)
    {
        (string Text, KeyOperationError Error)[] known =
        [
            ("device not found", KeyOperationError.SecurityKeyNotFound),
            ("Too many incorrect PINs", KeyOperationError.SecurityKeyWrongPin),
            ("No FIDO SecurityKeyProvider", KeyOperationError.SecurityKeyNotSupported),
            ("requested feature not supported", KeyOperationError.SecurityKeyNotSupported),
            ("unknown key type", KeyOperationError.SecurityKeyNotSupported)
        ];
        return known.FirstOrDefault(entry => error.Contains(entry.Text, StringComparison.OrdinalIgnoreCase)) is { Text: not null } match
            ? new KeyOperationException(match.Error)
            : new IOException(error.Trim());
    }
}
