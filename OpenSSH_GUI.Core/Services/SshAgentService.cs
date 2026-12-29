using System.Net.Sockets;
using Microsoft.Extensions.Logging;
using OpenSSH_GUI.Core.Interfaces;
using OpenSSH_GUI.Core.Lib.Agent;
using Renci.SshNet;
using SshNet.Agent;

namespace OpenSSH_GUI.Core.Services;

/// <summary>Talks to the agent named in <c>SSH_AUTH_SOCK</c>, or to the OpenSSH agent service on Windows.</summary>
public sealed class SshAgentService : ISshAgentService
{
    private const string SocketVariable = "SSH_AUTH_SOCK";
    private const string WindowsPipeName = "openssh-ssh-agent";
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(5);

    private readonly ILogger<SshAgentService> _logger;
    private readonly string? _socketPath;

    public SshAgentService(ILogger<SshAgentService> logger) : this(logger, FindSocketPath()) { }

    /// <summary>Uses the agent at the given socket path or pipe name, for tests.</summary>
    public SshAgentService(ILogger<SshAgentService> logger, string? socketPath)
    {
        _logger = logger;
        _socketPath = socketPath;
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<SshAgentIdentity>> GetIdentitiesAsync(CancellationToken cancellationToken = default)
    {
        return RunAsync<IReadOnlyList<SshAgentIdentity>>(
            async agent => [..(await agent.RequestIdentitiesAsync(cancellationToken)).Select(SshAgentIdentity.Create)]);
    }

    /// <inheritdoc />
    public async Task AddAsync(PrivateKeyFile key, CancellationToken cancellationToken = default)
    {
        await RunAsync(async agent =>
        {
            await agent.AddIdentityAsync(key, cancellationToken);
            return true;
        });
        _logger.LogInformation("Added a key to the SSH agent");
    }

    /// <inheritdoc />
    public async Task RemoveAsync(SshAgentIdentity identity, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(identity.Source);
        await RunAsync(async agent =>
        {
            await agent.RemoveIdentityAsync(identity.Source, cancellationToken);
            return true;
        });
        _logger.LogInformation("Removed the key {fingerprint} from the SSH agent", identity.Fingerprint);
    }

    /// <inheritdoc />
    public async Task RemoveAllAsync(CancellationToken cancellationToken = default)
    {
        await RunAsync(async agent =>
        {
            await agent.RemoveAllIdentitiesAsync(cancellationToken);
            return true;
        });
        _logger.LogInformation("Removed all keys from the SSH agent");
    }

    private static string? FindSocketPath()
    {
        var path = Environment.GetEnvironmentVariable(SocketVariable);
        if (!string.IsNullOrWhiteSpace(path)) return path;
        return OperatingSystem.IsWindows() ? WindowsPipeName : null;
    }

    private async Task<T> RunAsync<T>(Func<SshAgent, Task<T>> action)
    {
        if (_socketPath is null) throw new SshAgentUnavailableException($"{SocketVariable} is not set.");
        try
        {
            return await action(new SshAgent(_socketPath, Timeout));
        }
        catch (Exception e) when (e is SocketException or IOException or TimeoutException or UnauthorizedAccessException)
        {
            _logger.LogWarning(e, "The SSH agent does not answer");
            throw new SshAgentUnavailableException(e.Message, e);
        }
    }
}
