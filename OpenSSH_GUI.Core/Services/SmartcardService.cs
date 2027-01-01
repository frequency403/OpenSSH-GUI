using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Extensions.Logging;
using OpenSSH_GUI.Core.Enums;
using OpenSSH_GUI.Core.Interfaces;
using OpenSSH_GUI.Core.Lib.AuthorizedKeys;
using OpenSSH_GUI.Core.Lib.Keys;
using OpenSSH_GUI.Core.Lib.Misc;
using OpenSSH_GUI.Core.Lib.OpenSsh;
using SshNet.Agent;

namespace OpenSSH_GUI.Core.Services;

/// <inheritdoc />
public sealed class SmartcardService(ILogger<SmartcardService> logger, ISshAgentService agentService) : ISmartcardService
{
    private static readonly TimeSpan ReadTimeout = TimeSpan.FromSeconds(30);

    /// <inheritdoc />
    public bool IsAvailable => !FlatpakSandbox.IsActive;

    /// <inheritdoc />
    public IReadOnlyList<string> FindDrivers()
    {
        string[] candidates;
        if (OperatingSystem.IsWindows())
        {
            var programs = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            candidates =
            [
                Path.Combine(programs, "OpenSC Project", "OpenSC", "pkcs11", "opensc-pkcs11.dll"),
                Path.Combine(programs, "Yubico", "Yubico PIV Tool", "bin", "libykcs11.dll")
            ];
        }
        else if (OperatingSystem.IsMacOS())
        {
            candidates = Combine(["/usr/local/lib", "/opt/homebrew/lib"], ["opensc-pkcs11.so", "libykcs11.dylib"]);
        }
        else
        {
            // Debian and Ubuntu have a directory for each processor type, Fedora has lib64, Arch has lib.
            var architecture = RuntimeInformation.ProcessArchitecture is Architecture.Arm64 ? "aarch64" : "x86_64";
            candidates = Combine(
                [$"/usr/lib/{architecture}-linux-gnu", "/usr/lib64", "/usr/lib64/pkcs11", "/usr/lib", "/usr/lib/pkcs11", "/usr/local/lib"],
                ["opensc-pkcs11.so", "libykcs11.so", "libykcs11.so.2"]);
        }

        // The same driver can be in several of the directories.
        return [..candidates.Where(File.Exists).DistinctBy(path => Path.GetFileNameWithoutExtension(path).Replace(".so", string.Empty))];

        static string[] Combine(string[] directories, string[] names) =>
            [..names.SelectMany(name => directories.Select(directory => Path.Combine(directory, name)))];
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<AuthorizedKey>> GetKeysAsync(string driver, CancellationToken cancellationToken = default)
    {
        if (!File.Exists(driver)) throw new KeyOperationException(KeyOperationError.SmartcardDriverFailed, driver);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(ReadTimeout);
        try
        {
            // The driver is a foreign library, so it is only loaded into the process of ssh-keygen.
            var (exitCode, output, error) = await OpenSshProgram.RunAsync("ssh-keygen", ["-D", driver], [], timeout.Token);
            AuthorizedKey[] keys = [..output.Split('\n').Select(AuthorizedKey.TryParse).OfType<AuthorizedKey>()];
            if (exitCode == 0 || keys.Length > 0) return keys;
            logger.LogWarning("ssh-keygen ended with {exitCode}: {error}", exitCode, error);
            return IsWithoutKeys(error) ? [] : throw new KeyOperationException(KeyOperationError.SmartcardDriverFailed, driver);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new KeyOperationException(KeyOperationError.SmartcardDriverFailed, driver);
        }
    }

    /// <remarks>ssh-keygen ends with this message alone when the driver works. Before it, it explains what is wrong with a driver.</remarks>
    private static bool IsWithoutKeys(string error) => error.Trim() == "cannot read public key from pkcs11";

    /// <inheritdoc />
    public async Task AddToAgentAsync(string driver, ReadOnlyMemory<byte> pin, CancellationToken cancellationToken = default)
    {
        // The agent refuses a driver that it already knows, also if the card was removed and connected again.
        await RemoveFromAgentAsync(driver, cancellationToken);
        try
        {
            await agentService.AddSmartcardAsync(driver, Encoding.UTF8.GetString(pin.Span), cancellationToken);
        }
        catch (SshAgentFailureException e)
        {
            logger.LogWarning(e, "The SSH agent refused the smart card");
            throw new KeyOperationException(KeyOperationError.SmartcardRefused, driver);
        }
    }

    /// <inheritdoc />
    public async Task RemoveFromAgentAsync(string driver, CancellationToken cancellationToken = default)
    {
        try
        {
            await agentService.RemoveSmartcardAsync(driver, cancellationToken);
        }
        catch (SshAgentFailureException e)
        {
            logger.LogDebug(e, "The SSH agent does not hold keys of this driver");
        }
    }
}
