using System.Text.Json;
using Microsoft.Extensions.Logging;
using OpenSSH_GUI.Core.Configuration;
using OpenSSH_GUI.Core.Extensions;
using OpenSSH_GUI.Core.Interfaces;
using OpenSSH_GUI.Core.Lib.ServerKeys;

namespace OpenSSH_GUI.Core.Services;

/// <summary><see cref="IServerKeyStore" /> in a JSON file next to the settings. Only the user can read it.</summary>
public sealed class ServerKeyStore(ILogger<ServerKeyStore> logger, IKeyFileWriterService fileWriter, string path) : IServerKeyStore, IDisposable
{
    private readonly SemaphoreSlim _lock = new(1, 1);

    public ServerKeyStore(ILogger<ServerKeyStore> logger, IKeyFileWriterService fileWriter)
        : this(logger, fileWriter, Path.Combine(ApplicationConfiguration.ApplicationConfigurationPath, "server-keys.json")) { }

    /// <inheritdoc />
    public void Dispose() => _lock.Dispose();

    /// <inheritdoc />
    public async ValueTask<IReadOnlyList<ServerKeyRecord>> GetAllAsync(CancellationToken token = default)
    {
        await _lock.WaitAsync(token);
        try
        {
            return await ReadAsync(token);
        }
        finally
        {
            _lock.Release();
        }
    }

    /// <inheritdoc />
    public ValueTask SaveAsync(ServerKeyRecord record, CancellationToken token = default) => ReplaceAsync(record, _ => record, token);

    /// <inheritdoc />
    public ValueTask RemoveAsync(ServerKeyRecord record, CancellationToken token = default) => ReplaceAsync(record, _ => null, token);

    /// <inheritdoc />
    public ValueTask SaveLoginTestAsync(ServerKeyRecord login, bool accepted, CancellationToken token = default) => ReplaceAsync(login, existing =>
    {
        var others = (existing?.Keys ?? []).Where(key => !login.Contains(key.Fingerprint));
        ServerKey[] keys = [..others, ..accepted ? login.Keys.Select(key => key with { SeenAt = login.SeenAt }) : []];
        return keys.Length > 0 ? login with { Keys = keys, SeenAt = keys.Max(key => key.SeenAt) ?? login.SeenAt } : null;
    }, token);

    private async ValueTask ReplaceAsync(ServerKeyRecord account, Func<ServerKeyRecord?, ServerKeyRecord?> change, CancellationToken token)
    {
        await _lock.WaitAsync(token);
        try
        {
            // Read again, because another instance of the application can have changed the file.
            var existing = await ReadAsync(token);
            var changed = change(existing.FirstOrDefault(record => record.IsSameAccount(account)));
            ServerKeyRecord[] records =
            [
                ..existing.Where(record => !record.IsSameAccount(account)).Concat(changed is null ? [] : [changed])
                    .OrderBy(record => record.Host, StringComparer.Ordinal).ThenBy(record => record.Port).ThenBy(record => record.User, StringComparer.Ordinal)
            ];
            Directory.CreateIfNotExists(Path.GetDirectoryName(path));
            await fileWriter.WriteToFile(path, JsonSerializer.Serialize(records, SourceGenerationContext.Default.ServerKeyRecordArray), true);
        }
        finally
        {
            _lock.Release();
        }
    }

    /// <summary>A damaged file counts as empty, because the next connections fill it again.</summary>
    private async ValueTask<ServerKeyRecord[]> ReadAsync(CancellationToken token)
    {
        if (!File.Exists(path)) return [];
        try
        {
            await using var stream = File.OpenRead(path);
            var records = await JsonSerializer.DeserializeAsync(stream, SourceGenerationContext.Default.ServerKeyRecordArray, token) ?? [];
            return [..records.Where(record => record is { Host: not null, User: not null, Keys: not null } && record.Keys.All(key => key is { Fingerprint: not null }))];
        }
        catch (JsonException e)
        {
            logger.LogWarning(e, "The list of the keys on servers is damaged");
            return [];
        }
    }
}
