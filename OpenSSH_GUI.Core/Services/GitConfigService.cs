using System.Diagnostics;
using System.Text;
using Microsoft.Extensions.Logging;
using OpenSSH_GUI.Core.Interfaces;
using OpenSSH_GUI.Core.Lib.Git;
using OpenSSH_GUI.Core.Lib.Keys;
using OpenSSH_GUI.Core.Lib.Misc;

namespace OpenSSH_GUI.Core.Services;

/// <inheritdoc />
public sealed class GitConfigService(ILogger<GitConfigService> logger) : IGitConfigService
{
    /// <summary>The exit code of <c>git config --get</c> for a setting that does not exist.</summary>
    private const int NotSet = 1;

    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    /// <inheritdoc />
    public bool IsAvailable => !FlatpakSandbox.IsActive;

    /// <inheritdoc />
    public string GetSigningCommands(SshKeyFile key) =>
        string.Join('\n', GetSigningSettings(key).Select(setting => $"git config --global {setting.Name} {Quote(setting.Value)}"));

    /// <inheritdoc />
    public async Task<IReadOnlyList<GitSetting>> GetSigningChangesAsync(SshKeyFile key, CancellationToken cancellationToken = default)
    {
        var changes = new List<GitSetting>();
        foreach (var (name, value) in GetSigningSettings(key))
        {
            var current = await GetAsync(name, cancellationToken);
            if (current != value) changes.Add(new GitSetting(name, value, current));
        }

        return changes;
    }

    /// <inheritdoc />
    public async Task ApplyAsync(IEnumerable<GitSetting> settings, CancellationToken cancellationToken = default)
    {
        foreach (var setting in settings)
        {
            var result = await RunAsync(["--replace-all", setting.Name, setting.Value], cancellationToken);
            if (result.ExitStatus.ExitCode != 0) throw CreateException(result);
            logger.LogInformation("Changed the global Git setting {name}", setting.Name);
        }
    }

    /// <summary>The key comes first: if a later setting cannot be written, Git does not sign with a wrong key.</summary>
    private static (string Name, string Value)[] GetSigningSettings(SshKeyFile key) =>
    [
        ("user.signingkey", GetSigningKeyPath(key)),
        ("gpg.format", "ssh"),
        ("commit.gpgsign", "true")
    ];

    /// <summary>Quotes a value for a POSIX shell, unless it only has characters without a special meaning.</summary>
    private static string Quote(string value) => value.All(c => char.IsAsciiLetterOrDigit(c) || "/._-".Contains(c))
        ? value
        : $"'{value.Replace("'", @"'\''")}'";

    /// <summary>Git gets the public key like in the instructions of GitHub. ssh-keygen finds the private key next to it.</summary>
    private static string GetSigningKeyPath(SshKeyFile key)
    {
        var path = key.AbsoluteFilePath ?? throw new InvalidOperationException("The key has no file.");
        var publicKey = $"{path}.pub";
        return (File.Exists(publicKey) ? publicKey : path).Replace(Path.DirectorySeparatorChar, '/');
    }

    private static async Task<string?> GetAsync(string name, CancellationToken cancellationToken)
    {
        var result = await RunAsync(["--get", name], cancellationToken);
        return result.ExitStatus.ExitCode switch
        {
            0 => result.StandardOutput.TrimEnd('\r', '\n'),
            NotSet => null,
            _ => throw CreateException(result)
        };
    }

    private static async Task<ProcessTextOutput> RunAsync(string[] arguments, CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(Timeout);
        return await Process.RunAndCaptureTextAsync(
            new ProcessStartInfo("git", ["config", "--global", ..arguments])
            {
                CreateNoWindow = true,
                RedirectStandardError = true,
                RedirectStandardOutput = true,
                StandardErrorEncoding = Encoding.UTF8,
                StandardOutputEncoding = Encoding.UTF8
            }, timeout.Token);
    }

    private static InvalidOperationException CreateException(ProcessTextOutput result) => new(
        result.StandardError.Trim() is { Length: > 0 } error ? error : $"git config: {result.ExitStatus.ExitCode}");
}
