using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using OpenSSH_GUI.Core.Enums;
using OpenSSH_GUI.Core.Extensions;

namespace OpenSSH_GUI.Core.Services.Hosted;

public class FileSystemAnalyzer(ILogger<FileSystemAnalyzer> logger) : IHostedService
{
    private CancellationTokenSource _cts = new();
    private Task _doWorkTask = Task.CompletedTask;

    public Task StartAsync(CancellationToken cancellationToken)
    {
        try
        {
            _cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            _doWorkTask = DoWork(_cts.Token);
            return Task.CompletedTask;
        }
        catch (Exception exception)
        {
            return Task.FromException(exception);
        }
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        await _cts.CancelAsync();
        await _doWorkTask;
    }

    private async Task DoWork(CancellationToken cancellationToken)
    {
        try
        {
            var baseSshPath = SshConfigFilesExtension.GetBaseSshPath();
            cancellationToken.ThrowIfCancellationRequested();
            var unixPlatform = !OperatingSystem.IsWindows();
#pragma warning disable CA1416
            if (!Directory.Exists(baseSshPath))
                if (unixPlatform)
                    Directory.CreateDirectory(
                        baseSshPath,
                        UnixFileMode.UserRead |
                        UnixFileMode.UserWrite |
                        UnixFileMode.UserExecute); // 700
                else
                    Directory.CreateDirectory(baseSshPath);
#pragma warning restore CA1416
        }
        catch (Exception e)
        {
            logger.LogError(e, "Error creating config path");
        }

        cancellationToken.ThrowIfCancellationRequested();
        // sshd_config belongs to the server. An empty one would replace the defaults of the operating system.
        foreach (var pathOfFile in Enum.GetValues<SshConfigFiles>().Where(e => e is not SshConfigFiles.Sshd_Config).Select(e => e.GetPathOfFile())
                     .Where(e => !string.IsNullOrWhiteSpace(e) && !File.Exists(e)))
        {
            logger.LogInformation("Creating file {pathOfFile}", pathOfFile);
            try
            {
                cancellationToken.ThrowIfCancellationRequested();
                var options = new FileStreamOptions { Mode = FileMode.OpenOrCreate, Access = FileAccess.Write };
                if (!OperatingSystem.IsWindows()) options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
                await using var fileStream = new FileStream(pathOfFile, options);
            }
            catch (Exception e)
            {
                logger.LogError(e, "Error creating file {pathOfFile}", pathOfFile);
            }
        }
    }
}