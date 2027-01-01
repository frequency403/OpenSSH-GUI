using Microsoft.Extensions.Logging;
using OpenSSH_GUI.Core.Configuration;
using OpenSSH_GUI.Core.Enums;
using OpenSSH_GUI.Core.Extensions;
using OpenSSH_GUI.Core.Interfaces;
using OpenSSH_GUI.Core.Lib.Agent;
using OpenSSH_GUI.Core.Lib.AuthorizedKeys;
using OpenSSH_GUI.Core.Lib.Backup;
using OpenSSH_GUI.Core.Lib.Health;
using OpenSSH_GUI.Core.Lib.Keys;
using OpenSSH_GUI.Core.Lib.KnownHosts;
using OpenSSH_GUI.Core.Lib.Misc;
using OpenSSH_GUI.SshConfig.Editing;

namespace OpenSSH_GUI.Core.Services;

/// <inheritdoc />
public sealed class HealthCheckService(
    ILogger<HealthCheckService> logger,
    SshKeyManager keyManager,
    ISshAgentService agentService,
    ITextConfigFileService fileService,
    IServerKeyStore serverKeyStore,
    IMutableConfiguration<ApplicationConfiguration> configuration) : IHealthCheckService
{
    private static string AuthorizedKeysPath => SshConfigFiles.Authorized_Keys.GetPathOfFile();
    private static string KnownHostsPath => SshConfigFiles.Known_Hosts.GetPathOfFile();

    /// <inheritdoc />
    public async Task<IReadOnlyList<HealthFinding>> CheckAsync(CancellationToken cancellationToken = default)
    {
        foreach (var key in keyManager.SshKeys) key.UpdatePermissions();
        var unreadableKeys = keyManager.UnreadableKeyFiles.Where(File.Exists).ToArray();
        var lookupPaths = configuration.Current.LookupPaths;
        var fingerprintsInAgent = await GetFingerprintsInAgentAsync(cancellationToken);
        var fileFindings = await Task.Run(async () =>
        {
            var identityFiles = GetIdentityFiles().ToArray();
            return (HealthFinding[])
            [
                ..unreadableKeys.Select(HealthFinding (path) => IsDsaKey(path) ? new HealthFinding.OutdatedKey(path) : new HealthFinding.UnreadableKey(path)),
                ..identityFiles.Where(file => IsMissing(file.Path)).Select(file => new HealthFinding.MissingIdentityFile(file.Value, file.ConfigFile, file.Line)),
                ..GetOrphanedPublicKeys(lookupPaths, identityFiles.Select(file => file.Path), fingerprintsInAgent),
                ..await GetOutdatedEntriesAsync(cancellationToken)
            ];
        }, cancellationToken);
        return [..keyManager.SshKeys.SelectMany(CheckKey), ..await GetUnfinishedReplacementsAsync(cancellationToken), ..fileFindings];
    }

    /// <inheritdoc />
    public async Task RemoveOutdatedEntriesAsync(HealthFinding.OutdatedEntries finding, CancellationToken cancellationToken = default)
    {
        var current = await fileService.ReadAsync(finding.FilePath, cancellationToken);
        string changed;
        if (finding.FilePath == AuthorizedKeysPath)
        {
            var file = AuthorizedKeysFile.Parse(current);
            foreach (var key in GetOutdatedKeys(file)) key.MarkedForDeletion = true;
            changed = file.ApplyTo(current);
        }
        else
        {
            var file = KnownHostsFile.Parse(current);
            foreach (var key in GetOutdatedKeys(file)) key.MarkedForDeletion = true;
            changed = file.ApplyTo(current);
        }

        await fileService.WriteAsync(finding.FilePath, changed, current, cancellationToken);
    }

    private static IEnumerable<HealthFinding> CheckKey(SshKeyFile key)
    {
        if (key.AbsoluteFilePath is not { } path) yield break;
        // A locked DSA key is in the list, because only its decryption fails.
        if (key.NeedsPassword && IsDsaKey(path)) yield return new HealthFinding.OutdatedKey(path);
        else if (key.IsShortRsaKey) yield return new HealthFinding.ShortRsaKey(key);
        if (key.IsAccessibleByOthers) yield return new HealthFinding.AccessibleByOthers(key);
        // The file of a security key is useless without the device, so it needs no passphrase.
        if (key is { NeedsPassword: false, IsSecurityKey: false, Password.IsValid: false }) yield return new HealthFinding.WithoutPassphrase(key);
    }

    private async Task<IReadOnlyList<HealthFinding>> GetUnfinishedReplacementsAsync(CancellationToken cancellationToken)
    {
        if (configuration.Current.KeyReplacements is not { Count: > 0 } replacements) return [];
        var servers = await serverKeyStore.GetAllAsync(cancellationToken);
        return
        [
            ..keyManager.SshKeys.Where(key => replacements.ContainsKey(key.Fingerprint))
                .Select(key => new HealthFinding.UnfinishedReplacement(key, [..servers.Where(server => server.Contains(key.Fingerprint)).Select(server => server.Name)]))
                .Where(finding => finding.Servers.Count > 0)
        ];
    }

    private static bool IsDsaKey(string path)
    {
        try
        {
            return BasicSshKeyFileInformation.FromKeyFileInfo(new SshKeyFileInformation(SshKeyFileSource.FromDisk(path))).Algorithm == PublicKeyText.DsaAlgorithm
                   || File.ReadLines(path).FirstOrDefault()?.StartsWith("-----BEGIN DSA PRIVATE KEY-----", StringComparison.Ordinal) is true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <inheritdoc />
    public IEnumerable<IdentityFileLine> GetIdentityFiles()
    {
        var config = SshConfigFiles.Config.GetPathOfFile();
        foreach (var file in SshConfigIncludes.Find(config).SelectMany(include => include.Files).Prepend(config).Distinct(Path.FileSystemComparer))
        foreach (var (line, value) in SshConfigTextEditor.GetIdentityFiles(ReadOrEmpty(file)))
            if (!value.Contains('%') && !value.Contains("${", StringComparison.Ordinal) && (value.StartsWith('~') || Path.IsPathRooted(value)))
                yield return new IdentityFileLine(value.ResolvePath(), value, file, line);
    }

    /// <summary>A public key is enough, because <c>ssh</c> then uses the private key in the agent.</summary>
    private static bool IsMissing(string path) =>
        !File.Exists(path) && !File.Exists(Path.WithOpenSshPublicKeyExtension(path)) &&
        // The package always has access to the SSH directory. Files in other places can exist without being visible.
        (!FlatpakSandbox.IsActive || path.StartsWith(SshConfigFilesExtension.GetBaseSshPath() + Path.DirectorySeparatorChar, StringComparison.Ordinal));

    private IEnumerable<HealthFinding> GetOrphanedPublicKeys(IEnumerable<string> directories, IEnumerable<string> identityFiles, HashSet<string> fingerprintsInAgent)
    {
        var used = identityFiles.ToHashSet(Path.FileSystemComparer);
        foreach (var path in directories.Distinct(Path.FileSystemComparer).Where(Directory.Exists).SelectMany(directory => Directory.EnumerateFiles(directory, "*.pub")).Order(Path.FileSystemComparer))
        {
            var privateKey = Path.WithoutKeyExtension(path);
            if (File.Exists(privateKey) || File.Exists($"{privateKey}.ppk") || used.Contains(path) || used.Contains(privateKey)) continue;
            var content = ReadOrEmpty(path);
            // The format of a line is the same as in authorized_keys. Certificates belong to a key with another name.
            if (AuthorizedKey.TryParse(content.SplitLines().FirstOrDefault() ?? string.Empty) is { } key && !PublicKeyText.IsCertificateAlgorithm(key.Algorithm) && !fingerprintsInAgent.Contains(key.Fingerprint))
                yield return new HealthFinding.OrphanedPublicKey(path);
        }
    }

    private async Task<IReadOnlyList<HealthFinding>> GetOutdatedEntriesAsync(CancellationToken cancellationToken)
    {
        (string Path, int Count)[] files =
        [
            (AuthorizedKeysPath, GetOutdatedKeys(AuthorizedKeysFile.Parse(await fileService.ReadAsync(AuthorizedKeysPath, cancellationToken))).Count()),
            (KnownHostsPath, GetOutdatedKeys(KnownHostsFile.Parse(await fileService.ReadAsync(KnownHostsPath, cancellationToken))).Count())
        ];
        return [..files.Where(file => file.Count > 0).Select(file => new HealthFinding.OutdatedEntries(file.Path, file.Count))];
    }

    private static IEnumerable<AuthorizedKey> GetOutdatedKeys(AuthorizedKeysFile file) => file.AuthorizedKeys.Where(key => key.Algorithm == PublicKeyText.DsaAlgorithm);

    private static IEnumerable<KnownHostKey> GetOutdatedKeys(KnownHostsFile file) =>
        file.KnownHosts.SelectMany(host => host.Keys).Where(key => key.Algorithm == PublicKeyText.DsaAlgorithm);

    private async Task<HashSet<string>> GetFingerprintsInAgentAsync(CancellationToken cancellationToken)
    {
        try
        {
            return [..(await agentService.GetIdentitiesAsync(cancellationToken)).Select(identity => identity.Fingerprint)];
        }
        catch (SshAgentUnavailableException e)
        {
            logger.LogDebug(e, "No SSH agent available");
            return [];
        }
    }

    private string ReadOrEmpty(string path)
    {
        try
        {
            return File.Exists(path) ? File.ReadAllText(path) : string.Empty;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning(e, "{path} cannot be checked", path);
            return string.Empty;
        }
    }
}
