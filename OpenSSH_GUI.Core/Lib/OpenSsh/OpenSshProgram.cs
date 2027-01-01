using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using OpenSSH_GUI.Core.Enums;
using OpenSSH_GUI.Core.Lib.Keys;

namespace OpenSSH_GUI.Core.Lib.OpenSsh;

/// <summary>Runs the client programs of OpenSSH, such as <c>ssh-keygen</c>.</summary>
internal static class OpenSshProgram
{
    private const string ProviderVariable = "SSH_SK_PROVIDER";

    /// <summary>
    ///     The programs of macOS have no support for security keys. Homebrew has both a complete OpenSSH and only the missing
    ///     library, but applications that were not started from a terminal do not have its directory in their path.
    /// </summary>
    private static readonly string[] HomebrewDirectories = ["/opt/homebrew", "/usr/local"];

    /// <summary>Runs the program until it ends. A cancellation ends it together with its child processes.</summary>
    /// <param name="name">The name without a directory.</param>
    /// <param name="arguments">The arguments. They must not contain a secret, because other users can read them.</param>
    /// <param name="environment">Additional environment variables.</param>
    /// <param name="token">A token to cancel the program.</param>
    /// <exception cref="KeyOperationException">The program is not installed.</exception>
    public static async Task<(int ExitCode, string Output, string Error)> RunAsync(
        string name, IEnumerable<string> arguments, IEnumerable<KeyValuePair<string, string>> environment, CancellationToken token)
    {
        var startInfo = new ProcessStartInfo(Find(name), arguments)
        {
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };
        foreach (var (key, value) in environment) startInfo.Environment[key] = value;
        if (OperatingSystem.IsMacOS() && !startInfo.Environment.ContainsKey(ProviderVariable) && FindHomebrewProvider() is { } provider)
            startInfo.Environment[ProviderVariable] = provider;

        using var process = Start(startInfo);
        // Questions that do not go through SSH_ASKPASS, for example whether to replace a file, count as declined.
        process.StandardInput.Close();
        await using var registration = token.Register(() => Kill(process));
        var output = process.StandardOutput.ReadToEndAsync(CancellationToken.None);
        var error = process.StandardError.ReadToEndAsync(CancellationToken.None);
        await process.WaitForExitAsync(CancellationToken.None);
        token.ThrowIfCancellationRequested();
        return (process.ExitCode, await output, await error);
    }

    private static Process Start(ProcessStartInfo startInfo)
    {
        try
        {
            return Process.Start(startInfo)!;
        }
        catch (Win32Exception)
        {
            throw new KeyOperationException(KeyOperationError.OpenSshMissing, startInfo.FileName);
        }
    }

    private static void Kill(Process process)
    {
        try
        {
            process.Kill(true);
        }
        catch (Exception e) when (e is InvalidOperationException or Win32Exception or AggregateException)
        {
            // It ended in the meantime.
        }
    }

    private static string Find(string name) => OperatingSystem.IsMacOS()
        ? HomebrewDirectories.Select(directory => Path.Combine(directory, "bin", name)).FirstOrDefault(File.Exists) ?? name
        : name;

    private static string? FindHomebrewProvider() => HomebrewDirectories
        .Where(directory => !File.Exists(Path.Combine(directory, "bin", "ssh-keygen")))
        .Select(directory => Path.Combine(directory, "opt", "openssh-sk-provider", "lib", "sk-libfido2.dylib"))
        .FirstOrDefault(File.Exists);
}
