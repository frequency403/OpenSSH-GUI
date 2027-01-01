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

    /// <summary>The limit for reading a smart card with all its keys and certificates.</summary>
    private static readonly TimeSpan SmartcardTimeout = TimeSpan.FromSeconds(30);

    /// <summary>The limit for a signature. The user may have to find and touch a security key first.</summary>
    internal static readonly TimeSpan SignatureTimeout = TimeSpan.FromSeconds(60);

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
            async (agent, token) => [..(await agent.RequestIdentitiesAsync(token)).Select(SshAgentIdentity.Create)], cancellationToken);
    }

    /// <inheritdoc />
    public async Task AddAsync(PrivateKeyFile key, CancellationToken cancellationToken = default)
    {
        await RunAsync(async (agent, token) =>
        {
            await agent.AddIdentityAsync(key, token);
            return true;
        }, cancellationToken);
        _logger.LogInformation("Added a key to the SSH agent");
    }

    /// <inheritdoc />
    public async Task RemoveAsync(SshAgentIdentity identity, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(identity.Source);
        await RunAsync(async (agent, token) =>
        {
            await agent.RemoveIdentityAsync(identity.Source, token);
            return true;
        }, cancellationToken);
        _logger.LogInformation("Removed the key {fingerprint} from the SSH agent", identity.Fingerprint);
    }

    /// <inheritdoc />
    public async Task AddSmartcardAsync(string driver, string pin, CancellationToken cancellationToken = default)
    {
        await RunAsync(async (agent, token) =>
        {
            await agent.AddSmartcardIdentityAsync(driver, pin, token);
            return true;
        }, cancellationToken, SmartcardTimeout);
        _logger.LogInformation("Added the keys of the smart card driver {driver} to the SSH agent", driver);
    }

    /// <inheritdoc />
    public async Task RemoveSmartcardAsync(string driver, CancellationToken cancellationToken = default)
    {
        await RunAsync(async (agent, token) =>
        {
            await agent.RemoveSmartcardIdentityAsync(driver, string.Empty, token);
            return true;
        }, cancellationToken, SmartcardTimeout);
        _logger.LogInformation("Removed the keys of the smart card driver {driver} from the SSH agent", driver);
    }

    /// <inheritdoc />
    public async Task RemoveAllAsync(CancellationToken cancellationToken = default)
    {
        await RunAsync(async (agent, token) =>
        {
            await agent.RemoveAllIdentitiesAsync(token);
            return true;
        }, cancellationToken);
        _logger.LogInformation("Removed all keys from the SSH agent");
    }

    private static string? FindSocketPath()
    {
        var path = Environment.GetEnvironmentVariable(SocketVariable);
        if (!string.IsNullOrWhiteSpace(path)) return path;
        return OperatingSystem.IsWindows() ? WindowsPipeName : null;
    }

    private async Task<T> RunAsync<T>(Func<SshAgent, CancellationToken, Task<T>> action, CancellationToken cancellationToken, TimeSpan? limit = null)
    {
        if (_socketPath is null) throw new SshAgentUnavailableException($"{SocketVariable} is not set.");
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(limit ?? Timeout);
        try
        {
            // The identities keep this object for their signatures, so it gets their limit.
            return await action(new SshAgent(_socketPath, SignatureTimeout), timeout.Token);
        }
        catch (OperationCanceledException e) when (!cancellationToken.IsCancellationRequested)
        {
            _logger.LogWarning(e, "The SSH agent does not answer in time");
            throw new SshAgentUnavailableException(e.Message, e);
        }
        catch (Exception e) when (e is SocketException or IOException or TimeoutException or UnauthorizedAccessException)
        {
            _logger.LogWarning(e, "The SSH agent does not answer");
            throw new SshAgentUnavailableException(e.Message, e);
        }
    }
}
